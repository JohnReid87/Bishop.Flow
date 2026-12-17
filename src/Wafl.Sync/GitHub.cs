using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Wafl.Sync;

/// <summary>Who signed in with GitHub: their numeric id (which never changes) and their login.</summary>
internal sealed record GitHubUser(long Id, string Login);

/// <summary>GitHub's half of signing in, behind a seam so the tests don't call GitHub.</summary>
internal interface IGitHub
{
    /// <summary>The page that asks the user to let Wafl know who they are.</summary>
    string AuthorizeUrl(string state, string redirectUri);

    /// <summary>
    /// Turns the code GitHub's callback brought into the user it belongs to, or <c>null</c> if GitHub
    /// refused it. The GitHub token this needs is used once and not kept.
    /// </summary>
    Task<GitHubUser?> GetUserAsync(string code, string redirectUri, CancellationToken cancellationToken);
}

/// <summary>
/// GitHub OAuth with no scopes: all the server needs is the user's id and login, which any token can
/// read.
/// </summary>
internal sealed class GitHub(HttpClient http, IOptions<GitHubOptions> options, ILogger<GitHub> logger) : IGitHub
{
    private readonly GitHubOptions _options = options.Value;

    public string AuthorizeUrl(string state, string redirectUri) =>
        "https://github.com/login/oauth/authorize"
        + $"?client_id={Uri.EscapeDataString(_options.ClientId)}"
        + $"&redirect_uri={Uri.EscapeDataString(redirectUri)}"
        + $"&state={Uri.EscapeDataString(state)}";

    public async Task<GitHubUser?> GetUserAsync(string code, string redirectUri, CancellationToken cancellationToken)
    {
        try
        {
            using var exchange = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/oauth/access_token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = _options.ClientId,
                    ["client_secret"] = _options.ClientSecret,
                    ["code"] = code,
                    ["redirect_uri"] = redirectUri,
                }),
            };
            exchange.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using HttpResponseMessage exchanged = await http.SendAsync(exchange, cancellationToken);
            AccessTokenResponse? token = await exchanged.Content.ReadFromJsonAsync<AccessTokenResponse>(cancellationToken);
            if (token?.AccessToken is not { Length: > 0 } accessToken)
            {
                logger.LogWarning("GitHub refused the sign-in code: {Error}", token?.Error ?? exchanged.StatusCode.ToString());
                return null;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("GitHub's user lookup failed: {Status}", response.StatusCode);
                return null;
            }

            UserResponse? user = await response.Content.ReadFromJsonAsync<UserResponse>(cancellationToken);
            return user is { Id: > 0, Login.Length: > 0 } ? new GitHubUser(user.Id, user.Login) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "Couldn't reach GitHub to finish a sign-in");
            return null;
        }
    }

    private sealed record AccessTokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("error")] string? Error);

    private sealed record UserResponse(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("login")] string Login);
}
