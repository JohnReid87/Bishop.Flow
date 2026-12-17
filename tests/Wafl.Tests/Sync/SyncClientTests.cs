using System.Net;
using System.Net.Http;
using System.Text;
using Wafl.Sync;

namespace Wafl.Tests.Sync;

public class SyncClientTests
{
    private const string Server = "https://sync.example/base";
    private const string Document = """{"Glossary":["Roslyn"],"Replacements":[]}""";

    private readonly FakeHandler _handler = new();
    private readonly SyncClient _client;

    public SyncClientTests() => _client = new SyncClient(new HttpClient(_handler));

    [Fact]
    public async Task RedeemCode_PostsTheCode_AndReturnsTokenAndLogin()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, """{"token":"t0k","login":"octocat"}""");

        SignedInAccount account = await _client.RedeemCodeAsync(Server, "c0de", TestContext.Current.CancellationToken);

        account.Should().Be(new SignedInAccount("t0k", "octocat"));
        _handler.Last!.Method.Should().Be(HttpMethod.Post);
        _handler.Last.RequestUri!.AbsoluteUri.Should().Be("https://sync.example/base/signin/token");
        _handler.LastBody.Should().Be("""{"code":"c0de"}""");
    }

    [Fact]
    public async Task GetWords_ReturnsTheDocumentAndItsVersion_WithTheToken()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, Document, etag: "\"3\"");

        RemoteWords words = await _client.GetWordsAsync(Server, "t0k", TestContext.Current.CancellationToken);

        words.Version.Should().Be(3);
        words.Words!.Glossary.Should().Equal("Roslyn");
        _handler.Last!.Headers.Authorization!.ToString().Should().Be("Bearer t0k");
        _handler.Last.RequestUri!.AbsoluteUri.Should().Be("https://sync.example/base/words");
    }

    [Fact]
    public async Task GetWords_NoneYet_IsVersionZeroWithNoWords()
    {
        _handler.Respond = _ => Json(HttpStatusCode.NoContent, null, etag: "\"0\"");

        RemoteWords words = await _client.GetWordsAsync(Server, "t0k", TestContext.Current.CancellationToken);

        words.Should().Be(new RemoteWords(null, 0));
    }

    [Fact]
    public async Task GetWords_UnreadableDocument_Throws()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, "[1,2]", etag: "\"3\"");

        Func<Task> act = () => _client.GetWordsAsync(Server, "t0k", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<SyncException>().WithMessage("the words on the server weren't readable");
    }

    [Fact]
    public async Task PutWords_SendsIfMatch_AndReturnsTheNewVersion()
    {
        _handler.Respond = _ => Json(HttpStatusCode.NoContent, null, etag: "\"5\"");

        long? version = await _client.PutWordsAsync(Server, "t0k", Document, 4, TestContext.Current.CancellationToken);

        version.Should().Be(5);
        _handler.Last!.Method.Should().Be(HttpMethod.Put);
        _handler.Last.Headers.IfMatch.ToString().Should().Be("\"4\"");
        _handler.LastBody.Should().Be(Document);
    }

    [Fact]
    public async Task PutWords_Stale_ReturnsNull()
    {
        _handler.Respond = _ => Json(HttpStatusCode.PreconditionFailed, null, etag: "\"7\"");

        long? version = await _client.PutWordsAsync(Server, "t0k", Document, 4, TestContext.Current.CancellationToken);

        version.Should().BeNull();
    }

    [Fact]
    public async Task PutWords_TooBig_SaysSo()
    {
        _handler.Respond = _ => Json(HttpStatusCode.RequestEntityTooLarge, null);

        Func<Task> act = () => _client.PutWordsAsync(Server, "t0k", Document, 4, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<SyncException>().WithMessage("*too big*");
    }

    [Fact]
    public async Task UnknownToken_ThrowsUnauthorized()
    {
        _handler.Respond = _ => Json(HttpStatusCode.Unauthorized, null);

        Func<Task> act = () => _client.GetWordsAsync(Server, "t0k", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<SyncUnauthorizedException>();
    }

    [Fact]
    public async Task ServerError_SaysWhichStatus()
    {
        _handler.Respond = _ => Json(HttpStatusCode.InternalServerError, null);

        Func<Task> act = () => _client.SignOutAsync(Server, "t0k", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<SyncException>().WithMessage("the server answered 500");
    }

    [Fact]
    public async Task SignOutAndDeleteAccount_UseTheirEndpoints()
    {
        _handler.Respond = _ => Json(HttpStatusCode.NoContent, null);

        await _client.SignOutAsync(Server, "t0k", TestContext.Current.CancellationToken);
        _handler.Last!.RequestUri!.AbsolutePath.Should().Be("/base/signout");
        _handler.Last.Method.Should().Be(HttpMethod.Post);

        await _client.DeleteAccountAsync(Server, "t0k", TestContext.Current.CancellationToken);
        _handler.Last!.RequestUri!.AbsolutePath.Should().Be("/base/account");
        _handler.Last.Method.Should().Be(HttpMethod.Delete);
    }

    [Theory]
    [InlineData("https://sync.example", "https://sync.example/words")]
    [InlineData("https://sync.example/", "https://sync.example/words")]
    [InlineData("http://localhost:5199/wafl", "http://localhost:5199/wafl/words")]
    public void Address_KeepsTheServersPath(string server, string expected) =>
        SyncClient.Address(server, "words").AbsoluteUri.Should().Be(expected);

    private static HttpResponseMessage Json(HttpStatusCode status, string? body, string? etag = null)
    {
        var response = new HttpResponseMessage(status);
        if (body is not null)
        {
            response.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        if (etag is not null)
        {
            response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(etag);
        }

        return response;
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        public HttpRequestMessage? Last { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return Respond(request);
        }
    }
}
