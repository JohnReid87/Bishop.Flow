using Wafl.Settings;
using Wafl.Sync;

namespace Wafl.Tests.Sync;

public class SyncFormLogicTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 15, 0, 0, DateTimeKind.Local);

    [Theory]
    [InlineData("", AppSettings.DefaultSyncServer)]
    [InlineData("   ", AppSettings.DefaultSyncServer)]
    [InlineData("https://wafl.example.com", "https://wafl.example.com")]
    [InlineData(" https://wafl.example.com/ ", "https://wafl.example.com")]
    [InlineData("http://localhost:5199", "http://localhost:5199")]
    [InlineData("https://example.com/wafl/", "https://example.com/wafl")]
    public void ParseServer_AcceptsWebAddresses(string text, string expected) =>
        SyncFormLogic.ParseServer(text).Should().Be(expected);

    [Theory]
    [InlineData("wafl.example.com")]
    [InlineData("ftp://wafl.example.com")]
    [InlineData("https://wafl.example.com/?x=1")]
    [InlineData("https://user:pw@wafl.example.com")]
    [InlineData("not a url")]
    public void ParseServer_RefusesAnythingElse(string text) =>
        SyncFormLogic.ParseServer(text).Should().BeNull();

    [Fact]
    public void DescribeAccount_OnTheUsualServer_NamesTheLogin() =>
        SyncFormLogic.DescribeAccount(SignedIn(server: AppSettings.DefaultSyncServer)).Should().Be("Signed in as octocat");

    [Fact]
    public void DescribeAccount_OnAnotherServer_NamesItToo() =>
        SyncFormLogic.DescribeAccount(SignedIn(server: "http://localhost:5199")).Should().Be("Signed in as octocat on localhost:5199");

    [Fact]
    public void DescribeSync_SignedOutWithoutAProblem_IsEmpty() =>
        SyncFormLogic.DescribeSync(new SyncStatus(false, null, null, null, null, null), Now).Should().BeEmpty();

    [Fact]
    public void DescribeSync_SignedOutByTheServer_SaysWhy() =>
        SyncFormLogic.DescribeSync(new SyncStatus(false, null, null, null, "You were signed out.", null), Now)
            .Should().Be("You were signed out.");

    [Fact]
    public void DescribeSync_NotYetSynced_SaysItsSyncing() =>
        SyncFormLogic.DescribeSync(SignedIn(), Now).Should().Be("Syncing…");

    [Fact]
    public void DescribeSync_SyncedToday_GivesTheTimeAndWhatChanged() =>
        SyncFormLogic.DescribeSync(
                SignedIn(synced: new DateTimeOffset(Now.AddHours(-1)), change: "Updated from your account."), Now)
            .Should().Be("Last synced at 14:00. Updated from your account.");

    [Fact]
    public void DescribeSync_Failed_SaysWhyAndWhenItRetries() =>
        SyncFormLogic.DescribeSync(SignedIn(synced: new DateTimeOffset(Now), problem: "couldn't reach the server"), Now)
            .Should().Be("Couldn't sync: couldn't reach the server. Wafl tries again every 15 minutes, and when you save.");

    [Fact]
    public void DescribeSync_FailedWithSyncAutomaticallyOff_PointsToSyncNow() =>
        SyncFormLogic.DescribeSync(
                SignedIn(synced: new DateTimeOffset(Now), problem: "couldn't reach the server") with { Automatic = false }, Now)
            .Should().Be("Couldn't sync: couldn't reach the server. Click Sync now to try again.");

    [Fact]
    public void DescribeSync_WhileSyncing_SaysSo_OverAnEarlierProblem() =>
        SyncFormLogic.DescribeSync(
                SignedIn(synced: new DateTimeOffset(Now), problem: "couldn't reach the server") with { Syncing = true }, Now)
            .Should().Be("Syncing…");

    [Fact]
    public void DescribeSync_SyncAutomaticallyOffWithChangesHere_SaysTheyWait() =>
        SyncFormLogic.DescribeSync(SignedIn(synced: new DateTimeOffset(Now)) with { Automatic = false, Pending = true }, Now)
            .Should().Be("Last synced at 15:00. Changes on this PC are waiting for Sync now.");

    [Fact]
    public void DescribeSync_SyncAutomaticallyOnWithChangesHere_SaysNothingOfThem() =>
        SyncFormLogic.DescribeSync(SignedIn(synced: new DateTimeOffset(Now)) with { Pending = true }, Now)
            .Should().Be("Last synced at 15:00.");

    [Fact]
    public void DescribeSync_NeverSyncedWithSyncAutomaticallyOff_SaysSo() =>
        SyncFormLogic.DescribeSync(SignedIn() with { Automatic = false }, Now).Should().Be("Not synced yet.");

    [Fact]
    public void DescribeSync_WaitingForThePassphrase_SaysSo() =>
        SyncFormLogic.DescribeSync(SignedIn() with { Passphrase = PassphraseNeed.Enter }, Now).Should().Be("Waiting for your passphrase.");

    // Enums as names: internal types can't be a test method's parameters.
    [Theory]
    [InlineData("None", null, null)]
    [InlineData("Choose", null, "Choose")]
    [InlineData("Enter", null, "Enter")]
    [InlineData("Enter", "Reset", "Reset")]
    [InlineData("None", "Change", "Change")]
    public void PanelMode_FollowsWhatWasAskedFor_ElseWhatSyncIsWaitingFor(string need, string? asked, string? expected) =>
        SyncFormLogic.PanelMode(SignedIn() with { Passphrase = Enum.Parse<PassphraseNeed>(need) }, Mode(asked)).Should().Be(Mode(expected));

    [Fact]
    public void PanelMode_SignedOut_IsHidden() =>
        SyncFormLogic.PanelMode(new SyncStatus(false, null, null, null, null, null), PassphraseMode.Change).Should().BeNull();

    [Theory]
    [InlineData("Enter", "Unlock")]
    [InlineData("Choose", "Use this passphrase")]
    [InlineData("Reset", "Use this passphrase")]
    public void PanelButton_UnlocksOrUses(string mode, string expected) =>
        SyncFormLogic.PanelButton(Mode(mode)!.Value).Should().Be(expected);

    [Theory]
    [InlineData("short", "short", "Use at least 12 characters. Suggest one makes four random words.")]
    [InlineData("  eleven ch  ", "  eleven ch  ", "Use at least 12 characters. Suggest one makes four random words.")]
    [InlineData("twelve chars", "twelve chars!", "The two passphrases don't match.")]
    [InlineData("twelve chars", " twelve chars ", null)]
    public void CheckNewPassphrase_NeedsTwelveCharactersTypedTheSameTwice(string passphrase, string again, string? expected) =>
        SyncFormLogic.CheckNewPassphrase(passphrase, again).Should().Be(expected);

    [Fact]
    public void When_OnAnEarlierDay_GivesTheDate() =>
        SyncFormLogic.When(new DateTime(2026, 12, 16, 9, 5, 0), Now).Should().Be("on 16 Dec at 09:05");

    private static PassphraseMode? Mode(string? name) => name is null ? null : Enum.Parse<PassphraseMode>(name);

    private static SyncStatus SignedIn(
        string server = AppSettings.DefaultSyncServer, DateTimeOffset? synced = null, string? problem = null, string? change = null) =>
        new(true, "octocat", server, synced, problem, change);
}
