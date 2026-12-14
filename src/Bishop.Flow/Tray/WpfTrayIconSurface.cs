using System.Diagnostics.CodeAnalysis;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Hardcodet.Wpf.TaskbarNotification;

namespace Bishop.Flow.Tray;

/// <summary>
/// The production <see cref="ITrayIconSurface"/>: a thin adapter over the Hardcodet
/// <see cref="TaskbarIcon"/>, a <see cref="DispatcherTimer"/> animation clock, and the WPF
/// dispatcher. It holds no decision logic — only the live WPF objects and the UI-thread marshaling —
/// so it is excluded from coverage as pure WPF shell, mirroring <c>RecordingIndicatorWindow</c>'s
/// code-behind.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class WpfTrayIconSurface : ITrayIconSurface
{
    private readonly TaskbarIcon _icon;
    private readonly DispatcherTimer _animationTimer;

    // The realized command items, keyed by command, so SetItemEnabled can grey one out after the menu
    // is built (the tray's "Copy last transcription" starts disabled and flips on once a transcript exists).
    private readonly Dictionary<TrayCommand, MenuItem> _commandItems = [];

    public event EventHandler<TrayMenuCommand>? CommandInvoked;
    public event EventHandler? AnimationTick;

    public WpfTrayIconSurface()
    {
        _icon = new TaskbarIcon();
        _animationTimer = new DispatcherTimer { Interval = TrayIconImageFactory.FrameInterval };
        _animationTimer.Tick += (_, _) => AnimationTick?.Invoke(this, EventArgs.Empty);
    }

    public void Post(Action action)
    {
        if (_icon.Dispatcher.CheckAccess())
        {
            action();
            return;
        }

        _icon.Dispatcher.BeginInvoke(action);
    }

    // ToolTipText renders the native OS notification-area tooltip, so it matches the position and
    // look of every other tray icon (an earlier custom dark tooltip spawned below the icon and looked
    // out of place).
    public string ToolTipText { set => _icon.ToolTipText = value; }

    public ImageSource Icon { set => _icon.IconSource = value; }

    public void ShowBalloon(string title, string message) =>
        _icon.ShowBalloonTip(title, message, BalloonIcon.Info);

    public void BuildMenu(IReadOnlyList<TrayMenuItem> items)
    {
        _commandItems.Clear();
        var menu = new ContextMenu();
        foreach (TrayMenuItem item in items)
        {
            menu.Items.Add(item.Kind == TrayMenuItemKind.Separator ? new Separator() : BuildMenuItem(item));
        }

        _icon.ContextMenu = menu;
    }

    public void SetItemEnabled(TrayCommand command, bool enabled)
    {
        if (_commandItems.TryGetValue(command, out MenuItem? item))
        {
            item.IsEnabled = enabled;
        }
    }

    private MenuItem BuildMenuItem(TrayMenuItem item)
    {
        // IsCheckable flips the tick itself on click, so the menu item is the source of truth for the
        // new state — read it back to the controller rather than tracking a parallel bool here.
        var menuItem = new MenuItem
        {
            Header = item.Header,
            IsCheckable = item.IsCheckable,
            IsChecked = item.IsChecked,
            IsEnabled = item.IsEnabled,
        };
        menuItem.Click += (_, _) => CommandInvoked?.Invoke(this, new TrayMenuCommand(item.Command, menuItem.IsChecked));
        _commandItems[item.Command] = menuItem;
        return menuItem;
    }

    public void StartAnimation() => _animationTimer.Start();

    public void StopAnimation() => _animationTimer.Stop();

    public void Dispose()
    {
        _animationTimer.Stop();
        _icon.Dispose();
    }
}
