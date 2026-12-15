using System.Windows.Media;

namespace Wafl.Tray;

/// <summary>
/// The WPF tray surface the <see cref="TrayIconController"/> drives: the live tray icon, its context
/// menu, the glyph-animation clock, and the UI-thread marshaling. Seaming these behind an interface
/// lets the controller's menu wiring and state→glyph logic be exercised with a fake instead of a real
/// <c>TaskbarIcon</c> and <c>DispatcherTimer</c>. The production implementation is
/// <see cref="WpfTrayIconSurface"/>.
/// </summary>
internal interface ITrayIconSurface : IDisposable
{
    /// <summary>Runs <paramref name="action"/> on the UI thread — inline if already there, otherwise
    /// marshaled — so callers on the capture/transcription threads can touch the icon safely.</summary>
    void Post(Action action);

    /// <summary>The tray tooltip text. Set only from the UI thread (callers marshal via <see cref="Post"/>).</summary>
    string ToolTipText { set; }

    /// <summary>The shown glyph. Set only from the UI thread.</summary>
    ImageSource Icon { set; }

    /// <summary>The menu's status line, under the app name. Set only from the UI thread.</summary>
    string StatusText { set; }

    /// <summary>Whether the taskbar uses the light theme, so glyphs can be drawn to contrast with it.</summary>
    bool IsTaskbarLight { get; }

    /// <summary>Raised when the taskbar switches between light and dark.</summary>
    event EventHandler? TaskbarThemeChanged;

    /// <summary>Shows an informational tray balloon.</summary>
    void ShowBalloon(string title, string message);

    /// <summary>Realizes the context menu from <paramref name="items"/>, routing every click to
    /// <see cref="CommandInvoked"/>.</summary>
    void BuildMenu(IReadOnlyList<TrayMenuItem> items);

    /// <summary>Enables or greys out the built menu item for <paramref name="command"/>. A no-op when
    /// no such item exists. Set only from the UI thread (callers marshal via <see cref="Post"/>).</summary>
    void SetItemEnabled(TrayCommand command, bool enabled);

    /// <summary>Changes the built menu item's text for <paramref name="command"/>. A no-op when no such
    /// item exists. Set only from the UI thread (callers marshal via <see cref="Post"/>).</summary>
    void SetItemHeader(TrayCommand command, string header);

    /// <summary>Ticks or unticks the built checkable item for <paramref name="command"/>. A no-op when
    /// no such item exists. Set only from the UI thread (callers marshal via <see cref="Post"/>).</summary>
    void SetItemChecked(TrayCommand command, bool isChecked);

    /// <summary>Raised when the user clicks a menu item, carrying its command and (for a checkable item)
    /// the new checked state.</summary>
    event EventHandler<TrayMenuCommand>? CommandInvoked;

    /// <summary>Starts the glyph-animation clock; <see cref="AnimationTick"/> then fires on each frame.</summary>
    void StartAnimation();

    /// <summary>Stops the glyph-animation clock.</summary>
    void StopAnimation();

    /// <summary>Raised on the UI thread once per animation frame while the clock runs.</summary>
    event EventHandler? AnimationTick;
}
