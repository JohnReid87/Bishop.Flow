using System.Net;
using System.Net.Http.Json;
using System.Web;
using Wafl.Sync;

namespace Wafl.Sync.Tests;

public sealed class SignInTests : IDisposable
{
    private readonly SyncServerHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Health_IsOk()
    {
        HttpResponseMessage response = await _host.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Be("ok");
    }

    [Fact]
    public async Task SigningIn_GivesATokenThatOpensTheAccount()
    {
        string token = await _host.SignInAsync(42, "octocat");

        HttpResponseMessage response = await _host.App(token).GetAsync("/words", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        response.Headers.ETag!.Tag.Should().Be("\"0\"");
    }

    [Theory]
    [InlineData("/signin?state=app-state-0123456789")]
    [InlineData("/signin?port=80&state=app-state-0123456789")]
    [InlineData("/signin?port=70000&state=app-state-0123456789")]
    [InlineData("/signin?port=50123")]
    [InlineData("/signin?port=50123&state=short")]
    [InlineData("/signin?port=50123&state=not%20url%20safe%20at%20all")]
    public async Task StartingASignIn_WithoutAPortAndState_IsRefused(string url)
    {
        HttpResponseMessage response = await _host.Browser().GetAsync(url, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GitHubsCallback_WithAnUnknownState_IsRefused()
    {
        HttpResponseMessage response = await _host.Browser().GetAsync("/signin-github?code=x&state=made-up", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GitHubsCallback_WorksOnce()
    {
        _host.GitHub.Users["code"] = new GitHubUser(1, "a");
        HttpClient browser = _host.Browser();
        HttpResponseMessage start = await browser.GetAsync($"/signin?port=50123&state={SyncServerHost.AppState}", TestContext.Current.CancellationToken);
        string state = HttpUtility.ParseQueryString(start.Headers.Location!.Query)["state"]!;

        (await browser.GetAsync($"/signin-github?code=code&state={state}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await browser.GetAsync($"/signin-github?code=code&state={state}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GitHubsCallback_AfterTenMinutes_IsRefused()
    {
        HttpClient browser = _host.Browser();
        HttpResponseMessage start = await browser.GetAsync($"/signin?port=50123&state={SyncServerHost.AppState}", TestContext.Current.CancellationToken);
        string state = HttpUtility.ParseQueryString(start.Headers.Location!.Query)["state"]!;
        _host.Clock.Now += TimeSpan.FromMinutes(11);

        (await browser.GetAsync($"/signin-github?code=code&state={state}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DecliningOnGitHub_TellsTheAppItWasDenied()
    {
        var query = await _host.SignInRedirectAsync("unused", error: "access_denied");

        query["error"].Should().Be("denied");
        query["state"].Should().Be(SyncServerHost.AppState);
        query["code"].Should().BeNull();
    }

    [Fact]
    public async Task GitHubRefusingTheCode_TellsTheApp()
    {
        var query = await _host.SignInRedirectAsync("unknown-code");

        query["error"].Should().Be("github");
    }

    [Fact]
    public async Task PastTheUserCap_NewAccountsAreRefused_ButExistingOnesSignIn()
    {
        using var host = new SyncServerHost(userCap: 1);
        await host.SignInAsync(1, "first");
        host.GitHub.Users["second"] = new GitHubUser(2, "second");

        var refused = await host.SignInRedirectAsync("second");
        string again = await host.SignInAsync(1, "first");

        refused["error"].Should().Be("full");
        (await host.App(again).GetAsync("/words", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task TheCode_CollectsOneToken()
    {
        _host.GitHub.Users["code"] = new GitHubUser(1, "a");
        string code = (await _host.SignInRedirectAsync("code"))["code"]!;
        HttpClient app = _host.CreateClient();

        (await app.PostAsJsonAsync("/signin/token", new { code }, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await app.PostAsJsonAsync("/signin/token", new { code }, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task TheCode_AfterTwoMinutes_IsRefused()
    {
        _host.GitHub.Users["code"] = new GitHubUser(1, "a");
        string code = (await _host.SignInRedirectAsync("code"))["code"]!;
        _host.Clock.Now += TimeSpan.FromMinutes(3);

        (await _host.CreateClient().PostAsJsonAsync("/signin/token", new { code }, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task TheRedirectUri_FollowsCaddysForwardedScheme()
    {
        HttpClient browser = _host.Browser();
        browser.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        await browser.GetAsync($"/signin?port=50123&state={SyncServerHost.AppState}", TestContext.Current.CancellationToken);

        _host.GitHub.RedirectUris.Should().Equal("https://localhost/signin-github");
    }

    [Fact]
    public async Task SigningInAgain_UsesTheSameAccount()
    {
        string first = await _host.SignInAsync(7, "old-login");
        string words = Envelopes.Of("Kestrel");
        await _host.App(first).SendAsync(Put(words, "\"0\""), TestContext.Current.CancellationToken);

        string second = await _host.SignInAsync(7, "new-login");

        (await _host.App(second).GetStringAsync("/words", TestContext.Current.CancellationToken)).Should().Be(words);
    }

    [Fact]
    public async Task ManySignIns_FromOneAddress_AreRateLimited()
    {
        HttpClient browser = _host.Browser();
        var statuses = new List<HttpStatusCode>();
        for (int i = 0; i < 31; i++)
        {
            statuses.Add((await browser.GetAsync($"/signin?port=50123&state={SyncServerHost.AppState}", TestContext.Current.CancellationToken)).StatusCode);
        }

        statuses.Take(30).Should().AllSatisfy(status => status.Should().Be(HttpStatusCode.Redirect));
        statuses[30].Should().Be(HttpStatusCode.TooManyRequests);
    }

    internal static HttpRequestMessage Put(string json, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/words")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }
}
