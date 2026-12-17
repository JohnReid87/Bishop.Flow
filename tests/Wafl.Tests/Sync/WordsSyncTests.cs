using System.IO;
using System.Net.Http;
using Wafl.Sync;

namespace Wafl.Tests.Sync;

public class WordsSyncTests : IDisposable
{
    private const string Server = "https://sync.example";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSyncApi _api = new();
    private readonly SyncStateStore _store;

    public WordsSyncTests()
    {
        // Reversing the bytes stands in for DPAPI, so the tests don't depend on the Windows user.
        _store = new SyncStateStore(_root, bytes => [.. bytes.Reverse()], bytes => [.. bytes.Reverse()]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task SignedOut_SyncCallsNothing()
    {
        _api.Failure = new InvalidOperationException("no network calls while signed out");
        using WordsSync sync = Create(new FakeWordsHost(Words(["Roslyn"])));

        await sync.SyncAsync();

        sync.Status.SignedIn.Should().BeFalse();
        sync.Status.Problem.Should().BeNull();
    }

    [Fact]
    public async Task SignIn_EmptyAccount_UploadsThisPcsWords()
    {
        var host = new FakeWordsHost(Words(["Roslyn"], [new("c sharp", "C#")]));
        using WordsSync sync = Create(host);

        string? problem = await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);

        problem.Should().BeNull();
        _api.Words!.Glossary.Should().Equal("Roslyn");
        _api.Version.Should().Be(1);
        host.Applied.Should().Be(0);
        sync.Status.Should().BeEquivalentTo(new { SignedIn = true, Login = "octocat", Server, Problem = (string?)null });
        _store.Load().Should().BeEquivalentTo(new { Token = "token-abc", Version = 1L, Dirty = false });
    }

    [Fact]
    public async Task SignIn_AccountWithWords_MergesWithTheAccountsReplacementsWinning()
    {
        _api.Words = Words(["Roslyn", "Kestrel"], [new("c sharp", "C#"), new("new get", "NuGet")]);
        _api.Version = 4;
        var host = new FakeWordsHost(Words(["Serilog"], [new("c sharp", "C♯"), new("dapper", "Dapper")]));
        using WordsSync sync = Create(host);

        await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);

        host.Words.Glossary.Should().Equal("Serilog", "Roslyn", "Kestrel");
        host.Words.Replacements.Should().Equal(
            new ReplacementRule("c sharp", "C#"), new ReplacementRule("dapper", "Dapper"), new ReplacementRule("new get", "NuGet"));
        WordsSync.Same(_api.Words!, host.Words).Should().BeTrue();
        _api.Version.Should().Be(5);
        sync.Status.Change.Should().Be("Merged with the words already in your account.");
    }

    [Fact]
    public async Task SignIn_SameWordsAsTheAccount_UploadsNothing()
    {
        _api.Words = Words(["Roslyn"]);
        _api.Version = 2;
        using WordsSync sync = Create(new FakeWordsHost(Words(["Roslyn"])));

        await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);

        _api.Puts.Should().Be(0);
        sync.Status.Change.Should().BeNull();
        _store.Load().Should().BeEquivalentTo(new { Version = 2L, Dirty = false });
    }

    [Theory]
    [InlineData("full", "That server isn't taking new accounts.")]
    [InlineData("github", "GitHub didn't accept the sign-in. Try again.")]
    [InlineData("denied", "The sign-in was cancelled on GitHub.")]
    public async Task SignIn_RefusedByTheServer_SaysWhyAndStaysSignedOut(string error, string expected)
    {
        using WordsSync sync = Create(new FakeWordsHost(Words(["Roslyn"])));

        string? problem = await sync.SignInAsync(
            Server, new FakeBrowser(SignInCallback.Parse(null, error, "s", "s")!), CancellationToken.None);

        problem.Should().Be(expected);
        sync.Status.SignedIn.Should().BeFalse();
    }

    [Fact]
    public async Task SignIn_ServerUnreachable_SaysSo()
    {
        _api.Failure = new HttpRequestException("down");
        using WordsSync sync = Create(new FakeWordsHost(Words(["Roslyn"])));

        string? problem = await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);

        problem.Should().Be("Couldn't sign in: couldn't reach the server.");
        sync.Status.SignedIn.Should().BeFalse();
    }

    [Fact]
    public async Task SignIn_Cancelled_Throws()
    {
        using WordsSync sync = Create(new FakeWordsHost(Words(["Roslyn"])));

        Func<Task> act = () => sync.SignInAsync(Server, Code("abc"), new CancellationToken(canceled: true));

        await act.Should().ThrowAsync<OperationCanceledException>();
        sync.Status.SignedIn.Should().BeFalse();
    }

    [Fact]
    public async Task Pull_NewerVersion_ReplacesThisPcsWords()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        _api.Words = Words(["Roslyn", "Kestrel"]);
        _api.Version = 9;

        await sync.SyncAsync();

        host.Words.Glossary.Should().Equal("Roslyn", "Kestrel");
        _api.Puts.Should().Be(1, "only the sign-in's upload");
        sync.Status.Change.Should().Be("Updated from your account.");
        _store.Load()!.Version.Should().Be(9);
    }

    [Fact]
    public async Task Pull_NothingNew_ChangesNothing()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);

        await sync.SyncAsync();

        host.Applied.Should().Be(0);
        _api.Puts.Should().Be(1);
        sync.Status.Change.Should().BeNull();
        sync.Status.LastSynced.Should().Be(Now);
    }

    [Fact]
    public async Task Save_UploadsBasedOnTheLastVersion()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        host.Words = Words(["Roslyn", "Serilog"]);

        await sync.WordsSavedAsync();

        _api.Words!.Glossary.Should().Equal("Roslyn", "Serilog");
        _api.Version.Should().Be(2);
        _store.Load()!.Dirty.Should().BeFalse();
    }

    [Fact]
    public async Task Save_WhileOffline_IsUploadedAtTheNextSync()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        host.Words = Words(["Roslyn", "Serilog"]);
        _api.Failure = new HttpRequestException("offline");

        await sync.WordsSavedAsync();

        sync.Status.Problem.Should().Be("couldn't reach the server");
        _store.Load()!.Dirty.Should().BeTrue();

        _api.Failure = null;
        await sync.SyncAsync();

        _api.Words!.Glossary.Should().Equal("Roslyn", "Serilog");
        sync.Status.Problem.Should().BeNull();
    }

    [Fact]
    public async Task SameVersion_ButDifferentWordsHere_UploadsThemEvenWithoutTheFlag()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        host.Words = Words(["Roslyn", "Serilog"]);

        await sync.SyncAsync();

        _api.Words!.Glossary.Should().Equal("Roslyn", "Serilog");
    }

    [Fact]
    public async Task Save_AfterAnotherPcUploaded_MergesWithThisPcsReplacementsWinning()
    {
        var host = new FakeWordsHost(Words(["Roslyn"], [new("c sharp", "C#")]));
        using WordsSync sync = await SignedIn(host);
        _api.Words = Words(["Roslyn", "Kestrel"], [new("c sharp", "C♯")]);
        _api.Version = 2;
        host.Words = Words(["Roslyn", "Serilog"], [new("c sharp", "C Sharp!")]);

        await sync.WordsSavedAsync();

        host.Words.Glossary.Should().Equal("Roslyn", "Serilog", "Kestrel");
        host.Words.Replacements.Should().Equal(new ReplacementRule("c sharp", "C Sharp!"));
        WordsSync.Same(_api.Words!, host.Words).Should().BeTrue();
        _api.Version.Should().Be(3);
        sync.Status.Change.Should().Be("Merged with changes from another PC.");
    }

    [Fact]
    public async Task Upload_LosingARaceToAnotherPc_GoesRoundAgain()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        host.Words = Words(["Roslyn", "Serilog"]);
        _api.BeforePut = () =>
        {
            _api.Words = Words(["Roslyn", "Kestrel"]);
            _api.Version = 2;
        };

        await sync.WordsSavedAsync();

        _api.Words!.Glossary.Should().Equal("Roslyn", "Serilog", "Kestrel");
        host.Words.Glossary.Should().Equal("Roslyn", "Serilog", "Kestrel");
        _api.Version.Should().Be(3);
        sync.Status.Problem.Should().BeNull();
    }

    [Fact]
    public async Task ServerLostTheWords_PutsThisPcsBack()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        _api.Words = null;
        _api.Version = 0;

        await sync.SyncAsync();

        _api.Words!.Glossary.Should().Equal("Roslyn");
        host.Applied.Should().Be(0);
    }

    [Fact]
    public async Task UnknownToken_SignsThisPcOutAndSaysWhy()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        _api.Failure = new SyncUnauthorizedException();

        await sync.SyncAsync();

        sync.Status.SignedIn.Should().BeFalse();
        sync.Status.Problem.Should().StartWith("You were signed out");
        _store.Load().Should().BeNull();
        host.Words.Glossary.Should().Equal("Roslyn");
    }

    [Fact]
    public async Task SignOut_RevokesAndForgetsTheToken_KeepingTheWords()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);

        await sync.SignOutAsync();

        _api.SignedOut.Should().BeTrue();
        sync.Status.SignedIn.Should().BeFalse();
        File.Exists(_store.FilePath).Should().BeFalse();
        host.Words.Glossary.Should().Equal("Roslyn");
    }

    [Fact]
    public async Task SignOut_ServerUnreachable_StillSignsOutHere()
    {
        using WordsSync sync = await SignedIn(new FakeWordsHost(Words(["Roslyn"])));
        _api.Failure = new HttpRequestException("down");

        await sync.SignOutAsync();

        sync.Status.SignedIn.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteAccount_DeletesThenSignsOut()
    {
        using WordsSync sync = await SignedIn(new FakeWordsHost(Words(["Roslyn"])));

        string? problem = await sync.DeleteAccountAsync();

        problem.Should().BeNull();
        _api.Deleted.Should().BeTrue();
        sync.Status.SignedIn.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteAccount_ServerUnreachable_StaysSignedIn()
    {
        using WordsSync sync = await SignedIn(new FakeWordsHost(Words(["Roslyn"])));
        _api.Failure = new HttpRequestException("down");

        string? problem = await sync.DeleteAccountAsync();

        problem.Should().Be("Couldn't delete the account: couldn't reach the server.");
        sync.Status.SignedIn.Should().BeTrue();
    }

    [Fact]
    public async Task SignedInState_SurvivesARestart()
    {
        using (await SignedIn(new FakeWordsHost(Words(["Roslyn"]))))
        {
        }

        using WordsSync again = Create(new FakeWordsHost(Words(["Roslyn"])));

        again.Status.Should().BeEquivalentTo(new { SignedIn = true, Login = "octocat", Server });
    }

    [Fact]
    public void Reconcile_NothingArrived_KeepsTheForm()
    {
        SharedWords form = Words(["Roslyn"]);

        WordsSync.Reconcile(form, null).Should().BeSameAs(form);
    }

    [Fact]
    public void Reconcile_WordsArrived_KeepsTheirAdditionsAndTheFormsReplacements()
    {
        SharedWords form = Words(["Roslyn"], [new("c sharp", "C#")]);
        SharedWords arrived = Words(["Kestrel"], [new("c sharp", "C♯"), new("new get", "NuGet")]);

        SharedWords saved = WordsSync.Reconcile(form, arrived);

        saved.Glossary.Should().Equal("Roslyn", "Kestrel");
        saved.Replacements.Should().Equal(new ReplacementRule("c sharp", "C#"), new ReplacementRule("new get", "NuGet"));
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 17, 14, 2, 0, TimeSpan.Zero);

    private WordsSync Create(IWordsHost host) => new(_api, _store, host, new FixedTime(Now));

    private async Task<WordsSync> SignedIn(FakeWordsHost host)
    {
        WordsSync sync = Create(host);
        (await sync.SignInAsync(Server, Code("abc"), CancellationToken.None)).Should().BeNull();
        return sync;
    }

    private static FakeBrowser Code(string code) => new(new SignInCallback(code, null));

    private static SharedWords Words(List<string> glossary, List<ReplacementRule>? replacements = null) =>
        new(glossary, replacements ?? []);
}
