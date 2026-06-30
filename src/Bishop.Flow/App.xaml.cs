using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Bishop.Flow.Audio;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Injection;
using Bishop.Flow.Input;
using Bishop.Flow.Overlay;
using Bishop.Flow.Pipeline;
using Bishop.Flow.Settings;
using Bishop.Flow.Transcription;
using Bishop.Flow.Tray;
using Serilog;
using Serilog.Core;

namespace Bishop.Flow;

/// <summary>
/// Application entry point. Runs windowless in the tray: bootstraps logging and paths,
/// enforces a single instance, and stands up the tray icon and its state machine.
/// </summary>
public partial class App : Application
{
    private const string InstanceName = "Bishop.Flow";

    /// <summary>
    /// Command-line flag a "Save &amp; Restart" relaunch passes, followed by the prior process id, so
    /// the fresh copy waits for the old one to release the single-instance mutex before claiming it.
    /// </summary>
    private const string RelaunchAfterArg = "--relaunch-after";

    private SingleInstanceGuard? _instanceGuard;
    private Logger? _logger;
    private SettingsStore? _settingsStore;
    private AppSettings _settings = new();
    private GlossaryStore? _glossaryStore;
    private Glossary _glossary = new();
    private SettingsWindow? _settingsWindow;
    private TrayIconController? _tray;
    private RecordingIndicatorWindow? _recordingIndicator;
    private PushToTalkHook? _pttHook;
    private readonly KeyReleaser _keyReleaser = new();
    private AudioCaptureService? _audioCapture;
    private WhisperTranscriptionService? _transcription;
    private DictationPipeline? _pipeline;

    /// <summary>
    /// Whether Discord mode (lowercase, punctuation-light output while Discord is foreground) is on.
    /// Loaded from settings at startup and persisted on every tray toggle: the transform is a no-op
    /// outside Discord, so leaving it on is safe and convenient. See cards 60 and 62.
    /// </summary>
    private bool _discordMode;

    /// <summary>
    /// The id of the model currently being downloaded, or <c>null</c> when no download is in flight.
    /// Set when a download starts and cleared once it warms up, so the "ready" balloon fires only for
    /// an actual download — a cached-model startup warms up without ever setting this.
    /// </summary>
    private string? _downloadingModelId;

    /// <summary>The tray state machine. Later cards drive transitions through this.</summary>
    private TrayIconStateMachine TrayState { get; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // A "Save & Restart" relaunch starts this copy while the old one is still shutting down.
        // Wait for it to release the single-instance mutex first, or we would see ourselves as a
        // second instance and exit immediately, leaving the user with no running app.
        WaitForPriorInstanceExit(e.Args);

        _instanceGuard = new SingleInstanceGuard(InstanceName);
        if (!_instanceGuard.IsFirstInstance)
        {
            // A copy is already running — wake it so it can surface itself, then leave.
            _instanceGuard.SignalFirstInstance();
            _instanceGuard.Dispose();
            _instanceGuard = null;
            Shutdown();
            return;
        }

        AppPaths paths = AppPaths.CreateDefault();
        paths.EnsureDirectoriesExist();
        _logger = LoggingBootstrap.Configure(paths);
        Log.Information("Bishop Flow starting");

        _instanceGuard.SecondInstanceAttempted += OnSecondInstanceAttempted;

        // Load user settings before standing up the services that consume them. A missing or
        // corrupt file falls back to defaults; the fallback is surfaced via a tray balloon below.
        _settingsStore = new SettingsStore(paths);
        JsonFileLoadResult<AppSettings> load = _settingsStore.Load();
        _settings = load.Value;
        _discordMode = _settings.DiscordModeEnabled;

        // The glossary primes Whisper's decoder toward .NET spellings. Like settings, a missing or
        // corrupt file falls back to the seeded defaults so startup always has a usable list.
        _glossaryStore = new GlossaryStore(paths);
        _glossary = _glossaryStore.Load();

        _tray = new TrayIconController(TrayState, _discordMode);
        _tray.SettingsRequested += OnSettingsRequested;
        _tray.QuitRequested += (_, _) => Shutdown();
        // Manual recovery: clear the full modifier set (Win/Ctrl/Shift/Alt) on demand, in case one is
        // left logically held, without needing a reboot.
        _tray.ReleaseStuckKeysRequested += (_, _) => _keyReleaser.Release(KeyReleaser.AllModifiers);
        _tray.DiscordModeToggled += OnDiscordModeToggled;

        if (load.Status != JsonFileLoadStatus.Loaded)
        {
            _tray.ShowBalloon("Bishop Flow", "Settings couldn't be read — using defaults");
        }

        // Click-through overlay that pulses a dot at the cursor while recording/transcribing. Gated
        // on the user setting; when disabled we simply never create it, so it no-ops entirely.
        if (_settings.ShowRecordingIndicator)
        {
            _recordingIndicator = new RecordingIndicatorWindow(TrayState);
        }

        // Constructed on the UI thread so NAudio marshals its capture callbacks back here.
        // The device provider closes over the _settings field (kept current after a save, card 40) so a
        // changed input device applies on the next capture without a restart.
        _audioCapture = new AudioCaptureService(
            TrayState,
            TimeSpan.FromMilliseconds(Math.Max(0, _settings.MinimumClipDurationMs)),
            () => _settings.AudioDevice);
        _audioCapture.MicrophoneUnavailable += OnMicrophoneUnavailable;

        // Loads the Whisper model warm. Fire-and-forget: the tray shows the downloading/loading
        // state and PTT stays inert until IsReady flips true.
        string? glossaryPrompt = GlossaryPrompt.Build(_glossary.Terms);
        _transcription = new WhisperTranscriptionService(
            TrayState, paths, WhisperModel.FromId(_settings.Model), glossaryPrompt);
        _transcription.DownloadStarted += OnDownloadStarted;
        _transcription.DownloadProgressChanged += OnDownloadProgressChanged;
        _transcription.ModelReady += OnModelReady;
        _transcription.ModelDownloadFailed += OnModelDownloadFailed;
        _transcription.ModelLoadFailed += OnModelLoadFailed;
        // WarmUpAsync surfaces expected failures via events; a continuation logs anything unexpected
        // so the task is never silently discarded and left faulted.
        _ = _transcription.WarmUpAsync().ContinueWith(
            t => Log.Error(t.Exception, "Whisper warm-up faulted"),
            TaskContinuationOptions.OnlyOnFaulted);

        // Pastes the finished transcript into the focused field. Given the UI Dispatcher so its
        // clipboard set runs on this STA thread.
        var injector = new TextInjector(Dispatcher);

        // The pipeline owns the PTT -> capture -> transcribe -> inject wiring; App just builds the
        // services and hands them over. The Discord-mode flag and the foreground-window check are read
        // through closures so the tray's live toggle and the focused app both take effect on the next
        // dictation — the formatter only fires when the toggle is on and Discord is foreground.
        _pipeline = new DictationPipeline(
            _audioCapture,
            _transcription,
            injector,
            () => _discordMode,
            () => ForegroundWindow.IsDiscord(ForegroundWindow.ProcessName()));

        // Installed on the UI thread so its low-level callbacks ride the WPF message pump.
        _pttHook = new PushToTalkHook(_settings.PushToTalkKey, _keyReleaser);
        _pipeline.Attach(_pttHook);
        _pttHook.Install();
    }

    /// <summary>
    /// When launched by a "Save &amp; Restart" relaunch, blocks until the prior process exits so its
    /// single-instance mutex is released. Bounded so a wedged old process can never hang startup —
    /// the worst case is the guard then treating this launch as a second instance, which is no worse
    /// than today. A no-op on a normal launch (no flag) or if the prior process is already gone.
    /// </summary>
    private static void WaitForPriorInstanceExit(string[] args)
    {
        int flagIndex = Array.IndexOf(args, RelaunchAfterArg);
        if (flagIndex < 0 || flagIndex + 1 >= args.Length || !int.TryParse(args[flagIndex + 1], out int priorPid))
        {
            return;
        }

        try
        {
            using Process prior = Process.GetProcessById(priorPid);
            prior.WaitForExit(5000);
        }
        catch (ArgumentException)
        {
            // No process with that id — the prior instance already exited, so the mutex is free.
        }
    }

    /// <summary>
    /// Persists nothing itself — settings are already saved by the time this runs. Launches a fresh
    /// copy that waits for this process to exit (so the mutex frees), then shuts this one down. Leaves
    /// the app running if the relaunch can't start, so a failure never closes the app out from under
    /// the user.
    /// </summary>
    public void RequestRestart()
    {
        string? exePath = Environment.ProcessPath;
        if (exePath is null)
        {
            Log.Error("Cannot restart: process path is unknown");
            return;
        }

        try
        {
            Log.Information("Restarting to apply settings");
            Process.Start(new ProcessStartInfo(exePath, $"{RelaunchAfterArg} {Environment.ProcessId}")
            {
                UseShellExecute = false,
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to launch replacement instance; leaving the current one running");
            return;
        }

        Shutdown();
    }

    private void OnDownloadStarted(object? sender, ModelDownloadProgressEventArgs e)
    {
        _downloadingModelId = e.ModelId;
        _tray?.ShowBalloon("Bishop Flow", $"Downloading {e.ModelId} ({e.TotalBytes / 1_000_000} MB)...");
        // The connection is still opening, so there are no bytes to count yet — show "connecting..."
        // rather than a static 0% (which reads as stuck). The first progress tick replaces it.
        _tray?.SetConnecting(e.ModelId);
    }

    private void OnDownloadProgressChanged(object? sender, ModelDownloadProgressEventArgs e) =>
        _tray?.SetDownloadProgress(e.ModelId, e.BytesReceived, e.TotalBytes);

    private void OnModelReady(object? sender, EventArgs e)
    {
        // Only balloon when this warm-up followed an actual download; a cached-model startup leaves
        // _downloadingModelId null. "Ready" fires here (after warm-up), not at byte-completion, so it
        // honestly means dictation works.
        if (_downloadingModelId is not { } modelId)
        {
            return;
        }

        _downloadingModelId = null;
        _tray?.ClearDownloadProgress();
        _tray?.ShowBalloon("Bishop Flow", $"{modelId} ready");
    }

    private void OnModelDownloadFailed(object? sender, EventArgs e)
    {
        _downloadingModelId = null;
        _tray?.ClearDownloadProgress();
        _tray?.ShowBalloon("Bishop Flow", "Model download failed — check your connection");
    }

    private void OnModelLoadFailed(object? sender, EventArgs e)
    {
        _downloadingModelId = null;
        _tray?.ClearDownloadProgress();
        _tray?.ShowBalloon("Bishop Flow", "Model failed to load — it may be corrupt; reinstall to re-download");
    }

    private void OnMicrophoneUnavailable(object? sender, EventArgs e) =>
        // Raised from the capture worker thread now, so marshal the tray balloon back to the UI thread.
        Dispatcher.Invoke(() => _tray?.ShowBalloon("Bishop Flow", "No microphone found — cannot capture audio"));

    private void OnSecondInstanceAttempted(object? sender, EventArgs e) =>
        Dispatcher.Invoke(() =>
        {
            Log.Information("Second instance attempted; showing balloon");
            _tray?.ShowBalloon("Bishop Flow", "Bishop Flow is already running");
        });

    private void OnSettingsRequested(object? sender, EventArgs e)
    {
        if (_settingsStore is null || _glossaryStore is null)
        {
            return;
        }

        // Keep a single window: re-focus the open one rather than stacking duplicates.
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, _settingsStore, _glossary, _glossaryStore);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.RestartRequested += (_, _) => RequestRestart();
        // Keep our cached copies current so reopening the window reflects the just-saved values,
        // even without a restart. The settings still only take effect live on the next launch.
        _settingsWindow.SettingsSaved += (_, args) =>
        {
            _settings = args.Settings;
            _glossary = args.Glossary;
        };
        _settingsWindow.Show();
    }

    /// <summary>
    /// Applies a tray "Discord Mode" toggle live: updates the in-memory flag the pipeline reads on the
    /// next dictation, persists it to settings so it survives a restart, and confirms via a balloon.
    /// </summary>
    private void OnDiscordModeToggled(object? sender, bool enabled)
    {
        _discordMode = enabled;
        _settings.DiscordModeEnabled = enabled;
        _settingsStore?.Save(_settings);
        _tray?.ShowBalloon("Bishop Flow", $"Discord mode {(enabled ? "on" : "off")}");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("Bishop Flow exiting");
        _pipeline?.Dispose();
        _pttHook?.Dispose();
        _audioCapture?.Dispose();
        _transcription?.Dispose();
        _recordingIndicator?.Close();
        _tray?.Dispose();
        _instanceGuard?.Dispose();
        _logger?.Dispose();
        base.OnExit(e);
    }
}
