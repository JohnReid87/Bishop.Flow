using Bishop.Flow.Startup;

namespace Bishop.Flow.Tests.Startup;

public sealed class AppUpdatesTests : IDisposable
{
    private readonly FakeSource _source = new();
    private readonly AppUpdates _updates;

    public AppUpdatesTests() => _updates = new AppUpdates(_source, () => true);

    public void Dispose() => _updates.Dispose();

    [Fact]
    public async Task Check_NothingNewer_IsUpToDate_WithTheRunningVersion()
    {
        UpdateCheckResult result = await _updates.CheckNowAsync(requested: true);

        result.Should().Be(new UpdateCheckResult(UpdateCheckOutcome.UpToDate, "1.0.0", Requested: true));
        _updates.ReadyVersion.Should().BeNull();
    }

    [Fact]
    public async Task Check_NewerVersion_DownloadsIt_AndHoldsItForRestart()
    {
        _source.Latest = "1.1.0";

        UpdateCheckResult result = await _updates.CheckNowAsync(requested: false);

        result.Should().Be(new UpdateCheckResult(UpdateCheckOutcome.Ready, "1.1.0", Requested: false));
        _updates.ReadyVersion.Should().Be("1.1.0");
    }

    [Fact]
    public async Task Check_OnceAnUpdateIsReady_DoesNotDownloadAgain()
    {
        _source.Latest = "1.1.0";
        await _updates.CheckNowAsync(requested: false);

        UpdateCheckResult result = await _updates.CheckNowAsync(requested: true);

        result.Outcome.Should().Be(UpdateCheckOutcome.Ready);
        _source.Downloads.Should().Be(1);
    }

    [Fact]
    public async Task Check_Fails_ReportsFailed_WithoutThrowing()
    {
        _source.Fail = true;

        UpdateCheckResult result = await _updates.CheckNowAsync(requested: true);

        result.Should().Be(new UpdateCheckResult(UpdateCheckOutcome.Failed, null, Requested: true));
    }

    [Fact]
    public async Task Check_RaisesChecked_WithTheResult()
    {
        UpdateCheckResult? raised = null;
        _updates.Checked += (_, r) => raised = r;

        UpdateCheckResult result = await _updates.CheckNowAsync(requested: true);

        raised.Should().Be(result);
    }

    [Fact]
    public void ApplyAndRestart_NothingDownloaded_DoesNothing()
    {
        _updates.ApplyAndRestart().Should().BeFalse();
        _source.Applied.Should().BeFalse();
    }

    [Fact]
    public async Task ApplyAndRestart_WithADownload_HandsOverToTheUpdater()
    {
        _source.Latest = "1.1.0";
        await _updates.CheckNowAsync(requested: false);

        _updates.ApplyAndRestart().Should().BeTrue();
        _source.Applied.Should().BeTrue();
    }

    [Fact]
    public async Task ApplyAndRestart_UpdaterFails_KeepsRunning()
    {
        _source.Latest = "1.1.0";
        await _updates.CheckNowAsync(requested: false);
        _source.Fail = true;

        _updates.ApplyAndRestart().Should().BeFalse();
    }

    [Fact]
    public void IsSupported_FollowsWhetherThisCopyIsInstalled()
    {
        _updates.IsSupported.Should().BeTrue();
        _source.Installed = false;
        _updates.IsSupported.Should().BeFalse();
    }

    private sealed class FakeSource : IAppUpdateSource
    {
        public bool Installed { get; set; } = true;

        public string? Latest { get; set; }

        public bool Fail { get; set; }

        public int Downloads { get; private set; }

        public bool Applied { get; private set; }

        public bool IsInstalled => Installed;

        public string? CurrentVersion => "1.0.0";

        public Task<string?> DownloadLatestAsync(CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new System.Net.Http.HttpRequestException("offline");
            }

            Downloads++;
            return Task.FromResult(Latest);
        }

        public void ApplyOnExitAndRestart()
        {
            if (Fail)
            {
                throw new InvalidOperationException("updater missing");
            }

            Applied = true;
        }
    }
}
