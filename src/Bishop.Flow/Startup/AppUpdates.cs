using Serilog;

namespace Bishop.Flow.Startup;

/// <summary>What a check for updates found.</summary>
internal enum UpdateCheckOutcome
{
    /// <summary>This is the newest version.</summary>
    UpToDate,

    /// <summary>A newer version is downloaded and installs on restart.</summary>
    Ready,

    /// <summary>The check or download failed (offline, GitHub unreachable, a bad download).</summary>
    Failed,
}

/// <summary>A finished check: what it found, the new version if any, and whether the user asked for it.</summary>
internal sealed record UpdateCheckResult(UpdateCheckOutcome Outcome, string? Version, bool Requested);

/// <summary>
/// Keeps an installed copy up to date. Checks shortly after startup and then daily while the
/// <c>CheckForUpdates</c> setting is on, and whenever the user asks; downloads any newer version in the
/// background, ready to apply on restart. Velopack applies a downloaded update the next time the app
/// starts anyway, so the tray's "Restart to update" only brings that forward.
/// </summary>
internal sealed class AppUpdates : IDisposable
{
    /// <summary>The wait before the first automatic check, so it doesn't compete with model warm-up.</summary>
    internal static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(1);

    /// <summary>The wait between automatic checks.</summary>
    internal static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);

    private readonly IAppUpdateSource _source;
    private readonly Func<bool> _autoCheckEnabled;
    private readonly TimeProvider _clock;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _checking = new(1, 1);

    public AppUpdates(IAppUpdateSource source, Func<bool> autoCheckEnabled, TimeProvider? clock = null)
    {
        _source = source;
        _autoCheckEnabled = autoCheckEnabled;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Raised when a check finishes, on a background thread.</summary>
    public event EventHandler<UpdateCheckResult>? Checked;

    /// <summary>Whether this copy can update itself (installed by the installer, not by install.ps1).</summary>
    public bool IsSupported => _source.IsInstalled;

    /// <summary>The running version, when installed.</summary>
    public string? CurrentVersion => _source.CurrentVersion;

    /// <summary>The downloaded version waiting for a restart, if any.</summary>
    public string? ReadyVersion { get; private set; }

    /// <summary>Starts the automatic checks. Does nothing when this copy can't update itself.</summary>
    public void Start()
    {
        if (IsSupported)
        {
            _ = RunScheduleAsync(_stop.Token);
        }
    }

    /// <summary>
    /// Checks now and downloads any newer version. A check already running is waited for rather than
    /// repeated. <paramref name="requested"/> marks a check the user asked for, so it's always reported.
    /// </summary>
    public async Task<UpdateCheckResult> CheckNowAsync(bool requested)
    {
        await _checking.WaitAsync(_stop.Token);
        UpdateCheckResult result;
        try
        {
            if (ReadyVersion is not null)
            {
                result = new(UpdateCheckOutcome.Ready, ReadyVersion, requested);
            }
            else
            {
                string? version = await _source.DownloadLatestAsync(_stop.Token);
                ReadyVersion = version;
                result = version is null
                    ? new(UpdateCheckOutcome.UpToDate, _source.CurrentVersion, requested)
                    : new(UpdateCheckOutcome.Ready, version, requested);
                Log.Information(
                    "Update check: {Outcome} (running {Current}, found {Version})",
                    result.Outcome, _source.CurrentVersion, version ?? "nothing newer");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning(ex, "Update check failed");
            result = new(UpdateCheckOutcome.Failed, null, requested);
        }
        finally
        {
            _checking.Release();
        }

        Checked?.Invoke(this, result);
        return result;
    }

    /// <summary>
    /// Hands the downloaded update to the updater, which applies it once this process exits and then
    /// restarts the app. Returns whether the caller should now shut down.
    /// </summary>
    public bool ApplyAndRestart()
    {
        if (ReadyVersion is null)
        {
            return false;
        }

        try
        {
            _source.ApplyOnExitAndRestart();
            Log.Information("Restarting to install version {Version}", ReadyVersion);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not start the update to {Version}", ReadyVersion);
            return false;
        }
    }

    private async Task RunScheduleAsync(CancellationToken cancellationToken)
    {
        try
        {
            TimeSpan wait = FirstCheckDelay;
            while (true)
            {
                await Task.Delay(wait, _clock, cancellationToken);
                if (_autoCheckEnabled())
                {
                    await CheckNowAsync(requested: false);
                }

                wait = CheckInterval;
            }
        }
        catch (OperationCanceledException)
        {
            Log.Debug("Update checks stopped for shutdown");
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
