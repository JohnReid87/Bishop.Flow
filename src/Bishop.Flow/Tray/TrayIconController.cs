using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
    private readonly TaskbarIcon _icon;
    private readonly TrayIconStateMachine _stateMachine;

    /// <summary>Raised when the user clicks the <c>Settings…</c> menu item.</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>Raised when the user clicks the <c>Quit</c> menu item.</summary>
    public event EventHandler? QuitRequested;

    /// <summary>Raised when the user clicks the <c>Release stuck keys</c> menu item — a manual escape
    /// hatch to clear a modifier left logically held, without a reboot.</summary>
    public event EventHandler? ReleaseStuckKeysRequested;

    public TrayIconController(TrayIconStateMachine stateMachine)
    {
        _stateMachine = stateMachine;

        _icon = new TaskbarIcon
        {
            // A string ToolTipText renders as a library-built light tooltip that ignores the app
            // theme; a custom dark element keeps it in step with the rest of the UI.
            TrayToolTip = BuildToolTip(),
            IconSource = TrayIconImageFactory.Create(stateMachine.Current),
            ContextMenu = BuildContextMenu(),
        };

        _stateMachine.StateChanged += OnStateChanged;
    }

    /// <summary>Builds the dark tray tooltip from the shared theme palette.</summary>
    private static UIElement BuildToolTip() =>
        new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            BorderBrush = (Brush)Application.Current.Resources["BorderBrush"],
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = "Bishop Flow",
                Foreground = (Brush)Application.Current.Resources["TextBrush"],
                Margin = new Thickness(8, 4, 8, 4),
            },
        };

    /// <summary>Shows an informational tray balloon.</summary>
    public void ShowBalloon(string title, string message) =>
        _icon.ShowBalloonTip(title, message, BalloonIcon.Info);

    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();

        var settings = new MenuItem { Header = "Settings…" };
        settings.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);

        var releaseStuckKeys = new MenuItem { Header = "Release stuck keys" };
        releaseStuckKeys.Click += (_, _) => ReleaseStuckKeysRequested?.Invoke(this, EventArgs.Empty);

        var quit = new MenuItem { Header = "Quit" };
        quit.Click += (_, _) => QuitRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(settings);
        menu.Items.Add(releaseStuckKeys);
        menu.Items.Add(new Separator());
        menu.Items.Add(quit);
        return menu;
    }

    private void OnStateChanged(object? sender, TrayIconState state)
    {
        // Capture (the PTT worker) and transcription drive transitions off the UI thread; the
        // WPF-bound IconSource can only be set on the thread that owns the icon, so marshal first.
        if (_icon.Dispatcher.CheckAccess())
        {
            _icon.IconSource = TrayIconImageFactory.Create(state);
            return;
        }

        _icon.Dispatcher.BeginInvoke(() => _icon.IconSource = TrayIconImageFactory.Create(state));
    }

    public void Dispose()
    {
        _stateMachine.StateChanged -= OnStateChanged;
        _icon.Dispose();
    }
}
