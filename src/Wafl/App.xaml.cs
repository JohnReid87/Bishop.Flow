using System.Windows;
using System.Windows.Threading;
using Wafl.Audio;
using Wafl.Infrastructure;
using Wafl.Injection;
using Wafl.Input;
using Wafl.Overlay;
using Wafl.Pipeline;
using Wafl.Settings;
using Wafl.Startup;
using Wafl.Suggestions;
using Wafl.Sync;
using Wafl.Transcription;
using Wafl.Tray;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Velopack;

namespace Wafl;

/// <summary>
/// Application entry point. Runs windowless in the tray: bootstraps logging and paths,
/// enforces a single instance, and stands up the tray icon and its state machine.
/// </summary>
internal partial class App : Application, IWordsHost
{
    private const string InstanceName = "Wafl";

    /// <summary>
    /// The entry point. Velopack's hooks run first: on install, update and uninstall the installer
    /// starts the exe with special arguments, handled and exited here before any WPF start-up. Then
    /// the app starts as usual.
    /// </summary>
    [STAThread]
    private static void Main()
    {
        VelopackApp.Build()
            // Uninstalling must not leave the app registered to start at sign-in.
            .OnBeforeUninstallFastCallback(_ => AutoStart.ForCurrentUser().Apply(enabled: false))
            .Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    // The relaunch/single-instance handshake, factored out so its wait/restart decisions are testable
    // over a process seam (see RelaunchCoordinator). Created here so RequestRestart can run before
    // OnStartup completes.
    private readonly RelaunchCoordinator _relaunch = new(new SystemProcessController());

    private SingleInstanceGuard? _instanceGuard;
    private Logger? _logger;

    // The runtime lever behind the tray "Verbose logging" toggle: flipping its MinimumLevel drops the
    // live Serilog level to Debug (and back to Information) with no logger rebuild. Ephemeral by design
    // — it always starts at Information and is never persisted to settings.json.
    private LoggingLevelSwitch? _logLevelSwitch;
    private SettingsStore? _settingsStore;
    private AppPaths? _paths;
    private AppSettings _settings = new();
    private GlossaryStore? _glossaryStore;
    private Glossary _glossary = new();
    private ReplacementsStore? _replacementsStore;
    private Replacements _replacements = new();

    // Replacement suggestions: counts the words the model is unsure of, after each paste.
    private ReplacementSuggestions? _suggestions;

    // The compiled rules the pipeline applies, rebuilt whenever they're saved. Read on the
    // transcription thread; swapped whole (a reference write), so a dictation sees old or new rules.
    private volatile TranscriptReplacer _replacer = TranscriptReplacer.None;
    private SettingsWindow? _settingsWindow;

    // The global "paste last transcript" chord and the injector it re-pastes through. The chord is
    // the one registered at startup; a changed chord applies on the restart that saving it triggers.
    private GlobalHotkey? _pasteHotkey;
    private HotkeyChord? _pasteChord;
    private ITextInjector? _injector;
    private TrayIconController? _tray;
    private RecordingIndicatorWindow? _recordingIndicator;
    private RecordingCues? _recordingCues;
    private IPushToTalkHook? _pttHook;
    private readonly KeyReleaser _keyReleaser = new();

    // Adds the space between back-to-back dictations; the push-to-talk hook resets it on other input.
    private readonly DictationSpacing _spacing = new();
    private AudioCaptureService? _audioCapture;
    private ILocalTranscriptionService? _transcription;
    private DictationPipeline? _pipeline;
    private AppServices? _services;
    private FatalExceptionHandler? _fatalHandler;

    // Offers and downloads the NVIDIA GPU runtime; app-lifetime so a download outlives Settings.
    private GpuSupport? _gpuSupport;

    // Self-updates for a copy installed by the installer; inert in an install.ps1 copy.
    private AppUpdates? _updates;

    // Keeps the glossary and replacements in step with a sync account; idle until someone signs in.
    private WordsSync? _sync;

    /// <summary>
    /// Whether Discord mode (lowercase, punctuation-light output while Discord is foreground) is on.
    /// Loaded from settings at startup and persisted on every tray toggle: the transform is a no-op
    /// outside Discord, so leaving it on is safe and convenient.
    /// </summary>
    private bool _discordMode;

    /// <summary>
    /// The id of the model currently being downloaded, or <c>null</c> when no download is in flight.
    /// Set when a download starts and cleared once it warms up, so the "ready" balloon fires only for
    /// an actual download — a cached-model startup warms up without ever setting this.
    /// </summary>
    private string? _downloadingModelId;

    /// <summary>The tray state machine; the dictation lifecycle drives transitions through this.</summary>
    private TrayIconStateMachine TrayState { get; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // A "Save & Restart" relaunch starts this copy while the old one is still shutting down.
        // Wait for it to release the single-instance mutex first, or we would see ourselves as a
        // second instance and exit immediately, leaving the user with no running app.
        _relaunch.WaitForPriorInstanceExit(e.Args);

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
        LoggingSetup logging = LoggingBootstrap.Configure(paths);
        _logger = logging.Logger;
        _logLevelSwitch = logging.LevelSwitch;
        Log.Information("Wafl {Version} starting", AppVersion.Current);

        // Before anything touches sherpa-onnx: once its native library is bound, it stays bound.
        GpuRuntime.Activate(GpuRuntime.DirectoryFor(paths));

        // Route otherwise-unhandled failures through one handler that logs, flushes the Serilog sink,
        // and shows a tray balloon before we exit — a throw on the dispatcher or a background thread
        // must not vanish this windowless app silently. The balloon reads _tray live, so an early
        // failure (before the tray exists) still logs and flushes; only the balloon no-ops.
        _fatalHandler = new FatalExceptionHandler(_logger, Log.CloseAndFlush, ShowFatalBalloon);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;

        // Unguarded, a throw while standing up settings, the tray, or the dictation graph would kill
        // the app with no trace. Route any such failure through the
        // same handler so it is logged, flushed, and surfaced before we exit.
        try
        {
            StartServices(paths);
        }
        catch (Exception ex)
        {
            _fatalHandler.Handle(ex, "startup");
            Shutdown();
        }
    }

    private void StartServices(AppPaths paths)
    {
        _paths = paths;
        _instanceGuard!.SecondInstanceAttempted += OnSecondInstanceAttempted;

        JsonFileLoadStatus settingsStatus = LoadSettingsAndGlossary(paths);
        // Re-applied every start, so the entry follows the exe if the install moves.
        AutoStart.ForCurrentUser().Apply(_settings.StartWithWindows);
        _updates = new AppUpdates(new VelopackUpdateSource(), () => _settings.CheckForUpdates);
        BuildTray();
        // A missing or corrupt settings file fell back to defaults; surface that now that the tray
        // exists to carry the balloon.
        if (settingsStatus != JsonFileLoadStatus.Loaded)
        {
            _tray!.ShowBalloon("Wafl", "Settings couldn't be read — using defaults");
        }

        BuildRecordingIndicator();
        // Read live, so the Settings toggle applies on the next recording without a restart.
        _recordingCues = new RecordingCues(TrayState, new WindowsCuePlayer(), () => _settings.PlaySounds);
        BuildDictationServices(paths);
        InstallPushToTalk();
        InstallPasteLastTranscriptHotkey();
        StartGpuSupport(paths);
        StartUpdates();
        StartSync(paths);
    }

    /// <summary>
    /// Starts syncing the words with the account this PC is signed in to: now, then every 15 minutes
    /// (and when Settings opens, and on Save). Signed out, it makes no network calls at all.
    /// </summary>
    private void StartSync(AppPaths paths)
    {
        var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Wafl");
        _sync = new WordsSync(new SyncClient(http), new SyncStateStore(paths.SyncDirectory), this, TimeProvider.System);
        _sync.Start();
    }

    Task<SharedWords> IWordsHost.CurrentAsync() =>
        Dispatcher.InvokeAsync(() => new SharedWords([.. _glossary.Terms], [.. _replacements.Rules])).Task;

    Task IWordsHost.ApplyAsync(SharedWords words) => Dispatcher.InvokeAsync(() => ApplySyncedWords(words)).Task;

    /// <summary>
    /// Saves words a sync brought (from the account, or merged with it) in place of this PC's and applies
    /// them as a Save would: replacements from the next dictation, the glossary swapped into the model.
    /// An open Settings window shows them too. Throws if they can't be saved, which the sync reports.
    /// </summary>
    private void ApplySyncedWords(SharedWords words)
    {
        var glossary = new Glossary { Terms = WordLists.CleanTerms(words.Glossary ?? []) };
        var replacements = new Replacements { Rules = WordLists.CleanRules(words.Replacements ?? []) };
        _glossaryStore?.Save(glossary);
        _replacementsStore?.Save(replacements);

        bool termsChanged = !glossary.Terms.SequenceEqual(_glossary.Terms);
        _glossary = glossary;
        _replacements = replacements;
        _replacer = new TranscriptReplacer(_replacements.Rules);
        _settingsWindow?.ShowSyncedWords(new SharedWords([.. glossary.Terms], [.. replacements.Rules]));
        Log.Information(
            "Applied synced words ({GlossaryCount} glossary terms, {ReplacementCount} replacements)",
            glossary.Terms.Count, replacements.Rules.Count);

        if (termsChanged && _settings.GlossaryEnabled)
        {
            _ = ApplyGlossaryAsync(_glossary.Terms, "Glossary updated from your account");
        }
    }

    /// <summary>
    /// Starts the automatic update checks and reports their results: the tray item turns into "Restart
    /// to update" once a version is downloaded, with one balloon to say so. A check the user asked for
    /// always reports back; an automatic one that finds nothing, or fails, stays quiet.
    /// </summary>
    private void StartUpdates()
    {
        if (_updates is not { IsSupported: true })
        {
            return;
        }

        Log.Information("Installed version {Version}", _updates.CurrentVersion);
        string? announced = null;
        _updates.Checked += (_, result) =>
        {
            string? message = null;
            if (result.Outcome == UpdateCheckOutcome.Ready)
            {
                _tray?.SetUpdateReady(result.Version!);
                if (result.Requested || announced != result.Version)
                {
                    announced = result.Version;
                    message = $"Version {result.Version} is ready. Choose \"Restart to update\" in the tray menu, " +
                        "or it installs the next time Wafl starts.";
                }
            }
            else if (result.Requested)
            {
                message = result.Outcome == UpdateCheckOutcome.UpToDate
                    ? $"Wafl is up to date (version {result.Version})."
                    : "Couldn't check for updates. See the log for details.";
            }

            if (message is not null)
            {
                Dispatcher.BeginInvoke(() => _tray?.ShowBalloon("Wafl", message));
            }
        };
        _updates.Start();
    }

    private void OnUpdatesRequested(object? sender, EventArgs e)
    {
        if (_updates is null)
        {
            return;
        }

        if (_updates.ReadyVersion is not null)
        {
            if (_updates.ApplyAndRestart())
            {
                Shutdown();
            }

            return;
        }

        _tray?.ShowBalloon("Wafl", "Checking for updates…");
        _ = _updates.CheckNowAsync(requested: true);
    }

    /// <summary>
    /// Works out whether to offer GPU acceleration (shown in Settings), and confirms with a balloon when
    /// a download started there finishes, since the window may have been closed by then.
    /// </summary>
    private void StartGpuSupport(AppPaths paths)
    {
        var http = new System.Net.Http.HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Wafl");
        var downloader = new GpuRuntimeDownloader(http);
        _gpuSupport = new GpuSupport(
            GpuRuntime.DirectoryFor(paths),
            () => GpuRuntime.IsAvailable,
            NvidiaGpu.IsPresent,
            downloader.InstallAsync,
            downloader.DownloadBytes);

        GpuSupportState previous = _gpuSupport.State;
        _gpuSupport.Changed += (_, _) =>
        {
            GpuSupportState state = _gpuSupport.State;
            if (state == previous)
            {
                return;
            }

            if (previous == GpuSupportState.Downloading)
            {
                string? message = state switch
                {
                    GpuSupportState.Downloaded => "GPU support downloaded — restart from Settings to use it",
                    GpuSupportState.Failed => "GPU support download failed — see Settings",
                    _ => null,
                };
                if (message is not null)
                {
                    Dispatcher.BeginInvoke(() => _tray?.ShowBalloon("Wafl", message));
                }
            }

            previous = state;
        };
        _ = _gpuSupport.DetectAsync();
    }

    /// <summary>
    /// Restarts onto the GPU model after its runtime was downloaded. Every save stores the chosen model,
    /// so the setting is switched to the GPU model first; if the runtime then fails to load, the saved id
    /// falls back to the CPU model as usual.
    /// </summary>
    private void RestartOntoGpu()
    {
        _settings = _settings with { Model = ParakeetModel.Gpu.Id };
        _settingsStore?.Save(_settings);
        RequestRestart();
    }

    /// <summary>
    /// Loads user settings and the glossary into the cached fields, before the services that consume
    /// them are stood up. A missing or corrupt file falls back to defaults / the seeded list; the
    /// returned status lets the caller surface that fallback once the tray exists.
    /// </summary>
    private JsonFileLoadStatus LoadSettingsAndGlossary(AppPaths paths)
    {
        _settingsStore = new SettingsStore(paths);
        JsonFileLoadResult<AppSettings> load = _settingsStore.Load();
        _settings = load.Value;
        _discordMode = _settings.DiscordModeEnabled;

        // The glossary biases Parakeet toward the user's spellings. Like settings, a missing or
        // corrupt file falls back to the seeded defaults so startup always has a usable list.
        _glossaryStore = new GlossaryStore(paths);
        _glossary = _glossaryStore.Load();

        _replacementsStore = new ReplacementsStore(paths);
        _replacements = _replacementsStore.Load();
        _replacer = new TranscriptReplacer(_replacements.Rules);

        return load.Status;
    }

    /// <summary>Constructs the tray icon and wires its menu commands to their handlers.</summary>
    private void BuildTray()
    {
        _tray = new TrayIconController(
            TrayState, _discordMode, _settings.GlossaryEnabled, _settings.ReplacementsEnabled,
            _updates?.IsSupported ?? false);
        _tray.UpdatesRequested += OnUpdatesRequested;
        _tray.SettingsRequested += OnSettingsRequested;
        _tray.QuitRequested += (_, _) => Shutdown();
        _tray.DiscordModeToggled += OnDiscordModeToggled;
        _tray.GlossaryToggled += OnGlossaryToggled;
        _tray.ReplacementsToggled += OnReplacementsToggled;
        _tray.VerboseLoggingToggled += OnVerboseLoggingToggled;
        _tray.OpenLogsFolderRequested += OnOpenLogsFolderRequested;
        _tray.CopyLastTranscriptionRequested += OnCopyLastTranscriptionRequested;
        _tray.AddReplacementRequested += OnAddReplacementRequested;
    }

    /// <summary>
    /// Stands up the click-through overlay that pulses a dot at the cursor while recording/transcribing.
    /// Gated on the user setting; when disabled we simply never create it, so it no-ops entirely.
    /// </summary>
    private void BuildRecordingIndicator()
    {
        if (_settings.ShowRecordingIndicator)
        {
            _recordingIndicator = new RecordingIndicatorWindow(TrayState);
        }
    }

    /// <summary>
    /// Builds the dictation service graph outside the WPF plumbing (see AppBootstrapper), wires its
    /// events, and kicks off the model warm-up. The text injector is constructed here because it
    /// needs the UI Dispatcher — the one WPF dependency the composition root keeps out; it pastes onto
    /// this STA thread. The device / Discord-mode / foreground delegates are read live so a settings
    /// save, the tray's toggle, and the focused app all take effect on the next dictation without a
    /// restart.
    /// </summary>
    private void BuildDictationServices(AppPaths paths)
    {
        var injector = new TextInjector(Dispatcher, _spacing);
        _injector = injector;
        // What replacements and the glossary already cover is read fresh, so a save applies at once.
        _suggestions = new ReplacementSuggestions(
            paths.SuggestionsDirectory,
            () => _settings.SuggestReplacements,
            () => UnsureWordRules.Covered(_replacements.Rules.Select(rule => rule.Replace), _glossary.Terms),
            WindowsDictionary.Open);
        _suggestions.SuggestionAdded += OnSuggestionAdded;
        _services = AppBootstrapper.Build(
            TrayState,
            paths,
            _settings,
            _glossary,
            injector,
            () => _settings.AudioDevice,
            () => _discordMode,
            () => ForegroundWindow.IsDiscord(ForegroundWindow.ProcessName()),
            () => _settings.SaveClips,
            () => _settings.GlossaryEnabled,
            () => _settings.ReplacementsEnabled ? _replacer : TranscriptReplacer.None,
            _suggestions);

        _audioCapture = _services.Capture;
        _audioCapture.MicrophoneUnavailable += OnMicrophoneUnavailable;
        _audioCapture.MaximumDurationReached += OnMaximumDurationReached;
        _audioCapture.SilentRecording += OnSilentRecording;
        _audioCapture.NotHearingChanged += OnNotHearingChanged;

        _transcription = _services.Transcription;
        _transcription.DownloadStarted += OnDownloadStarted;
        _transcription.DownloadProgressChanged += OnDownloadProgressChanged;
        _transcription.ModelReady += OnModelReady;
        _transcription.ModelDownloadFailed += OnModelDownloadFailed;
        _transcription.ModelLoadFailed += OnModelLoadFailed;
        // Loads the speech model warm. Fire-and-forget: the tray shows the downloading/loading state
        // and PTT stays inert until IsReady flips true. WarmUpAsync surfaces expected failures via
        // events; a continuation logs anything unexpected so the task is never silently left faulted.
        _ = _transcription.WarmUpAsync().ContinueWith(
            t => Log.Error(t.Exception, "Transcription warm-up faulted"),
            TaskContinuationOptions.OnlyOnFaulted);

        _pipeline = _services.Pipeline;
        // Ungrey the tray's "Copy last transcription" and "Add replacement…" once a transcript exists.
        _pipeline.LastTranscriptionUpdated += OnLastTranscriptionUpdated;
    }

    /// <summary>
    /// Registers the global "paste last transcript" chord, if one is set. A chord another app already
    /// owns can't be registered; a balloon says so rather than leaving the shortcut silently dead.
    /// </summary>
    private void InstallPasteLastTranscriptHotkey()
    {
        if (_settings.PasteLastTranscriptChord is not { } chord)
        {
            return;
        }

        _pasteChord = chord;
        _pasteHotkey = new GlobalHotkey();
        _pasteHotkey.Pressed += OnPasteLastTranscriptPressed;
        if (!_pasteHotkey.Register(chord))
        {
            _tray?.ShowBalloon(
                "Wafl",
                $"{chord} is already used by another app, so it can't paste your last transcript. Choose another shortcut in Settings.");
        }
    }

    /// <summary>
    /// Pastes the last transcript into the focused app, the same way dictation does. Waits for the
    /// chord's modifiers to be released first so the synthesised Ctrl+V isn't merged with a held Alt or
    /// Win. Nothing happens before the first dictation of the session.
    /// </summary>
    private async void OnPasteLastTranscriptPressed(object? sender, EventArgs e)
    {
        try
        {
            if (_pipeline?.LastTranscription is not { } transcript || _injector is null)
            {
                Log.Information("Paste-last hotkey pressed with no transcript yet");
                return;
            }

            ModifierRelease.MaskMenuActivation();
            if (!await ModifierRelease.WaitAsync(
                    ModifierRelease.IsPhysicallyDown, TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(15)))
            {
                Log.Information("Paste-last hotkey skipped: modifier keys still held after 3 s");
                return;
            }

            Log.Information("Pasting last transcript via hotkey");
            _injector.Inject(transcript);
        }
        catch (Exception ex)
        {
            // async void: an escaping exception would crash the app, so log it instead.
            Log.Error(ex, "Paste-last hotkey failed");
        }
    }

    /// <summary>
    /// Installs the push-to-talk hook and attaches it to the pipeline. Done on the UI thread so its
    /// low-level callbacks ride the WPF message pump. The hook kind follows the configured trigger — a
    /// mouse hook for a mouse button, the keyboard hook for a virtual-key — but both raise the same
    /// press/release events the pipeline consumes.
    /// </summary>
    private void InstallPushToTalk()
    {
        PttTrigger trigger = _settings.PushToTalkTrigger;
        _pttHook = trigger.MouseButton is { } mouseButton
            ? new MousePushToTalkHook(mouseButton)
            : new PushToTalkHook(trigger.KeyboardKey, _keyReleaser);
        _pipeline!.Attach(_pttHook);
        _pttHook.OtherInput += (_, _) => _spacing.Reset();
        _pttHook.Install();
    }

    /// <summary>
    /// A throw on the UI dispatcher. We are already on the UI thread, so log/flush/balloon runs
    /// inline; mark it handled and shut down deliberately rather than letting WPF's default handler
    /// terminate the process with no log flush and no user-visible trace.
    /// </summary>
    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Dictation runs off the UI thread, so a throw from a UI handler needn't end the app; only a
        // run of them (something stuck failing) does.
        e.Handled = true;
        if (_fatalHandler?.HandleRecoverable(e.Exception, "dispatcher") != true)
        {
            Shutdown();
        }
    }

    /// <summary>
    /// A background-thread throw the CLR could not route anywhere else. The process is already on its
    /// way down (<see cref="UnhandledExceptionEventArgs.IsTerminating"/>), so this is best-effort: get
    /// the failure on disk and a balloon up before the runtime finishes tearing us down.
    /// </summary>
    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Exception exception = e.ExceptionObject as Exception
            ?? new InvalidOperationException($"Non-exception fault: {e.ExceptionObject}");
        _fatalHandler?.Handle(exception, "background");
    }

    /// <summary>
    /// Shows the fatal-error balloon, marshalling to the UI thread when called off it (the AppDomain
    /// handler can fire on any thread and the tray surface is UI-thread bound). Uses a blocking
    /// <see cref="Dispatcher.Invoke(Action)"/> so the balloon is posted before a terminating process
    /// tears the dispatcher down.
    /// </summary>
    private void ShowFatalBalloon(string title, string message)
    {
        if (Dispatcher.CheckAccess())
        {
            _tray?.ShowBalloon(title, message);
            return;
        }

        Dispatcher.Invoke(() => _tray?.ShowBalloon(title, message));
    }

    /// <summary>
    /// Persists nothing itself — settings are already saved by the time this runs. Launches a fresh
    /// copy that waits for this process to exit (so the mutex frees), then shuts this one down. Leaves
    /// the app running if the relaunch can't start, so a failure never closes the app out from under
    /// the user.
    /// </summary>
    public void RequestRestart()
    {
        if (_relaunch.RequestRestart(Environment.ProcessPath, Environment.ProcessId))
        {
            Shutdown();
        }
    }

    private void OnDownloadStarted(object? sender, ModelDownloadProgressEventArgs e)
    {
        _downloadingModelId = e.ModelId;
        _tray?.ShowBalloon("Wafl", $"Downloading {e.ModelId} ({e.TotalBytes / 1_000_000} MB)...");
        // The connection is still opening, so there are no bytes to count yet — show "connecting..."
        // rather than a static 0% (which reads as stuck). The first progress tick replaces it.
        _tray?.SetConnecting(e.ModelId);
    }

    private void OnDownloadProgressChanged(object? sender, ModelDownloadProgressEventArgs e) =>
        _tray?.SetDownloadProgress(e.ModelId, e.BytesReceived, e.TotalBytes);

    private void OnModelReady(object? sender, EventArgs e)
    {
        // The backend resolves before ModelReady fires; the tray menu's status line shows it.
        if (_transcription?.BackendDescription is { IsCompletedSuccessfully: true } backend)
        {
            _tray?.SetReady(backend.Result);
        }

        // Only balloon when this warm-up followed an actual download; a cached-model startup leaves
        // _downloadingModelId null. "Ready" fires here (after warm-up), not at byte-completion, so it
        // honestly means dictation works.
        if (_downloadingModelId is not { } modelId)
        {
            return;
        }

        _downloadingModelId = null;
        _tray?.ClearDownloadProgress();
        _tray?.ShowBalloon("Wafl", $"{modelId} ready");
    }

    private void OnModelDownloadFailed(object? sender, EventArgs e)
    {
        _downloadingModelId = null;
        _tray?.ClearDownloadProgress();
        _tray?.SetFailed("Model download failed");
        _tray?.ShowBalloon("Wafl", "Model download failed — check your connection");
    }

    private void OnModelLoadFailed(object? sender, EventArgs e)
    {
        _downloadingModelId = null;
        _tray?.ClearDownloadProgress();
        _tray?.SetFailed("Model failed to load");
        _tray?.ShowBalloon("Wafl", "Model failed to load — see the log for details");
    }

    private void OnMicrophoneUnavailable(object? sender, EventArgs e) =>
        // Raised from the capture worker thread now, so marshal the tray balloon back to the UI thread.
        Dispatcher.Invoke(() => _tray?.ShowBalloon("Wafl", "No microphone found — cannot capture audio"));

    private void OnMaximumDurationReached(object? sender, EventArgs e) =>
        // Raised on the capture thread; BeginInvoke so it never waits on the UI thread.
        Dispatcher.BeginInvoke(() => _tray?.ShowBalloon(
            "Wafl",
            $"Recording stopped at {AudioCaptureService.MaximumClipDuration.TotalMinutes:F0} minutes — transcribing what was captured"));

    // Shown on every silent recording, not rate-limited: nothing was pasted, so each press deserves to
    // say why. Worded for both causes: a muted mic, or a press with nothing said.
    /// <summary>
    /// Says, once per word, that a replacement is suggested for a word the model keeps being unsure of.
    /// Raised on a background thread after a paste; BeginInvoke so it never waits on the UI thread.
    /// </summary>
    private void OnSuggestionAdded(object? sender, string spelling) =>
        Dispatcher.BeginInvoke(() => _tray?.ShowBalloon(
            "Wafl",
            $"Wafl keeps being unsure of \"{spelling}\". There's a suggested replacement for it in Settings, on the Words tab."));

    private void OnSilentRecording(object? sender, EventArgs e) =>
        // Raised on the capture thread; BeginInvoke so it never waits on the UI thread.
        Dispatcher.BeginInvoke(() => _tray?.ShowBalloon(
            "Wafl",
            "Didn't hear anything. If you spoke, check your microphone isn't muted."));

    // The indicator shows it at the pointer, where you're looking; with the indicator turned off, a
    // notification stands in (it can't be taken back when speech arrives, so it's only sent on true).
    private void OnNotHearingChanged(object? sender, bool notHearing)
    {
        if (_recordingIndicator is not null)
        {
            _recordingIndicator.SetNotHearing(notHearing);
        }
        else if (notHearing)
        {
            Dispatcher.BeginInvoke(() => _tray?.ShowBalloon(
                "Wafl", "Can't hear you. Check your microphone isn't muted."));
        }
    }

    private void OnSecondInstanceAttempted(object? sender, EventArgs e) =>
        Dispatcher.Invoke(() =>
        {
            Log.Information("Second instance attempted; showing balloon");
            _tray?.ShowBalloon("Wafl", "Wafl is already running");
        });

    private void OnSettingsRequested(object? sender, EventArgs e) => OpenSettings();

    /// <summary>
    /// Opens Settings on the Words tab with the last dictation's words to click into a replacement. Offers
    /// the model's own text, not the pasted one: that's what a replacement is matched against.
    /// </summary>
    private void OnAddReplacementRequested(object? sender, EventArgs e) =>
        OpenSettings()?.ShowWordsToReplace(_pipeline?.LastRawTranscription);

    /// <summary>Shows the Settings window, opening it or re-focusing the open one; <c>null</c> before the
    /// stores are loaded.</summary>
    private SettingsWindow? OpenSettings()
    {
        if (_settingsStore is null || _glossaryStore is null || _replacementsStore is null)
        {
            return null;
        }

        // Keep a single window: re-focus the open one rather than stacking duplicates.
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return _settingsWindow;
        }

        // Hand the window the transcription service's resolved-backend task so it can show which
        // hardware the model loaded on (or "Loading…" until warm-up finishes). Fall back to an
        // already-detecting task on the off chance the dictation graph isn't up yet.
        Task<string> backendResolved =
            _transcription?.BackendDescription ?? new TaskCompletionSource<string>().Task;
        _settingsWindow = new SettingsWindow(
            _settings, _settingsStore, _glossary, _glossaryStore, _replacements, _replacementsStore,
            backendResolved, _services?.Clips, _gpuSupport, _suggestions,
            _updates?.IsSupported ?? false, _sync);
        // Fetch the account's words, so the window shows the latest.
        _ = _sync?.SyncAsync();
        // Release the paste chord while Settings is open so its capture box can receive that chord,
        // and take it back when the window closes.
        _pasteHotkey?.Unregister();
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            if (_pasteChord is not null)
            {
                _pasteHotkey?.Register(_pasteChord);
            }
        };
        _settingsWindow.RestartRequested += (_, _) => RequestRestart();
        _settingsWindow.GpuRestartRequested += (_, _) => RestartOntoGpu();
        // Keep our cached copies current so reopening the window reflects the just-saved values,
        // even without a restart. The settings still only take effect live on the next launch.
        _settingsWindow.SettingsSaved += (_, args) => OnSettingsSaved(args);
        _settingsWindow.Show();
        return _settingsWindow;
    }

    /// <summary>
    /// Refreshes the cached settings, glossary and replacements after a save, and applies the Words tab
    /// live: the glossary is swapped into the model when its terms or its Use checkbox changed (unless
    /// the save is about to restart the app anyway), replacements apply from the next dictation, and
    /// the tray's ticks follow the Use checkboxes.
    /// </summary>
    private void OnSettingsSaved(SettingsSavedEventArgs args)
    {
        bool termsChanged = !args.Glossary.Terms.SequenceEqual(_glossary.Terms);
        bool wordsChanged = termsChanged || !args.Replacements.Rules.SequenceEqual(_replacements.Rules);
        bool glossaryToggled = args.Settings.GlossaryEnabled != _settings.GlossaryEnabled;
        _settings = args.Settings;
        AutoStart.ForCurrentUser().Apply(_settings.StartWithWindows);
        _glossary = args.Glossary;
        _replacements = args.Replacements;
        _replacer = new TranscriptReplacer(_replacements.Rules);
        _tray?.SetWordToggles(_settings.GlossaryEnabled, _settings.ReplacementsEnabled);
        if (wordsChanged)
        {
            _ = _sync?.WordsSavedAsync();
        }

        if (args.RequiresRestart)
        {
            return;
        }

        if (glossaryToggled)
        {
            _ = ApplyGlossaryAsync(
                _settings.GlossaryEnabled ? _glossary.Terms : [],
                _settings.GlossaryEnabled ? $"Glossary on ({_glossary.Terms.Count} terms)" : "Glossary off");
        }
        else if (termsChanged && _settings.GlossaryEnabled)
        {
            _ = ApplyGlossaryAsync(_glossary.Terms, "Glossary updated");
        }
    }

    /// <summary>
    /// Applies a tray "Use Replacements" toggle: persists it; the next dictation reads it. Mirrored into
    /// an open Settings window so saving that doesn't undo it.
    /// </summary>
    private void OnReplacementsToggled(object? sender, bool enabled)
    {
        _settings = _settings with { ReplacementsEnabled = enabled };
        _settingsStore?.Save(_settings);
        _settingsWindow?.SetWordToggles(_settings.GlossaryEnabled, enabled);
        _tray?.ShowBalloon(
            "Wafl", enabled ? $"Replacements on ({_replacer.Count})" : "Replacements off");
    }

    /// <summary>
    /// Applies a tray "Discord Mode" toggle live: updates the in-memory flag the pipeline reads on the
    /// next dictation, persists it to settings so it survives a restart, and confirms via a balloon.
    /// </summary>
    private void OnDiscordModeToggled(object? sender, bool enabled)
    {
        _discordMode = enabled;
        // AppSettings is immutable: replace the whole cached instance via a with-update rather than
        // mutating in place, so this toggle and the SettingsSaved path share one mutation style.
        _settings = _settings with { DiscordModeEnabled = enabled };
        _settingsStore?.Save(_settings);
        _tray?.ShowBalloon("Wafl", $"Discord mode {(enabled ? "on" : "off")}");
    }

    /// <summary>
    /// Applies a tray "Use Glossary" toggle: persists it, then swaps the glossary into or out of the
    /// running model without a restart (a few seconds' rebuild for Parakeet; dictation keeps working).
    /// </summary>
    private void OnGlossaryToggled(object? sender, bool enabled)
    {
        _settings = _settings with { GlossaryEnabled = enabled };
        _settingsStore?.Save(_settings);
        _settingsWindow?.SetWordToggles(enabled, _settings.ReplacementsEnabled);
        _ = ApplyGlossaryAsync(
            enabled ? _glossary.Terms : [],
            enabled ? $"Glossary on ({_glossary.Terms.Count} terms)" : "Glossary off");
    }

    /// <summary>Swaps <paramref name="terms"/> into the running model, then confirms with a balloon.</summary>
    private async Task ApplyGlossaryAsync(IReadOnlyList<string> terms, string confirmation)
    {
        if (_transcription is null)
        {
            return;
        }

        try
        {
            bool applied = await _transcription.SetGlossaryAsync(terms);
            _tray?.ShowBalloon(
                "Wafl", applied ? confirmation : "Couldn't change the glossary — see the log for details");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Applying the glossary failed");
        }
    }

    /// <summary>
    /// Applies a tray "Verbose logging" toggle live: flips the Serilog level switch to Debug (so the raw
    /// and final transcript Debug events reach wafl-*.log) or back to Information, and confirms via a
    /// balloon. Deliberately session-only — nothing is written to settings.json, so it always resets to
    /// off on the next launch.
    /// </summary>
    private void OnVerboseLoggingToggled(object? sender, bool enabled)
    {
        if (_logLevelSwitch is not null)
        {
            _logLevelSwitch.MinimumLevel = enabled ? LogEventLevel.Debug : LogEventLevel.Information;
        }

        _tray?.ShowBalloon("Wafl", $"Verbose logging {(enabled ? "on" : "off")}");
    }

    /// <summary>Opens the logs folder in Explorer, for checking what happened after a failure.</summary>
    private void OnOpenLogsFolderRequested(object? sender, EventArgs e)
    {
        if (_paths is null)
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _paths.LogsDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not open the logs folder {Path}", _paths.LogsDirectory);
        }
    }

    /// <summary>Enables the tray's <c>Copy last transcription</c> and <c>Add replacement…</c> items the
    /// moment a transcript exists to work from. Fires from the transcription thread; the controller
    /// marshals to the UI thread itself.</summary>
    private void OnLastTranscriptionUpdated(object? sender, EventArgs e) =>
        _tray?.EnableLastTranscriptionItems();

    /// <summary>
    /// Places the last injected transcript back on the clipboard so a mis-targeted paste is recoverable
    /// with a manual Ctrl+V. Copy only — it never re-injects or moves focus. Runs on the UI thread (the
    /// menu click fires there), which the WPF <see cref="Clipboard"/> requires.
    /// </summary>
    private void OnCopyLastTranscriptionRequested(object? sender, EventArgs e)
    {
        if (_pipeline?.LastTranscription is { } transcript)
        {
            Clipboard.SetText(transcript);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("Wafl exiting");
        _pipeline?.Dispose();
        _pttHook?.Dispose();
        _pasteHotkey?.Dispose();
        _audioCapture?.Dispose();
        _transcription?.Dispose();
        _recordingIndicator?.Close();
        _recordingCues?.Dispose();
        _tray?.Dispose();
        _updates?.Dispose();
        _sync?.Dispose();
        _instanceGuard?.Dispose();
        _logger?.Dispose();
        base.OnExit(e);
    }
}
