using System.Diagnostics.CodeAnalysis;
using System.Windows.Media;

namespace Wafl.Tray;

/// <summary>
/// Owns the tray surface (<see cref="ITrayIconSurface"/>) and its context menu, and keeps the shown
/// glyph in sync with a <see cref="TrayIconStateMachine"/>. The surface is UI-thread bound;
/// transitions can be raised from background threads (the PTT capture worker and the transcription task),
/// so <see cref="OnStateChanged"/> marshals back onto the UI thread (via <see cref="ITrayIconSurface.Post"/>)
/// before touching the glyph. The menu structure and the state→glyph logic live here so they can be
/// exercised against a fake surface; the real WPF objects live in <see cref="WpfTrayIconSurface"/>.
/// </summary>
internal sealed class TrayIconController : IDisposable
{
    /// <summary>The idle tooltip, restored whenever no model download is in flight.</summary>
    private const string DefaultToolTip = "Wafl";

    private readonly ITrayIconSurface _surface;
    private readonly TrayIconStateMachine _stateMachine;

    // The current state's pre-built frames; the surface's animation tick cycles them to animate the
    // glyph (breathing ring / orbiting arc), mirroring the cursor overlay. A single-frame state is static.
    private IReadOnlyList<ImageSource> _frames = Array.Empty<ImageSource>();
    private int _frameIndex;

    /// <summary>Raised when the user clicks the <c>Settings…</c> menu item.</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>Raised when the user clicks the <c>Quit</c> menu item.</summary>
    public event EventHandler? QuitRequested;

    /// <summary>Raised when the user clicks the <c>Copy last transcription</c> menu item, so the host can
    /// place the last injected transcript back on the clipboard.</summary>
    public event EventHandler? CopyLastTranscriptionRequested;

    /// <summary>Raised when the user clicks <c>Add replacement…</c>, so the host can open Settings on the
    /// Words tab with the last transcript's words ready to pick.</summary>
    public event EventHandler? AddReplacementRequested;

    /// <summary>Raised when the user toggles the checkable <c>Discord Mode</c> menu item, carrying the
    /// new checked state so the host can apply it live and persist it.</summary>
    public event EventHandler<bool>? DiscordModeToggled;

    /// <summary>Raised when the user toggles the checkable <c>Use Glossary</c> item, carrying the new
    /// checked state so the host can persist it and swap the glossary in or out of the model live.</summary>
    public event EventHandler<bool>? GlossaryToggled;

    /// <summary>Raised when the user toggles the checkable <c>Use Replacements</c> item, carrying the new
    /// checked state so the host can persist it; the next dictation reads it.</summary>
    public event EventHandler<bool>? ReplacementsToggled;

    /// <summary>Raised when the user toggles the checkable <c>Verbose logging</c> menu item, carrying the
    /// new checked state so the host can flip the Serilog level at runtime. Unlike Discord Mode this is
    /// a session-only diagnostic and is never persisted.</summary>
    public event EventHandler<bool>? VerboseLoggingToggled;

    /// <summary>Raised when the user clicks <c>Open logs folder</c>, so the host can open it in Explorer.</summary>
    public event EventHandler? OpenLogsFolderRequested;

    /// <summary>Raised when the user clicks the updates item: <c>Check for updates</c>, or
    /// <c>Restart to update…</c> once <see cref="SetUpdateReady"/> has been called.</summary>
    public event EventHandler? UpdatesRequested;

    // Pure WPF bootstrap: wires the live tray surface and delegates to the testable constructor.
    // Excluded from coverage like the app's other WPF shell entry points (App.xaml.cs).
    [ExcludeFromCodeCoverage]
    public TrayIconController(
        TrayIconStateMachine stateMachine, bool discordModeEnabled, bool glossaryEnabled, bool replacementsEnabled,
        bool updatesSupported)
        : this(stateMachine, discordModeEnabled, new WpfTrayIconSurface(), glossaryEnabled, updatesSupported, replacementsEnabled)
    {
    }

    internal TrayIconController(
        TrayIconStateMachine stateMachine,
        bool discordModeEnabled,
        ITrayIconSurface surface,
        bool glossaryEnabled = true,
        bool updatesSupported = false,
        bool replacementsEnabled = true)
    {
        _stateMachine = stateMachine;
        _surface = surface;

        _surface.ToolTipText = DefaultToolTip;
        _surface.BuildMenu(BuildMenuModel(discordModeEnabled, glossaryEnabled, updatesSupported, replacementsEnabled));
        _surface.CommandInvoked += OnCommandInvoked;
        _surface.AnimationTick += OnAnimationTick;
        _surface.TaskbarThemeChanged += OnTaskbarThemeChanged;

        ApplyState(stateMachine.Current);

        _stateMachine.StateChanged += OnStateChanged;
    }

    /// <summary>
    /// The fixed tray context-menu structure, in groups: the status line, the dictation action, the
    /// dictation toggles, the app items (with the diagnostics tucked into a Troubleshooting submenu, and
    /// <c>Check for updates</c> in a copy that can update itself), and Quit. The <c>Use Glossary</c>,
    /// <c>Use Replacements</c> and <c>Discord Mode</c> ticks reflect <paramref name="glossaryEnabled"/>,
    /// <paramref name="replacementsEnabled"/> and <paramref name="discordModeEnabled"/>. The
    /// <c>Verbose logging</c> tick is always seeded off — it is an ephemeral diagnostic that resets
    /// every launch and is never persisted.
    /// </summary>
    internal static IReadOnlyList<TrayMenuItem> BuildMenuModel(
        bool discordModeEnabled, bool glossaryEnabled = true, bool updatesSupported = false,
        bool replacementsEnabled = true) =>
    [
        TrayMenuItem.Status(LoadingStatus),
        TrayMenuItem.Separator,
        // Both start greyed out — nothing has been dictated yet. EnableLastTranscriptionItems flips them
        // on after the first non-empty transcript of the session.
        TrayMenuItem.Action("Copy last transcription", TrayCommand.CopyLastTranscription, isEnabled: false),
        TrayMenuItem.Action("Add replacement…", TrayCommand.AddReplacement, isEnabled: false),
        TrayMenuItem.Separator,
        TrayMenuItem.Checkable("Use Glossary", TrayCommand.Glossary, glossaryEnabled),
        TrayMenuItem.Checkable("Use Replacements", TrayCommand.Replacements, replacementsEnabled),
        TrayMenuItem.Checkable("Discord Mode", TrayCommand.DiscordMode, discordModeEnabled),
        TrayMenuItem.Separator,
        TrayMenuItem.Action("Settings…", TrayCommand.Settings),
        .. (updatesSupported ? [TrayMenuItem.Action(CheckForUpdatesHeader, TrayCommand.Updates)] : Array.Empty<TrayMenuItem>()),
        TrayMenuItem.Submenu(
            "Troubleshooting",
            TrayMenuItem.Checkable("Verbose logging", TrayCommand.VerboseLogging, false),
            TrayMenuItem.Action("Open logs folder", TrayCommand.OpenLogsFolder)),
        TrayMenuItem.Separator,
        TrayMenuItem.Action("Quit", TrayCommand.Quit),
    ];

    /// <summary>The updates item before an update is downloaded.</summary>
    internal const string CheckForUpdatesHeader = "Check for updates";

    /// <summary>Turns the updates item into <c>Restart to update to {version}</c>.</summary>
    public void SetUpdateReady(string version) =>
        _surface.Post(() => _surface.SetItemHeader(TrayCommand.Updates, $"Restart to update to {version}"));

    /// <summary>The status line until the model reports in.</summary>
    internal const string LoadingStatus = "Loading the speech model…";

    /// <summary>Shows the model as ready on <paramref name="backend"/>, e.g. "NVIDIA GPU (CUDA)".</summary>
    public void SetReady(string backend) => SetStatus($"Ready · {backend}");

    /// <summary>Shows that the model failed, in <paramref name="text"/>, e.g. "Model failed to load".</summary>
    public void SetFailed(string text) => SetStatus(text);

    private void SetStatus(string text) => _surface.Post(() => _surface.StatusText = text);

    /// <summary>
    /// Enables the (initially greyed-out) <c>Copy last transcription</c> and <c>Add replacement…</c> items
    /// once a transcript exists to work from. Marshals to the UI thread because transcription completes off
    /// it. Idempotent — re-enabling an already-enabled item is harmless.
    /// </summary>
    public void EnableLastTranscriptionItems() =>
        _surface.Post(() =>
        {
            _surface.SetItemEnabled(TrayCommand.CopyLastTranscription, true);
            _surface.SetItemEnabled(TrayCommand.AddReplacement, true);
        });

    /// <summary>
    /// Brings the <c>Use Glossary</c> and <c>Use Replacements</c> ticks in line with a change made in
    /// Settings, which has its own checkboxes for them.
    /// </summary>
    public void SetWordToggles(bool glossaryEnabled, bool replacementsEnabled) =>
        _surface.Post(() =>
        {
            _surface.SetItemChecked(TrayCommand.Glossary, glossaryEnabled);
            _surface.SetItemChecked(TrayCommand.Replacements, replacementsEnabled);
        });

    /// <summary>Shows an informational tray balloon.</summary>
    public void ShowBalloon(string title, string message) => _surface.ShowBalloon(title, message);

    /// <summary>
    /// Sets the tray tooltip to live model-download progress, e.g.
    /// <c>Wafl - downloading small.en 142/466 MB (30%)</c>. Marshals to the UI thread since
    /// download progress is reported off it.
    /// </summary>
    public void SetDownloadProgress(string modelId, long bytesReceived, long totalBytes)
    {
        SetToolTip(FormatDownloadToolTip(modelId, bytesReceived, totalBytes));
        SetStatus(FormatDownloadStatus(bytesReceived, totalBytes));
    }

    /// <summary>
    /// Sets the tray tooltip to <c>Wafl - downloading small.en — connecting...</c> for the gap
    /// between a download starting and the first byte landing — the HTTP connection is opening and
    /// there are genuinely no bytes to count yet, so a static <c>0%</c> would read as "stuck". The
    /// first <see cref="SetDownloadProgress"/> tick replaces it.
    /// </summary>
    public void SetConnecting(string modelId)
    {
        SetToolTip(FormatConnectingToolTip(modelId));
        SetStatus("Downloading the speech model…");
    }

    /// <summary>Reverts the tray tooltip to the idle <c>Wafl</c> text once a download ends.</summary>
    public void ClearDownloadProgress() => SetToolTip(DefaultToolTip);

    /// <summary>Formats the pre-bytes "connecting" tooltip shown between download start and the first
    /// progress report.</summary>
    internal static string FormatConnectingToolTip(string modelId) =>
        $"{DefaultToolTip} - downloading {modelId} — connecting...";

    /// <summary>
    /// Formats the live download tooltip. Sizes are decimal megabytes (÷1,000,000) and the percentage
    /// is clamped to 0–99% until the bytes finish, since the total is only approximate.
    /// </summary>
    internal static string FormatDownloadToolTip(string modelId, long bytesReceived, long totalBytes)
    {
        long receivedMb = bytesReceived / 1_000_000;
        long totalMb = totalBytes / 1_000_000;
        return $"{DefaultToolTip} - downloading {modelId} {receivedMb}/{totalMb} MB ({DownloadPercent(bytesReceived, totalBytes)}%)";
    }

    /// <summary>The status line during a download, e.g. "Downloading the speech model · 42%".</summary>
    internal static string FormatDownloadStatus(long bytesReceived, long totalBytes) =>
        $"Downloading the speech model · {DownloadPercent(bytesReceived, totalBytes)}%";

    // Clamped to 0–99% until the bytes finish, since the total is only approximate.
    private static int DownloadPercent(long bytesReceived, long totalBytes) =>
        totalBytes > 0 ? (int)Math.Clamp(bytesReceived * 100 / totalBytes, 0, 99) : 0;

    private void SetToolTip(string text) => _surface.Post(() => _surface.ToolTipText = text);

    private void OnCommandInvoked(object? sender, TrayMenuCommand command)
    {
        switch (command.Command)
        {
            case TrayCommand.Settings:
                SettingsRequested?.Invoke(this, EventArgs.Empty);
                break;
            case TrayCommand.CopyLastTranscription:
                CopyLastTranscriptionRequested?.Invoke(this, EventArgs.Empty);
                break;
            case TrayCommand.AddReplacement:
                AddReplacementRequested?.Invoke(this, EventArgs.Empty);
                break;
            case TrayCommand.DiscordMode:
                DiscordModeToggled?.Invoke(this, command.IsChecked);
                break;
            case TrayCommand.Glossary:
                GlossaryToggled?.Invoke(this, command.IsChecked);
                break;
            case TrayCommand.Replacements:
                ReplacementsToggled?.Invoke(this, command.IsChecked);
                break;
            case TrayCommand.VerboseLogging:
                VerboseLoggingToggled?.Invoke(this, command.IsChecked);
                break;
            case TrayCommand.OpenLogsFolder:
                OpenLogsFolderRequested?.Invoke(this, EventArgs.Empty);
                break;
            case TrayCommand.Updates:
                UpdatesRequested?.Invoke(this, EventArgs.Empty);
                break;
            case TrayCommand.Quit:
                QuitRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private void OnStateChanged(object? sender, TrayIconState state)
    {
        // Capture (the PTT worker) and transcription drive transitions off the UI thread; the glyph
        // and the animation clock can only be touched on the thread that owns the surface, so marshal.
        _surface.Post(() => ApplyState(state));
    }

    /// <summary>
    /// Loads the frames for <paramref name="state"/>, shows the first one, and starts or stops the
    /// animation depending on whether the state is animated. Must run on the UI thread.
    /// </summary>
    private void ApplyState(TrayIconState state)
    {
        _frames = TrayIconImageFactory.CreateFrames(state, _surface.IsTaskbarLight);
        _frameIndex = 0;
        _surface.Icon = _frames[0];

        if (_frames.Count > 1)
        {
            _surface.StartAnimation();
        }
        else
        {
            _surface.StopAnimation();
        }
    }

    // The idle glyph is drawn dark on a light taskbar and light on a dark one, so redraw on a switch.
    private void OnTaskbarThemeChanged(object? sender, EventArgs e) =>
        _surface.Post(() => ApplyState(_stateMachine.Current));

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        // Guard against a stale tick that slips in after the state went static.
        if (_frames.Count <= 1)
        {
            _surface.StopAnimation();
            // Stryker disable once all : ApplyState already reset _frameIndex/Icon to _frames[0] before any stale tick could land; fall-through recomputes identical values (equivalent mutant)
            return;
        }

        _frameIndex = (_frameIndex + 1) % _frames.Count;
        _surface.Icon = _frames[_frameIndex];
    }

    public void Dispose()
    {
        _stateMachine.StateChanged -= OnStateChanged;
        _surface.CommandInvoked -= OnCommandInvoked;
        _surface.AnimationTick -= OnAnimationTick;
        _surface.TaskbarThemeChanged -= OnTaskbarThemeChanged;
        _surface.StopAnimation();
        _surface.Dispose();
    }
}
