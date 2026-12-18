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
    public async Task SignIn_EmptyAccount_AsksForAPassphraseToBeChosen_UploadingNothing()
    {
        using WordsSync sync = Create(new FakeWordsHost(Words(["Roslyn"])));

        string? problem = await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);

        problem.Should().BeNull();
        sync.Status.Should().BeEquivalentTo(new { SignedIn = true, Passphrase = PassphraseNeed.Choose, HasKey = false, Problem = (string?)null });
        _api.Puts.Should().Be(0);
    }

    [Fact]
    public async Task ChoosePassphrase_EmptyAccount_UploadsThisPcsWordsEncrypted()
    {
        var host = new FakeWordsHost(Words(["Roslyn"], [new("c sharp", "C#")]));
        using WordsSync sync = Create(host);
        await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);

        string? problem = await sync.ChoosePassphraseAsync(FakeSyncApi.Passphrase);

        problem.Should().BeNull();
        _api.Document.Should().NotContain("Roslyn").And.NotContain("sharp");
        _api.Words!.Glossary.Should().Equal("Roslyn");
        _api.Version.Should().Be(1);
        host.Applied.Should().Be(0);
        sync.Status.Should().BeEquivalentTo(new
        {
            SignedIn = true, Login = "octocat", Server, Problem = (string?)null, Passphrase = PassphraseNeed.None, HasKey = true, LastSynced = Now,
        });
        _store.Load().Should().BeEquivalentTo(new { Token = "token-abc", Version = 1L, Dirty = false });
        _store.Load()!.Key.Should().NotBeNull();
    }

    [Fact]
    public async Task ChoosePassphrase_PlainWordsFrom050_MergesThemAndReplacesThemEncrypted()
    {
        _api.PlainWords = Words(["Kestrel"]);
        _api.Version = 3;
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = Create(host);
        await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);
        sync.Status.Passphrase.Should().Be(PassphraseNeed.Choose);

        await sync.ChoosePassphraseAsync(FakeSyncApi.Passphrase);

        host.Words.Glossary.Should().Equal("Roslyn", "Kestrel");
        WordsEnvelope.Read(_api.Document!).Should().NotBeNull();
        _api.Words!.Glossary.Should().Equal("Roslyn", "Kestrel");
        _api.Version.Should().Be(4);
    }

    [Fact]
    public async Task SignedInOn050_AsksForAPassphrase_AndUploadsNothingUntilThen()
    {
        _api.PlainWords = Words(["Roslyn"]);
        _api.Version = 3;
        _store.Save(new SyncState(Server, "token-abc", "octocat", 3, Dirty: false, LastSynced: Now));
        var host = new FakeWordsHost(Words(["Roslyn", "Serilog"]));
        using WordsSync sync = Create(host);

        await sync.WordsSavedAsync();

        sync.Status.Passphrase.Should().Be(PassphraseNeed.Choose);
        _api.Puts.Should().Be(0);
        _store.Load()!.Dirty.Should().BeTrue();

        await sync.ChoosePassphraseAsync(FakeSyncApi.Passphrase);

        _api.Words!.Glossary.Should().Equal("Roslyn", "Serilog");
        WordsEnvelope.Read(_api.Document!).Should().NotBeNull();
    }

    [Fact]
    public async Task WithTheKey_PlainWordsOnTheServer_AreTakenAndUploadedEncrypted()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        _api.PlainWords = Words(["Roslyn", "Kestrel"]);
        _api.Version = 5;

        await sync.SyncAsync();

        host.Words.Glossary.Should().Equal("Roslyn", "Kestrel");
        WordsEnvelope.Read(_api.Document!).Should().NotBeNull();
        _api.Version.Should().Be(6);
        sync.Status.Change.Should().Be("Updated from your account.");
    }

    [Fact]
    public async Task SignIn_EncryptedAccount_AsksForThePassphrase_UploadingNothing()
    {
        _api.Words = Words(["Roslyn"]);
        _api.Version = 4;
        using WordsSync sync = Create(new FakeWordsHost(Words(["Serilog"])));

        await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);

        sync.Status.Should().BeEquivalentTo(new { Passphrase = PassphraseNeed.Enter, HasKey = false, LastSynced = (DateTimeOffset?)null });
        _api.Puts.Should().Be(0);
    }

    [Fact]
    public async Task EnterPassphrase_Wrong_SaysSo_AndKeepsWaiting()
    {
        _api.Words = Words(["Roslyn"]);
        _api.Version = 4;
        using WordsSync sync = Create(new FakeWordsHost(Words(["Serilog"])));
        await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);

        string? problem = await sync.EnterPassphraseAsync("not the passphrase");

        problem.Should().Be("That passphrase isn't right.");
        sync.Status.Passphrase.Should().Be(PassphraseNeed.Enter);
        _store.Load()!.Key.Should().BeNull();
        _api.Puts.Should().Be(0);
    }

    [Fact]
    public async Task SignIn_AccountWithWords_MergesWithTheAccountsReplacementsWinning()
    {
        _api.Words = Words(["Roslyn", "Kestrel"], [new("c sharp", "C#"), new("new get", "NuGet")]);
        _api.Version = 4;
        var host = new FakeWordsHost(Words(["Serilog"], [new("c sharp", "C♯"), new("dapper", "Dapper")]));
        using WordsSync sync = Create(host);

        await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);
        (await sync.EnterPassphraseAsync(FakeSyncApi.Passphrase)).Should().BeNull();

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
        await sync.EnterPassphraseAsync(FakeSyncApi.Passphrase);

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
    public async Task SyncAutomaticallyOff_ASaveWaits_UntilSyncNow()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        await sync.SetAutomatic(false);
        int puts = _api.Puts;
        host.Words = Words(["Roslyn", "Serilog"]);

        await sync.WordsSavedAsync();

        _api.Puts.Should().Be(puts);
        sync.Status.Should().BeEquivalentTo(new { Automatic = false, Pending = true });

        await sync.SyncAsync();

        _api.Words!.Glossary.Should().Equal("Roslyn", "Serilog");
        sync.Status.Pending.Should().BeFalse();
    }

    [Fact]
    public async Task SyncAutomaticallyOff_AutomaticSyncsFetchNothing()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        await sync.SetAutomatic(false);
        _api.Failure = new InvalidOperationException("no network calls while Sync automatically is off");

        await sync.AutoSyncAsync();

        sync.Status.Problem.Should().BeNull();
    }

    [Fact]
    public async Task SyncAutomaticallyTurnedBackOn_SyncsWhatWaited()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        await sync.SetAutomatic(false);
        host.Words = Words(["Roslyn", "Serilog"]);
        await sync.WordsSavedAsync();

        await sync.SetAutomatic(true);

        _api.Words!.Glossary.Should().Equal("Roslyn", "Serilog");
        sync.Status.Should().BeEquivalentTo(new { Automatic = true, Pending = false, Syncing = false });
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
    public async Task SignOut_RevokesAndForgetsTheTokenAndKey_KeepingTheWords()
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
    public async Task PassphraseChangedOnAnotherPc_ForgetsTheKey_AndWaitsForTheNewOne()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        AnotherPcChangesThePassphrase(Words(["Roslyn", "Kestrel"]), "a whole new passphrase");

        await sync.SyncAsync();

        sync.Status.Should().BeEquivalentTo(new { Passphrase = PassphraseNeed.Enter, HasKey = false, Problem = (string?)null });
        _store.Load()!.Key.Should().BeNull();
        host.Words.Glossary.Should().Equal("Roslyn");
        SyncFormLogic.DescribeSync(sync.Status, Now.LocalDateTime).Should().Be("Waiting for your passphrase.");

        (await sync.EnterPassphraseAsync(FakeSyncApi.Passphrase)).Should().Be("That passphrase isn't right.");
        (await sync.EnterPassphraseAsync("a whole new passphrase")).Should().BeNull();

        host.Words.Glossary.Should().Equal("Roslyn", "Kestrel");
        sync.Status.Passphrase.Should().Be(PassphraseNeed.None);
    }

    [Fact]
    public async Task EnterPassphrase_AfterAResetElsewhere_BringsBackWordsOnlyThisPcHad()
    {
        var host = new FakeWordsHost(Words(["Roslyn", "Serilog"]));
        using WordsSync sync = await SignedIn(host);
        AnotherPcChangesThePassphrase(Words(["Kestrel"]), "a whole new passphrase");
        await sync.SyncAsync();

        await sync.EnterPassphraseAsync("a whole new passphrase");

        host.Words.Glossary.Should().Equal("Roslyn", "Serilog", "Kestrel");
        _api.WordsUnder("a whole new passphrase")!.Glossary.Should().Equal("Roslyn", "Serilog", "Kestrel");
    }

    [Fact]
    public async Task SaveWhileWaitingForThePassphrase_IsKeptForLater()
    {
        _api.Words = Words(["Roslyn"]);
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = Create(host);
        await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);
        host.Words = Words(["Roslyn", "Serilog"]);

        await sync.WordsSavedAsync();

        _api.Puts.Should().Be(0);
        sync.Status.Passphrase.Should().Be(PassphraseNeed.Enter);

        await sync.EnterPassphraseAsync(FakeSyncApi.Passphrase);

        _api.Words!.Glossary.Should().Equal("Roslyn", "Serilog");
    }

    [Fact]
    public async Task ChangePassphrase_ReencryptsTheWordsUnderANewSalt()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        string before = WordsEnvelope.Read(_api.Document!)!.Salt;

        string? problem = await sync.ChangePassphraseAsync("a whole new passphrase");

        problem.Should().BeNull();
        WordsEnvelope.Read(_api.Document!)!.Salt.Should().NotBe(before);
        _api.WordsUnder("a whole new passphrase")!.Glossary.Should().Equal("Roslyn");
        _api.Version.Should().Be(2, "uploaded even though the words didn't change");
        sync.Status.Change.Should().Be("Passphrase changed. Your other PCs will ask for it.");
        _store.Load()!.Key.Should().Be(WordsCipher.Unlock("a whole new passphrase", WordsEnvelope.Read(_api.Document!)!));

        await sync.SyncAsync();

        sync.Status.Passphrase.Should().Be(PassphraseNeed.None, "this PC keeps the new key");
    }

    [Fact]
    public async Task ChangePassphrase_BringsInAnotherPcsChangesFirst()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        _api.Words = Words(["Roslyn", "Kestrel"]);
        _api.Version = 2;

        await sync.ChangePassphraseAsync("a whole new passphrase");

        host.Words.Glossary.Should().Equal("Roslyn", "Kestrel");
        _api.WordsUnder("a whole new passphrase")!.Glossary.Should().Equal("Roslyn", "Kestrel");
    }

    [Fact]
    public async Task ChangePassphrase_Offline_KeepsTheOldOne()
    {
        using WordsSync sync = await SignedIn(new FakeWordsHost(Words(["Roslyn"])));
        WordsKey? key = _store.Load()!.Key;
        _api.Failure = new HttpRequestException("down");

        string? problem = await sync.ChangePassphraseAsync("a whole new passphrase");

        problem.Should().Be("Couldn't change the passphrase: couldn't reach the server.");
        _store.Load()!.Key.Should().Be(key);
    }

    [Fact]
    public async Task ResetPassphrase_ReplacesTheAccountsWordsWithThisPcs()
    {
        AnotherPcChangesThePassphrase(Words(["Kestrel"]), "the passphrase nobody remembers");
        _api.Version = 6;
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = Create(host);
        await sync.SignInAsync(Server, Code("abc"), CancellationToken.None);

        string? problem = await sync.ResetPassphraseAsync("a whole new passphrase");

        problem.Should().BeNull();
        _api.WordsUnder("a whole new passphrase")!.Glossary.Should().Equal("Roslyn");
        _api.Version.Should().Be(7);
        host.Words.Glossary.Should().Equal("Roslyn");
        sync.Status.Should().BeEquivalentTo(new { Passphrase = PassphraseNeed.None, HasKey = true, Problem = (string?)null });
        sync.Status.Change.Should().Be("Your account now has this PC's words, under the new passphrase.");
        _store.Load().Should().BeEquivalentTo(new { Version = 7L, Dirty = false });
    }

    [Fact]
    public async Task UnreadableWordsOnTheServer_AreAProblem()
    {
        using WordsSync sync = await SignedIn(new FakeWordsHost(Words(["Roslyn"])));
        _api.Document = "[1,2]";

        await sync.SyncAsync();

        sync.Status.Problem.Should().Be("the words on the server weren't readable");
    }

    [Fact]
    public async Task WordsTooBigForTheServer_AreAProblem_WithNothingUploaded()
    {
        var host = new FakeWordsHost(Words(["Roslyn"]));
        using WordsSync sync = await SignedIn(host);
        host.Words = Words([.. Enumerable.Range(0, 30_000).Select(i => $"Term{i:D5}")]);

        await sync.WordsSavedAsync();

        sync.Status.Problem.Should().Be("your glossary and replacements are too big for the server");
        _api.Puts.Should().Be(1);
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

    private WordsSync Create(IWordsHost host) => new(_api, _store, host, new FixedTime(Now), FakeSyncApi.Cheap);

    // Signed in, with the passphrase chosen (an empty account) or entered.
    private async Task<WordsSync> SignedIn(FakeWordsHost host)
    {
        WordsSync sync = Create(host);
        (await sync.SignInAsync(Server, Code("abc"), CancellationToken.None)).Should().BeNull();
        string? problem = sync.Status.Passphrase == PassphraseNeed.Choose
            ? await sync.ChoosePassphraseAsync(FakeSyncApi.Passphrase)
            : await sync.EnterPassphraseAsync(FakeSyncApi.Passphrase);
        problem.Should().BeNull();
        return sync;
    }

    // Another PC chose a new passphrase (Change passphrase… or Forgot it?) and uploaded these words.
    private void AnotherPcChangesThePassphrase(SharedWords words, string passphrase)
    {
        WordsKey key = WordsCipher.NewKey(passphrase, FakeSyncApi.Cheap);
        _api.Document = WordsCipher.Encrypt(WordsDocument.Write(words.Glossary ?? [], words.Replacements ?? []), key).Write();
        _api.Version++;
    }

    private static FakeBrowser Code(string code) => new(new SignInCallback(code, null));

    private static SharedWords Words(List<string> glossary, List<ReplacementRule>? replacements = null) =>
        new(glossary, replacements ?? []);
}
