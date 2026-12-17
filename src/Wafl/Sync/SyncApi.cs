using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;

namespace Wafl.Sync;

/// <summary>
/// The account's words document as the server has it (an encrypted <see cref="Wafl.Words.WordsEnvelope"/>, or a
/// plain words document uploaded by Wafl 0.5.0), and its version (0, with no document, when there's none).
/// </summary>
internal sealed record RemoteWords(string? Document, long Version);

/// <summary>What a sign-in code is swapped for: the token this PC uses from now on, and the GitHub login.</summary>
internal sealed record SignedInAccount(string Token, string Login);

/// <summary>The server answered, but not as hoped. <see cref="Exception.Message"/> is shown to the user.</summary>
internal class SyncException(string message) : Exception(message);

/// <summary>The server doesn't know the token: the account was deleted or this PC signed out of it.</summary>
internal sealed class SyncUnauthorizedException() : SyncException("the server no longer knows this PC");

/// <summary>The sync server's endpoints, behind a seam so the sync logic is tested without a network.</summary>
internal interface ISyncApi
{
    /// <summary>Swaps the one-time code the browser brought back for a token.</summary>
    Task<SignedInAccount> RedeemCodeAsync(string server, string code, CancellationToken cancellationToken = default);

    Task<RemoteWords> GetWordsAsync(string server, string token, CancellationToken cancellationToken = default);

    /// <summary>
    /// Uploads <paramref name="document"/> in place of version <paramref name="baseVersion"/>: the new
    /// version, or <c>null</c> when the server has moved past it (someone else uploaded first).
    /// </summary>
    Task<long?> PutWordsAsync(string server, string token, string document, long baseVersion, CancellationToken cancellationToken = default);

    /// <summary>Revokes the token on the server.</summary>
    Task SignOutAsync(string server, string token, CancellationToken cancellationToken = default);

    /// <summary>Deletes the account, its words and every PC's token.</summary>
    Task DeleteAccountAsync(string server, string token, CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="ISyncApi"/> over HTTP, as the server in <c>src/Wafl.Sync</c> serves it. The server's tests
/// compile this file too and run it against the server in memory, so the two can't drift apart. Network failures
/// surface as <see cref="HttpRequestException"/> or a timeout's <see cref="TaskCanceledException"/>; an
/// unexpected answer as <see cref="SyncException"/>, and an unknown token as
/// <see cref="SyncUnauthorizedException"/>.
/// </summary>
internal sealed class SyncClient(HttpClient http) : ISyncApi
{
    public async Task<SignedInAccount> RedeemCodeAsync(string server, string code, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await http.PostAsJsonAsync(
            Address(server, "signin/token"), new { code }, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response);
        return await response.Content.ReadFromJsonAsync<SignedInAccount>(cancellationToken).ConfigureAwait(false) is { Token.Length: > 0, Login: not null } account
            ? account
            : throw new SyncException("the server's answer to the sign-in wasn't readable");
    }

    public async Task<RemoteWords> GetWordsAsync(string server, string token, CancellationToken cancellationToken = default)
    {
        using HttpRequestMessage request = Request(HttpMethod.Get, server, "words", token);
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response);
        long version = Version(response) ?? throw new SyncException("the server didn't say which version it has");
        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return new RemoteWords(null, version);
        }

        string document = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return new RemoteWords(document, version);
    }

    public async Task<long?> PutWordsAsync(
        string server, string token, string document, long baseVersion, CancellationToken cancellationToken = default)
    {
        using HttpRequestMessage request = Request(HttpMethod.Put, server, "words", token);
        request.Headers.IfMatch.Add(new EntityTagHeaderValue(Quoted(baseVersion)));
        request.Content = new StringContent(document, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            return null;
        }

        if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
        {
            throw new SyncException("your glossary and replacements are too big for the server");
        }

        EnsureSuccess(response);
        return Version(response) ?? throw new SyncException("the server didn't say which version it saved");
    }

    public async Task SignOutAsync(string server, string token, CancellationToken cancellationToken = default)
    {
        using HttpRequestMessage request = Request(HttpMethod.Post, server, "signout", token);
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response);
    }

    public async Task DeleteAccountAsync(string server, string token, CancellationToken cancellationToken = default)
    {
        using HttpRequestMessage request = Request(HttpMethod.Delete, server, "account", token);
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response);
    }

    /// <summary>An endpoint under <paramref name="server"/>, which may have a path of its own.</summary>
    internal static Uri Address(string server, string path) => new(new Uri(server.TrimEnd('/') + "/"), path);

    private static HttpRequestMessage Request(HttpMethod method, string server, string path, string token)
    {
        var request = new HttpRequestMessage(method, Address(server, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new SyncUnauthorizedException();
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new SyncException(response.StatusCode == HttpStatusCode.TooManyRequests
                ? "the server is busy; it asked Wafl to slow down"
                : $"the server answered {(int)response.StatusCode}");
        }
    }

    private static long? Version(HttpResponseMessage response) =>
        response.Headers.ETag?.Tag is { Length: >= 3 } tag
            && long.TryParse(tag[1..^1], NumberStyles.None, CultureInfo.InvariantCulture, out long version)
            ? version
            : null;

    private static string Quoted(long version) => $"\"{version.ToString(CultureInfo.InvariantCulture)}\"";
}
