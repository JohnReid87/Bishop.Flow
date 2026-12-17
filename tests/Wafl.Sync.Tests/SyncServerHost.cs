using System.Net;
using System.Net.Http.Json;
using System.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wafl.Sync;

namespace Wafl.Sync.Tests;

/// <summary>A clock the tests move by hand, for the sign-in flow's expiry.</summary>
internal sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>GitHub, played by the tests: each code signs in the user it's mapped to.</summary>
internal sealed class FakeGitHub : IGitHub
{
    public Dictionary<string, GitHubUser> Users { get; } = [];

    public List<string> RedirectUris { get; } = [];

    public string AuthorizeUrl(string state, string redirectUri)
    {
        RedirectUris.Add(redirectUri);
        return $"https://github.test/authorize?state={Uri.EscapeDataString(state)}";
    }

    public Task<GitHubUser?> GetUserAsync(string code, string redirectUri, CancellationToken cancellationToken)
    {
        RedirectUris.Add(redirectUri);
        return Task.FromResult(Users.GetValueOrDefault(code));
    }
}

/// <summary>
/// The server in memory, on a <see cref="MemorySyncStore"/>, with <see cref="FakeGitHub"/> and
/// <see cref="TestClock"/>, plus helpers that walk the browser's side of signing in.
/// </summary>
internal sealed class SyncServerHost : WebApplicationFactory<Program>
{
    public const string AppState = "app-state-0123456789";

    private readonly int _userCap;

    public SyncServerHost(int userCap = 100)
    {
        _userCap = userCap;
    }

    public FakeGitHub GitHub { get; } = new();

    public TestClock Clock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Sync:UserCap", _userCap.ToString());
        builder.UseSetting("GitHub:ClientId", "client-id");
        builder.UseSetting("GitHub:ClientSecret", "client-secret");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IGitHub>();
            services.AddSingleton<IGitHub>(GitHub);
            services.RemoveAll<ISyncStore>();
            services.AddSingleton<ISyncStore>(new MemorySyncStore());
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    /// <summary>A client that doesn't follow redirects, so the tests can read where they go.</summary>
    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>A client signed in with <paramref name="token"/>.</summary>
    public HttpClient App(string token)
    {
        HttpClient client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>
    /// Starts a sign-in and comes back from GitHub as the user <paramref name="gitHubCode"/> maps to (or
    /// with <paramref name="error"/>), returning the query of the redirect to the app's listener.
    /// </summary>
    public async Task<System.Collections.Specialized.NameValueCollection> SignInRedirectAsync(string gitHubCode, string? error = null)
    {
        HttpClient browser = Browser();
        HttpResponseMessage start = await browser.GetAsync($"/signin?port=50123&state={AppState}", TestContext.Current.CancellationToken);
        start.StatusCode.Should().Be(HttpStatusCode.Redirect);
        string gitHubState = HttpUtility.ParseQueryString(start.Headers.Location!.Query)["state"]!;

        string callback = error is null
            ? $"/signin-github?code={gitHubCode}&state={Uri.EscapeDataString(gitHubState)}"
            : $"/signin-github?error={error}&state={Uri.EscapeDataString(gitHubState)}";
        HttpResponseMessage back = await browser.GetAsync(callback, TestContext.Current.CancellationToken);
        back.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Uri location = back.Headers.Location!;
        location.GetLeftPart(UriPartial.Path).Should().Be("http://127.0.0.1:50123/callback");
        return HttpUtility.ParseQueryString(location.Query);
    }

    /// <summary>Signs in as a GitHub user and collects the token, as the app would.</summary>
    public async Task<string> SignInAsync(long gitHubId, string login)
    {
        string gitHubCode = $"code-{gitHubId}-{Guid.NewGuid():N}";
        GitHub.Users[gitHubCode] = new GitHubUser(gitHubId, login);
        System.Collections.Specialized.NameValueCollection query = await SignInRedirectAsync(gitHubCode);
        query["state"].Should().Be(AppState);

        HttpResponseMessage response = await CreateClient().PostAsJsonAsync("/signin/token", new { code = query["code"] }, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        TokenReply reply = (await response.Content.ReadFromJsonAsync<TokenReply>(TestContext.Current.CancellationToken))!;
        reply.Login.Should().Be(login);
        return reply.Token;
    }

    internal sealed record TokenReply(string Token, string Login);
}
