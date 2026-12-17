using System.Net;
using Wafl.Sync;
using static Wafl.Sync.Tests.SignInTests;

namespace Wafl.Sync.Tests;

public sealed class WordsTests : IDisposable
{
    private static readonly string Words = Envelopes.Of("Roslyn");
    private static readonly string Other = Envelopes.Of();

    private readonly SyncServerHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task TheFirstUpload_IsVersionOne_AndComesBackAsSent()
    {
        HttpClient app = _host.App(await _host.SignInAsync(1, "a"));

        HttpResponseMessage put = await app.SendAsync(Put(Words, "\"0\""), TestContext.Current.CancellationToken);
        HttpResponseMessage get = await app.GetAsync("/words", TestContext.Current.CancellationToken);

        put.StatusCode.Should().Be(HttpStatusCode.NoContent);
        put.Headers.ETag!.Tag.Should().Be("\"1\"");
        get.StatusCode.Should().Be(HttpStatusCode.OK);
        get.Headers.ETag!.Tag.Should().Be("\"1\"");
        get.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        (await get.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Be(Words);
    }

    [Fact]
    public async Task AnUploadBasedOnTheLatest_MovesTheVersionOn()
    {
        HttpClient app = _host.App(await _host.SignInAsync(1, "a"));
        await app.SendAsync(Put(Words, "\"0\""), TestContext.Current.CancellationToken);

        HttpResponseMessage put = await app.SendAsync(Put(Other, "\"1\""), TestContext.Current.CancellationToken);

        put.StatusCode.Should().Be(HttpStatusCode.NoContent);
        put.Headers.ETag!.Tag.Should().Be("\"2\"");
        (await app.GetStringAsync("/words", TestContext.Current.CancellationToken)).Should().Be(Other);
    }

    [Theory]
    [InlineData("\"0\"")]
    [InlineData("\"1\"")]
    [InlineData("\"3\"")]
    public async Task AnUploadBasedOnAnOldVersion_IsRefused_WithTheCurrentOne(string ifMatch)
    {
        HttpClient app = _host.App(await _host.SignInAsync(1, "a"));
        await app.SendAsync(Put(Words, "\"0\""), TestContext.Current.CancellationToken);
        await app.SendAsync(Put(Words, "\"1\""), TestContext.Current.CancellationToken);

        HttpResponseMessage put = await app.SendAsync(Put(Other, ifMatch), TestContext.Current.CancellationToken);

        put.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        put.Headers.ETag!.Tag.Should().Be("\"2\"");
        (await app.GetStringAsync("/words", TestContext.Current.CancellationToken)).Should().Be(Words);
    }

    [Fact]
    public async Task AnUpload_WithoutIfMatch_IsRefused()
    {
        HttpClient app = _host.App(await _host.SignInAsync(1, "a"));

        (await app.SendAsync(Put(Words, null), TestContext.Current.CancellationToken)).StatusCode.Should().Be((HttpStatusCode)428);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("1")]
    [InlineData("W/\"1\"")]
    [InlineData("\"-1\"")]
    public async Task AnUpload_WithAnIfMatchThatIsntAVersion_IsRefused(string ifMatch)
    {
        HttpClient app = _host.App(await _host.SignInAsync(1, "a"));

        (await app.SendAsync(Put(Words, ifMatch), TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"glossary\": [\"Roslyn\"]}")]
    [InlineData("{\"v\":1,\"kdf\":\"argon2id\",\"memoryKiB\":131072,\"iterations\":3,\"parallelism\":1,\"salt\":\"c2hvcnQ=\",\"nonce\":\"AAAAAAAAAAAAAAAA\",\"ciphertext\":\"AAAAAAAAAAAAAAAAAAAAAA==\"}")]
    public async Task AnUpload_ThatIsntAnEnvelope_IsRefused_PlainWordsIncluded(string body)
    {
        HttpClient app = _host.App(await _host.SignInAsync(1, "a"));

        (await app.SendAsync(Put(body, "\"0\""), TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AnUpload_OverTheSizeLimit_IsRefused()
    {
        HttpClient app = _host.App(await _host.SignInAsync(1, "a"));
        string huge = $"{{\"ciphertext\": \"{new string('A', Wafl.Words.WordsEnvelope.MaxBytes)}\"}}";

        (await app.SendAsync(Put(huge, "\"0\""), TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    public async Task EachAccount_HasItsOwnWords()
    {
        HttpClient first = _host.App(await _host.SignInAsync(1, "a"));
        HttpClient second = _host.App(await _host.SignInAsync(2, "b"));

        await first.SendAsync(Put(Words, "\"0\""), TestContext.Current.CancellationToken);

        (await second.GetAsync("/words", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task TwoPcs_OnOneAccount_ShareTheWords()
    {
        HttpClient home = _host.App(await _host.SignInAsync(1, "a"));
        HttpClient work = _host.App(await _host.SignInAsync(1, "a"));

        await home.SendAsync(Put(Words, "\"0\""), TestContext.Current.CancellationToken);

        (await work.GetStringAsync("/words", TestContext.Current.CancellationToken)).Should().Be(Words);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Bearer")]
    [InlineData("Bearer not-a-token")]
    [InlineData("Basic abc")]
    public async Task TheAccount_NeedsAToken(string? authorization)
    {
        HttpClient client = _host.CreateClient();
        if (authorization is not null)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);
        }

        (await client.GetAsync("/words", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.SendAsync(Put(Words, "\"0\""), TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsync("/signout", null, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.DeleteAsync("/account", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("\"0\"", 0L)]
    [InlineData(" \"12\" ", 12L)]
    [InlineData("12", null)]
    [InlineData("\"\"", null)]
    [InlineData("\"x\"", null)]
    [InlineData("\"+1\"", null)]
    public void ParseETag_ReadsAQuotedVersion(string value, long? expected) =>
        SyncServer.ParseETag(value).Should().Be(expected);
}
