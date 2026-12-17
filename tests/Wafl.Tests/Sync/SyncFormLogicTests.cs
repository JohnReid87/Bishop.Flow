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
    public void When_OnAnEarlierDay_GivesTheDate() =>
        SyncFormLogic.When(new DateTime(2026, 12, 16, 9, 5, 0), Now).Should().Be("on 16 Dec at 09:05");

    private static SyncStatus SignedIn(
        string server = AppSettings.DefaultSyncServer, DateTimeOffset? synced = null, string? problem = null, string? change = null) =>
        new(true, "octocat", server, synced, problem, change);
}
