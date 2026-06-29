using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;

namespace Bishop.Flow.Tray;

/// <summary>
/// Owns the Hardcodet <see cref="TaskbarIcon"/> and its context menu, and keeps the
/// shown icon in sync with a <see cref="TrayIconStateMachine"/>. All UI-thread bound.
/// </summary>
public sealed class TrayIconController : IDisposable
{
    private readonly TaskbarIcon _icon;
    private readonly TrayIconStateMachine _stateMachine;

    /// <summary>Raised when the user clicks the <c>Settings…</c> menu item.</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>Raised when the user clicks the <c>Quit</c> menu item.</summary>
    public event EventHandler? QuitRequested;

    public TrayIconController(TrayIconStateMachine stateMachine)
    {
        _stateMachine = stateMachine;

        _icon = new TaskbarIcon
        {
            ToolTipText = "Bishop Flow",
            IconSource = TrayIconImageFactory.Create(stateMachine.Current),
            ContextMenu = BuildContextMenu(),
        };

        _stateMachine.StateChanged += OnStateChanged;
    }

    /// <summary>Shows an informational tray balloon.</summary>
    public void ShowBalloon(string title, string message) =>
        _icon.ShowBalloonTip(title, message, BalloonIcon.Info);

    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();

        var settings = new MenuItem { Header = "Settings…" };
        settings.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);

        var quit = new MenuItem { Header = "Quit" };
        quit.Click += (_, _) => QuitRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(settings);
        menu.Items.Add(new Separator());
        menu.Items.Add(quit);
        return menu;
    }

    private void OnStateChanged(object? sender, TrayIconState state) =>
        _icon.IconSource = TrayIconImageFactory.Create(state);

    public void Dispose()
    {
        _stateMachine.StateChanged -= OnStateChanged;
        _icon.Dispose();
    }
}
