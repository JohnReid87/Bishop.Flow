using System.Net;
using System.Net.Http;
using System.Text;
using Wafl.Sync;

namespace Wafl.Tests.Sync;

public class SyncClientTests
{
    private const string Document = """{"Glossary":["Roslyn"],"Replacements":[]}""";

    private readonly FakeHandler _handler = new();
    private readonly SyncClient _client;

    public SyncClientTests() => _client = new SyncClient(new HttpClient(_handler));

    [Fact]
    public async Task RedeemCode_PostsTheCode_AndReturnsTokenAndLogin()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, """{"token":"t0k","login":"octocat"}""");

        SignedInAccount account = await _client.RedeemCodeAsync("c0de", TestContext.Current.CancellationToken);

        account.Should().Be(new SignedInAccount("t0k", "octocat"));
        _handler.Last!.Method.Should().Be(HttpMethod.Post);
        _handler.Last.RequestUri!.AbsoluteUri.Should().Be("https://wafl.fotm.io/signin/token");
        _handler.LastBody.Should().Be("""{"code":"c0de"}""");
    }

    [Fact]
    public async Task GetWords_ReturnsTheDocumentAsItIs_AndItsVersion_WithTheToken()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, Document, etag: "\"3\"");

        RemoteWords words = await _client.GetWordsAsync("t0k", TestContext.Current.CancellationToken);

        words.Should().Be(new RemoteWords(Document, 3));
        _handler.Last!.Headers.Authorization!.ToString().Should().Be("Bearer t0k");
        _handler.Last.RequestUri!.AbsoluteUri.Should().Be("https://wafl.fotm.io/words");
    }

    [Fact]
    public async Task GetWords_NoneYet_IsVersionZeroWithNoWords()
    {
        _handler.Respond = _ => Json(HttpStatusCode.NoContent, null, etag: "\"0\"");

        RemoteWords words = await _client.GetWordsAsync("t0k", TestContext.Current.CancellationToken);

        words.Should().Be(new RemoteWords(null, 0));
    }

    [Fact]
    public async Task PutWords_SendsIfMatch_AndReturnsTheNewVersion()
    {
        _handler.Respond = _ => Json(HttpStatusCode.NoContent, null, etag: "\"5\"");

        long? version = await _client.PutWordsAsync("t0k", Document, 4, TestContext.Current.CancellationToken);

        version.Should().Be(5);
        _handler.Last!.Method.Should().Be(HttpMethod.Put);
        _handler.Last.Headers.IfMatch.ToString().Should().Be("\"4\"");
        _handler.LastBody.Should().Be(Document);
    }

    [Fact]
    public async Task PutWords_Stale_ReturnsNull()
    {
        _handler.Respond = _ => Json(HttpStatusCode.PreconditionFailed, null, etag: "\"7\"");

        long? version = await _client.PutWordsAsync("t0k", Document, 4, TestContext.Current.CancellationToken);

        version.Should().BeNull();
    }

    [Fact]
    public async Task PutWords_TooBig_SaysSo()
    {
        _handler.Respond = _ => Json(HttpStatusCode.RequestEntityTooLarge, null);

        Func<Task> act = () => _client.PutWordsAsync("t0k", Document, 4, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<SyncException>().WithMessage("*too big*");
    }

    [Fact]
    public async Task UnknownToken_ThrowsUnauthorized()
    {
        _handler.Respond = _ => Json(HttpStatusCode.Unauthorized, null);

        Func<Task> act = () => _client.GetWordsAsync("t0k", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<SyncUnauthorizedException>();
    }

    [Fact]
    public async Task ServerError_SaysWhichStatus()
    {
        _handler.Respond = _ => Json(HttpStatusCode.InternalServerError, null);

        Func<Task> act = () => _client.SignOutAsync("t0k", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<SyncException>().WithMessage("the server answered 500");
    }

    [Fact]
    public async Task SignOutAndDeleteAccount_UseTheirEndpoints()
    {
        _handler.Respond = _ => Json(HttpStatusCode.NoContent, null);

        await _client.SignOutAsync("t0k", TestContext.Current.CancellationToken);
        _handler.Last!.RequestUri!.AbsolutePath.Should().Be("/signout");
        _handler.Last.Method.Should().Be(HttpMethod.Post);

        await _client.DeleteAccountAsync("t0k", TestContext.Current.CancellationToken);
        _handler.Last!.RequestUri!.AbsolutePath.Should().Be("/account");
        _handler.Last.Method.Should().Be(HttpMethod.Delete);
    }

    [Fact]
    public async Task Words_AtEnvelopeLimit_AreAccepted()
    {
        string body = new('x', WordsEnvelope.MaxBytes);
        _handler.Respond = _ => Json(HttpStatusCode.OK, body, "\"1\"");

        RemoteWords words = await _client.GetWordsAsync("token", TestContext.Current.CancellationToken);

        words.Document.Should().Be(body);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Words_OverEnvelopeLimit_AreRejected(bool knownLength)
    {
        _handler.Respond = _ =>
        {
            HttpResponseMessage response = Json(HttpStatusCode.OK, new string('x', WordsEnvelope.MaxBytes + 1), "\"1\"");
            if (!knownLength)
            {
                response.Content.Headers.ContentLength = null;
            }

            return response;
        };

        Func<Task> act = () => _client.GetWordsAsync("token", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task SignIn_RejectsLargeResponseBeforeParsing()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, new string('x', 4097));

        Func<Task> act = () => _client.RedeemCodeAsync("code", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<HttpRequestException>();
    }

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
