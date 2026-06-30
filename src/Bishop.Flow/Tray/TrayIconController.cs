using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Hardcodet.Wpf.TaskbarNotification;

namespace Bishop.Flow.Tray;

/// <summary>
/// Owns the Hardcodet <see cref="TaskbarIcon"/> and its context menu, and keeps the
/// shown icon in sync with a <see cref="TrayIconStateMachine"/>. The icon is UI-thread bound;
/// transitions can now be raised from background threads (the PTT capture worker and the Whisper
/// task), so <see cref="OnStateChanged"/> marshals back onto the UI thread before touching the icon.
/// </summary>
public sealed class TrayIconController : IDisposable
{
    /// <summary>The idle tooltip, restored whenever no model download is in flight.</summary>
    private const string DefaultToolTip = "Bishop Flow";

    private readonly TaskbarIcon _icon;
    private readonly TrayIconStateMachine _stateMachine;

    // Cycles the current state's pre-built frames to animate the glyph (breathing ring / orbiting
    // arc), mirroring the cursor overlay. Runs only while an animated state is shown; stopped at Idle.
    private readonly DispatcherTimer _animationTimer;
    private IReadOnlyList<ImageSource> _frames = Array.Empty<ImageSource>();
    private int _frameIndex;

    /// <summary>Raised when the user clicks the <c>Settings…</c> menu item.</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>Raised when the user clicks the <c>Quit</c> menu item.</summary>
    public event EventHandler? QuitRequested;

    /// <summary>Raised when the user clicks the <c>Release stuck keys</c> menu item — a manual escape
    /// hatch to clear a modifier left logically held, without a reboot.</summary>
    public event EventHandler? ReleaseStuckKeysRequested;

    /// <summary>Raised when the user toggles the checkable <c>Discord Mode</c> menu item, carrying the
    /// new checked state so the host can apply it live and persist it.</summary>
    public event EventHandler<bool>? DiscordModeToggled;

    public TrayIconController(TrayIconStateMachine stateMachine, bool discordModeEnabled)
    {
        _stateMachine = stateMachine;

        _icon = new TaskbarIcon
        {
            // ToolTipText renders the native OS notification-area tooltip, so it matches the
            // position and look of every other tray icon (card 25's dark element spawned below
            // the icon and looked out of place).
            ToolTipText = DefaultToolTip,
            ContextMenu = BuildContextMenu(discordModeEnabled),
        };

        _animationTimer = new DispatcherTimer { Interval = TrayIconImageFactory.FrameInterval };
        _animationTimer.Tick += OnAnimationTick;

        ApplyState(stateMachine.Current);

        _stateMachine.StateChanged += OnStateChanged;
    }

    /// <summary>Shows an informational tray balloon.</summary>
    public void ShowBalloon(string title, string message) =>
        _icon.ShowBalloonTip(title, message, BalloonIcon.Info);

    /// <summary>
    /// Sets the tray tooltip to live model-download progress, e.g.
    /// <c>Bishop Flow - downloading small.en 142/466 MB (30%)</c>. Marshals to the UI thread since
    /// download progress is reported off it.
    /// </summary>
    public void SetDownloadProgress(string modelId, long bytesReceived, long totalBytes) =>
        SetToolTip(FormatDownloadToolTip(modelId, bytesReceived, totalBytes));

    /// <summary>
    /// Sets the tray tooltip to <c>Bishop Flow - downloading small.en — connecting...</c> for the gap
    /// between a download starting and the first byte landing — the HTTP connection is opening and
    /// there are genuinely no bytes to count yet, so a static <c>0%</c> would read as "stuck". The
    /// first <see cref="SetDownloadProgress"/> tick replaces it.
    /// </summary>
    public void SetConnecting(string modelId) => SetToolTip(FormatConnectingToolTip(modelId));

    /// <summary>Reverts the tray tooltip to the idle <c>Bishop Flow</c> text once a download ends.</summary>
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
        int percent = totalBytes > 0 ? (int)Math.Clamp(bytesReceived * 100 / totalBytes, 0, 99) : 0;
        return $"{DefaultToolTip} - downloading {modelId} {receivedMb}/{totalMb} MB ({percent}%)";
    }

    private void SetToolTip(string text)
    {
        if (_icon.Dispatcher.CheckAccess())
        {
            _icon.ToolTipText = text;
            return;
        }

        _icon.Dispatcher.BeginInvoke(() => _icon.ToolTipText = text);
    }

    private ContextMenu BuildContextMenu(bool discordModeEnabled)
    {
        var menu = new ContextMenu();

        var settings = new MenuItem { Header = "Settings…" };
        settings.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);

        // IsCheckable flips the tick itself on click, so the menu item is the source of truth for the
        // new state — read it back to the host rather than tracking a parallel bool here.
        var discordMode = new MenuItem { Header = "Discord Mode", IsCheckable = true, IsChecked = discordModeEnabled };
        discordMode.Click += (_, _) => DiscordModeToggled?.Invoke(this, discordMode.IsChecked);

        var releaseStuckKeys = new MenuItem { Header = "Release stuck keys" };
        releaseStuckKeys.Click += (_, _) => ReleaseStuckKeysRequested?.Invoke(this, EventArgs.Empty);

        var quit = new MenuItem { Header = "Quit" };
        quit.Click += (_, _) => QuitRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(settings);
        menu.Items.Add(discordMode);
        menu.Items.Add(releaseStuckKeys);
        menu.Items.Add(new Separator());
        menu.Items.Add(quit);
        return menu;
    }

    private void OnStateChanged(object? sender, TrayIconState state)
    {
        // Capture (the PTT worker) and transcription drive transitions off the UI thread; the
        // WPF-bound IconSource and the DispatcherTimer can only be touched on the thread that owns
        // the icon, so marshal first.
        if (_icon.Dispatcher.CheckAccess())
        {
            ApplyState(state);
            return;
        }

        _icon.Dispatcher.BeginInvoke(() => ApplyState(state));
    }

    /// <summary>
    /// Loads the frames for <paramref name="state"/>, shows the first one, and starts or stops the
    /// animation timer depending on whether the state is animated. Must run on the UI thread.
    /// </summary>
    private void ApplyState(TrayIconState state)
    {
        _frames = TrayIconImageFactory.CreateFrames(state);
        _frameIndex = 0;
        _icon.IconSource = _frames[0];

        if (_frames.Count > 1)
        {
            _animationTimer.Start();
        }
        else
        {
            _animationTimer.Stop();
        }
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        // Guard against a stale tick that slips in after the state went static.
        if (_frames.Count <= 1)
        {
            _animationTimer.Stop();
            return;
        }

        _frameIndex = (_frameIndex + 1) % _frames.Count;
        _icon.IconSource = _frames[_frameIndex];
    }

    public void Dispose()
    {
        _stateMachine.StateChanged -= OnStateChanged;
        _animationTimer.Stop();
        _animationTimer.Tick -= OnAnimationTick;
        _icon.Dispose();
    }
}
