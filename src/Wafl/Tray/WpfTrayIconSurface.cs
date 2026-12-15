using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Hardcodet.Wpf.TaskbarNotification;
using Microsoft.Win32;
using Wafl.Infrastructure;

namespace Wafl.Tray;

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

    // The status line's text, under the app name in the menu's first item.
    private TextBlock? _statusText;

    private bool _isTaskbarLight = ReadIsTaskbarLight();

    public event EventHandler<TrayMenuCommand>? CommandInvoked;
    public event EventHandler? AnimationTick;
    public event EventHandler? TaskbarThemeChanged;

    public WpfTrayIconSurface()
    {
        _icon = new TaskbarIcon();
        _animationTimer = new DispatcherTimer { Interval = TrayIconImageFactory.FrameInterval };
        _animationTimer.Tick += (_, _) => AnimationTick?.Invoke(this, EventArgs.Empty);
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public bool IsTaskbarLight => _isTaskbarLight;

    public string StatusText
    {
        set
        {
            if (_statusText is not null)
            {
                _statusText.Text = value;
            }
        }
    }

    // The taskbar follows "Choose your default Windows mode" (SystemUsesLightTheme), not the app mode.
    private static bool ReadIsTaskbarLight() =>
        Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "SystemUsesLightTheme",
            0) is int light && light != 0;

    // A theme switch raises General; raised on a system thread, so marshal before notifying.
    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General)
        {
            return;
        }

        Post(() =>
        {
            bool light = ReadIsTaskbarLight();
            if (light != _isTaskbarLight)
            {
                _isTaskbarLight = light;
                TaskbarThemeChanged?.Invoke(this, EventArgs.Empty);
            }
        });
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
            menu.Items.Add(Realize(item));
        }

        _icon.ContextMenu = menu;
    }

    private Control Realize(TrayMenuItem item) => item.Kind switch
    {
        TrayMenuItemKind.Separator => new Separator(),
        TrayMenuItemKind.Status => BuildStatusItem(item.Header ?? string.Empty),
        TrayMenuItemKind.Submenu => BuildSubmenu(item),
        _ => BuildMenuItem(item),
    };

    // The app name and version over a muted status line. Not focusable or clickable: it's a label.
    private MenuItem BuildStatusItem(string status)
    {
        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        _statusText = new TextBlock { Text = status, Foreground = muted };
        var name = new TextBlock();
        name.Inlines.Add(new Run("Wafl") { FontWeight = FontWeights.SemiBold });
        name.Inlines.Add(new Run($" {AppVersion.Current}") { Foreground = muted });
        var header = new StackPanel();
        header.Children.Add(name);
        header.Children.Add(_statusText);
        return new MenuItem
        {
            Header = header,
            Focusable = false,
            IsHitTestVisible = false,
            Style = (Style)Application.Current.FindResource("TrayStatusItem"),
        };
    }

    private MenuItem BuildSubmenu(TrayMenuItem item)
    {
        var submenu = new MenuItem { Header = item.Header };
        foreach (TrayMenuItem child in item.Children ?? [])
        {
            submenu.Items.Add(Realize(child));
        }

        return submenu;
    }

    public void SetItemEnabled(TrayCommand command, bool enabled)
    {
        if (_commandItems.TryGetValue(command, out MenuItem? item))
        {
            item.IsEnabled = enabled;
        }
    }

    public void SetItemChecked(TrayCommand command, bool isChecked)
    {
        if (_commandItems.TryGetValue(command, out MenuItem? item))
        {
            item.IsChecked = isChecked;
        }
    }

    public void SetItemHeader(TrayCommand command, string header)
    {
        if (_commandItems.TryGetValue(command, out MenuItem? item))
        {
            item.Header = header;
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
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _animationTimer.Stop();
        _icon.Dispose();
    }
}
