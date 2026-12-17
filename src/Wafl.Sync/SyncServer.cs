using System.Text;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using Wafl.Words;

namespace Wafl.Sync;

/// <summary>
/// The sync server: GitHub sign-in, and each account's glossary and replacements as one document with
/// a version. The words are encrypted on the PC, so the server can't read them: the app does all the
/// merging, and the server only checks that an upload is a <see cref="WordsEnvelope"/> within
/// <see cref="WordsEnvelope.MaxBytes"/>, and refuses one that isn't based on the latest version (412), so
/// an out-of-date PC can't overwrite newer words.
/// </summary>
internal static partial class SyncServer
{
    private const string SignInLimit = "signin";
    private const string UploadLimit = "upload";
    private const string UserIdItem = "Wafl.UserId";
    private const string TokenHashItem = "Wafl.TokenHash";

    public static WebApplication Build(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

        builder.Services.AddOptions<SyncOptions>().BindConfiguration(SyncOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddOptions<GitHubOptions>().BindConfiguration(GitHubOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ISyncStore, PostgresSyncStore>();
        builder.Services.AddSingleton<SignInFlow>();
        builder.Services.AddHttpClient<IGitHub, GitHub>(http =>
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Wafl-Sync");
            http.Timeout = TimeSpan.FromSeconds(20);
        });

        // Behind Caddy, which terminates TLS: without this the OAuth redirect URI would be http, and
        // every caller would share Caddy's address for the rate limits. Caddy is the only way in (the
        // container publishes no ports), so its forwarded headers are trusted from any address.
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // A sign-in is three requests; this allows ten in ten minutes from one address.
            options.AddPolicy(SignInLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(10) }));

            // Uploads happen on Save; this is far more than anyone saves.
            options.AddPolicy(UploadLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                Tokens.FromAuthorization(context.Request.Headers.Authorization) is { } token ? Tokens.Hash(token) : "anonymous",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(10) }));
        });

        WebApplication app = builder.Build();
        app.Services.GetRequiredService<ISyncStore>().EnsureCreatedAsync(CancellationToken.None).GetAwaiter().GetResult();

        app.UseForwardedHeaders();
        app.UseRateLimiter();

        app.MapGet("/health", async (ISyncStore store, CancellationToken cancellationToken) =>
            await store.IsHealthyAsync(cancellationToken) ? Results.Text("ok") : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));

        app.MapGet("/signin", StartSignIn).RequireRateLimiting(SignInLimit);
        app.MapGet("/signin-github", FinishSignInAsync).RequireRateLimiting(SignInLimit);
        app.MapPost("/signin/token", CollectTokenAsync).RequireRateLimiting(SignInLimit);

        RouteGroupBuilder account = app.MapGroup("/").AddEndpointFilter(RequireToken);
        account.MapGet("/words", GetWordsAsync);
        account.MapPut("/words", PutWordsAsync).RequireRateLimiting(UploadLimit);
        account.MapPost("/signout", SignOutAsync);
        account.MapDelete("/account", DeleteAccountAsync);

        return app;
    }

    /// <summary>
    /// The app opens this in the browser, with the loopback port it's listening on and a state to check
    /// the reply against; it sends the browser on to GitHub.
    /// </summary>
    private static IResult StartSignIn(int? port, string? state, HttpRequest request, SignInFlow flow, IGitHub gitHub)
    {
        if (port is not (>= 1024 and <= 65535) || state is null || !AppState().IsMatch(state))
        {
            return Results.Text("This isn't a sign-in Wafl started. Sign in from Wafl's Settings.", statusCode: StatusCodes.Status400BadRequest);
        }

        return flow.Start(port.Value, state) is { } gitHubState
            ? Results.Redirect(gitHub.AuthorizeUrl(gitHubState, RedirectUri(request)))
            : Results.Text("Too many sign-ins are in progress. Try again in a few minutes.", statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>
    /// GitHub's callback: finds out who signed in, creates their account the first time (unless the
    /// server is full), and hands the browser back to the app with a one-time code, or with
    /// <c>error=denied</c>, <c>error=github</c> or <c>error=full</c>.
    /// </summary>
    private static async Task<IResult> FinishSignInAsync(
        string? code, string? state, string? error, HttpRequest request,
        SignInFlow flow, IGitHub gitHub, ISyncStore store, IOptions<SyncOptions> options, ILogger<SignInFlow> logger,
        CancellationToken cancellationToken)
    {
        if (state is null || flow.Resume(state) is not { } pending)
        {
            return Results.Text("This sign-in has expired or was already used. Sign in again from Wafl's Settings.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (error is not null || code is null)
        {
            return BackToApp(pending, "error=denied");
        }

        if (await gitHub.GetUserAsync(code, RedirectUri(request), cancellationToken) is not { } user)
        {
            return BackToApp(pending, "error=github");
        }

        if (await store.SignInAsync(user.Id, user.Login, options.Value.UserCap, cancellationToken) is not { } userId)
        {
            logger.LogWarning("Refused a sign-up: the server has its {Cap} accounts", options.Value.UserCap);
            return BackToApp(pending, "error=full");
        }

        logger.LogInformation("User {UserId} signed in", userId);
        return BackToApp(pending, $"code={Uri.EscapeDataString(flow.IssueCode(userId, user.Login))}");
    }

    /// <summary>Swaps a one-time code for the token the app signs in with from now on.</summary>
    private static async Task<IResult> CollectTokenAsync(TokenRequest request, SignInFlow flow, ISyncStore store, CancellationToken cancellationToken)
    {
        if (request.Code is not { Length: > 0 } code || flow.Redeem(code) is not { } issued)
        {
            return Results.BadRequest();
        }

        // Refused if the account was deleted between GitHub's callback and this.
        string token = Tokens.New();
        return await store.AddTokenAsync(issued.UserId, Tokens.Hash(token), cancellationToken)
            ? Results.Ok(new TokenResponse(token, issued.Login))
            : Results.BadRequest();
    }

    /// <summary>The account's words, with their version as the ETag; 204 with version 0 when there are none.</summary>
    private static async Task<IResult> GetWordsAsync(HttpContext context, ISyncStore store, CancellationToken cancellationToken)
    {
        StoredWords words = await store.GetWordsAsync(UserId(context), cancellationToken);
        context.Response.Headers.ETag = ETag(words.Version);
        return words.Document is null ? Results.NoContent() : Results.Text(words.Document, "application/json", Encoding.UTF8);
    }

    /// <summary>
    /// Replaces the account's words. <c>If-Match</c> must name the version the upload was based on (0
    /// for the first); anything else is refused with 412 and the current version, for the app to merge
    /// with and try again.
    /// </summary>
    private static async Task<IResult> PutWordsAsync(HttpContext context, ISyncStore store, CancellationToken cancellationToken)
    {
        string? ifMatch = context.Request.Headers.IfMatch;
        if (ifMatch is null)
        {
            return Results.StatusCode(StatusCodes.Status428PreconditionRequired);
        }

        if (ParseETag(ifMatch) is not { } baseVersion)
        {
            return Results.BadRequest();
        }

        if (await ReadBodyAsync(context.Request, WordsEnvelope.MaxBytes, cancellationToken) is not { } document)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        // Encrypted on the PC, so the shape is all there is to check. Plain words (from Wafl 0.5.0) are
        // refused: nothing readable is stored from now on.
        if (WordsEnvelope.Read(document) is null)
        {
            return Results.BadRequest();
        }

        long userId = UserId(context);
        if (await store.PutWordsAsync(userId, baseVersion, document, cancellationToken) is not { } version)
        {
            context.Response.Headers.ETag = ETag((await store.GetWordsAsync(userId, cancellationToken)).Version);
            return Results.StatusCode(StatusCodes.Status412PreconditionFailed);
        }

        context.Response.Headers.ETag = ETag(version);
        return Results.NoContent();
    }

    /// <summary>Revokes the token the request came with.</summary>
    private static async Task<IResult> SignOutAsync(HttpContext context, ISyncStore store, CancellationToken cancellationToken)
    {
        await store.RemoveTokenAsync((string)context.Items[TokenHashItem]!, cancellationToken);
        return Results.NoContent();
    }

    /// <summary>Deletes the account, its words and every PC's token.</summary>
    private static async Task<IResult> DeleteAccountAsync(HttpContext context, ISyncStore store, ILogger<SignInFlow> logger, CancellationToken cancellationToken)
    {
        long userId = UserId(context);
        await store.DeleteUserAsync(userId, cancellationToken);
        logger.LogInformation("User {UserId} deleted their account", userId);
        return Results.NoContent();
    }

    /// <summary>Lets a request through only with a token that's signed in, noting whose it is.</summary>
    private static async ValueTask<object?> RequireToken(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        HttpContext context = invocation.HttpContext;
        if (Tokens.FromAuthorization(context.Request.Headers.Authorization) is not { } token)
        {
            return Results.Unauthorized();
        }

        string hash = Tokens.Hash(token);
        ISyncStore store = context.RequestServices.GetRequiredService<ISyncStore>();
        if (await store.UserForTokenAsync(hash, context.RequestAborted) is not { } userId)
        {
            return Results.Unauthorized();
        }

        context.Items[UserIdItem] = userId;
        context.Items[TokenHashItem] = hash;
        return await next(invocation);
    }

    private static long UserId(HttpContext context) => (long)context.Items[UserIdItem]!;

    private static string RedirectUri(HttpRequest request) => $"{request.Scheme}://{request.Host}{request.PathBase}/signin-github";

    private static IResult BackToApp(PendingSignIn pending, string query) =>
        Results.Redirect($"http://127.0.0.1:{pending.Port}/callback?{query}&state={Uri.EscapeDataString(pending.AppState)}");

    private static string ETag(long version) => $"\"{version}\"";

    internal static long? ParseETag(string value) =>
        value.Trim() is { Length: >= 3 } quoted && quoted[0] == '"' && quoted[^1] == '"'
            && long.TryParse(quoted[1..^1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long version)
            ? version
            : null;

    // The body as text, or null if it's over the limit.
    private static async Task<string?> ReadBodyAsync(HttpRequest request, int limit, CancellationToken cancellationToken)
    {
        if (request.ContentLength > limit)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        byte[] chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    // The app's state: random, URL-safe.
    [GeneratedRegex("^[A-Za-z0-9_-]{16,128}$")]
    private static partial Regex AppState();

    private sealed record TokenRequest(string? Code);

    private sealed record TokenResponse(string Token, string Login);
}
