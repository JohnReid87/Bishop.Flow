using Wafl.Words;

namespace Wafl.Sync.Tests;

/// <summary>The app's <see cref="SyncClient"/> against the server, so the two agree on the wire.</summary>
public class AppClientTests : IDisposable
{
    private readonly SyncServerHost _host = new();
    private readonly SyncClient _client;
    private readonly string _server;

    public AppClientTests()
    {
        HttpClient http = _host.CreateClient();
        _server = http.BaseAddress!.AbsoluteUri;
        _client = new SyncClient(http);
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task SignIn_RedeemsTheCodeTheBrowserBroughtBack()
    {
        _host.GitHub.Users["gh"] = new GitHubUser(42, "octocat");
        System.Collections.Specialized.NameValueCollection query = await _host.SignInRedirectAsync("gh");

        SignedInAccount account = await _client.RedeemCodeAsync(_server, query["code"]!, TestContext.Current.CancellationToken);

        account.Login.Should().Be("octocat");
        account.Token.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Words_UploadFetchAndConflict()
    {
        string token = await _host.SignInAsync(42, "octocat");
        CancellationToken cancel = TestContext.Current.CancellationToken;

        (await _client.GetWordsAsync(_server, token, cancel)).Should().Be(new RemoteWords(null, 0));

        string document = WordsDocument.Write(["Roslyn"], [new ReplacementRule("c sharp", "C#", Join: true)]);
        (await _client.PutWordsAsync(_server, token, document, 0, cancel)).Should().Be(1);

        RemoteWords words = await _client.GetWordsAsync(_server, token, cancel);
        words.Version.Should().Be(1);
        words.Words!.Glossary.Should().Equal("Roslyn");
        words.Words.Replacements.Should().Equal(new ReplacementRule("c sharp", "C#", Join: true));

        (await _client.PutWordsAsync(_server, token, document, 0, cancel)).Should().BeNull("version 0 is stale now");
    }

    [Fact]
    public async Task SignOut_ThenTheTokenIsRefused()
    {
        string token = await _host.SignInAsync(42, "octocat");

        await _client.SignOutAsync(_server, token, TestContext.Current.CancellationToken);

        Func<Task> act = () => _client.GetWordsAsync(_server, token, TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<SyncUnauthorizedException>();
    }

    [Fact]
    public async Task DeleteAccount_ThenTheTokenIsRefused()
    {
        string token = await _host.SignInAsync(42, "octocat");

        await _client.DeleteAccountAsync(_server, token, TestContext.Current.CancellationToken);

        Func<Task> act = () => _client.GetWordsAsync(_server, token, TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<SyncUnauthorizedException>();
    }
}
