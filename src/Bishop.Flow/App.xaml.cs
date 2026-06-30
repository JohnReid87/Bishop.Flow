using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Bishop.Flow.Audio;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Injection;
using Bishop.Flow.Input;
using Bishop.Flow.Overlay;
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
    private AudioCaptureService? _audioCapture;
    private WhisperTranscriptionService? _transcription;
    private TextInjector? _injector;

    /// <summary>The tray state machine. Later cards drive transitions through this.</summary>
    public TrayIconStateMachine TrayState { get; } = new();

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
        _logger = LoggingBootstrap.Configure(paths);
        Log.Information("Bishop Flow starting");

        _instanceGuard.SecondInstanceAttempted += OnSecondInstanceAttempted;

        // Load user settings before standing up the services that consume them. A missing or
        // corrupt file falls back to defaults; the fallback is surfaced via a tray balloon below.
        _settingsStore = new SettingsStore(paths);
        SettingsLoadResult load = _settingsStore.Load();
        _settings = load.Settings;

        // The glossary primes Whisper's decoder toward .NET spellings. Like settings, a missing or
        // corrupt file falls back to the seeded defaults so startup always has a usable list.
        _glossaryStore = new GlossaryStore(paths);
        _glossary = _glossaryStore.Load();

        _tray = new TrayIconController(TrayState);
        _tray.SettingsRequested += OnSettingsRequested;
        _tray.QuitRequested += (_, _) => Shutdown();

        if (load.Status != SettingsLoadStatus.Loaded)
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
        _audioCapture = new AudioCaptureService(
            TrayState,
            TimeSpan.FromMilliseconds(Math.Max(0, _settings.MinimumClipDurationMs)));
        _audioCapture.CaptureCompleted += OnCaptureCompleted;
        _audioCapture.MicrophoneUnavailable += OnMicrophoneUnavailable;

        // Loads the Whisper model warm. Fire-and-forget: the tray shows the downloading/loading
        // state and PTT stays inert until IsReady flips true.
        string? glossaryPrompt = GlossaryPrompt.Build(_glossary.Terms);
        _transcription = new WhisperTranscriptionService(
            TrayState, paths, WhisperModel.FromId(_settings.Model), glossaryPrompt);
        _transcription.ModelDownloadFailed += OnModelDownloadFailed;
        _transcription.ModelLoadFailed += OnModelLoadFailed;
        // WarmUpAsync surfaces expected failures via events; a continuation logs anything unexpected
        // so the task is never silently discarded and left faulted.
        _ = _transcription.WarmUpAsync().ContinueWith(
            t => Log.Error(t.Exception, "Whisper warm-up faulted"),
            TaskContinuationOptions.OnlyOnFaulted);

        // Pastes the finished transcript into the focused field. Given the UI Dispatcher so its
        // clipboard set runs on this STA thread.
        _injector = new TextInjector(Dispatcher);

        // Installed on the UI thread so its low-level callbacks ride the WPF message pump.
        _pttHook = new PushToTalkHook(_settings.PushToTalkKey);
        _pttHook.PttPressed += OnPttPressed;
        _pttHook.PttReleased += (_, _) => _audioCapture.Stop();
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

    private void OnPttPressed(object? sender, EventArgs e)
    {
        // Until the model is warm, a press does nothing — there is nothing to transcribe into.
        if (_transcription?.IsReady == true)
        {
            _audioCapture?.Start();
        }
    }

    // Event handlers can't be awaited, so we fire the pipeline and observe its Task rather than
    // letting it run as async void — an unobserved fault on this path (native Whisper crash, OOM)
    // would otherwise reach the Dispatcher and terminate the process with no log. This is the
    // hottest path in the app: it runs on every key release.
    private void OnCaptureCompleted(object? sender, byte[] wav) =>
        _ = ProcessCaptureAsync(wav).ContinueWith(
            t => Log.Error(t.Exception, "Capture pipeline failed"),
            TaskContinuationOptions.OnlyOnFaulted);

    private async Task ProcessCaptureAsync(byte[] wav)
    {
        if (_transcription is null)
        {
            return;
        }

        // The tray returns to Idle inside TranscribeAsync; paste once the transcript is in hand.
        string? transcript = await _transcription.TranscribeAsync(wav);
        _injector?.Inject(transcript);
    }

    private void OnModelDownloadFailed(object? sender, EventArgs e) =>
        _tray?.ShowBalloon("Bishop Flow", "Model download failed — check your connection");

    private void OnModelLoadFailed(object? sender, EventArgs e) =>
        _tray?.ShowBalloon("Bishop Flow", "Model failed to load — it may be corrupt; reinstall to re-download");

    private void OnMicrophoneUnavailable(object? sender, EventArgs e) =>
        _tray?.ShowBalloon("Bishop Flow", "No microphone found — cannot capture audio");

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
        _settingsWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("Bishop Flow exiting");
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
