namespace Wafl.Tray;

/// <summary>The action a tray context-menu item triggers when clicked.</summary>
internal enum TrayCommand
{
    /// <summary>No command: separators, the status line and submenu headers.</summary>
    None,
    Settings,
    CopyLastTranscription,
    AddReplacement,
    DiscordMode,
    Glossary,
    Replacements,
    VerboseLogging,
    OpenLogsFolder,
    Updates,
    Quit,
}

/// <summary>
/// A single entry in the tray context menu, described as data so the menu structure can be built
/// and asserted without a live WPF <c>ContextMenu</c>. The <see cref="ITrayIconSurface"/> realizes
/// the model into real menu items. Separators, the status line and submenu headers carry no command.
/// </summary>
internal sealed record TrayMenuItem(
    TrayMenuItemKind Kind,
    string? Header = null,
    TrayCommand Command = TrayCommand.None,
    bool IsCheckable = false,
    bool IsChecked = false,
    bool IsEnabled = true,
    IReadOnlyList<TrayMenuItem>? Children = null)
{
    /// <summary>A plain clickable item that fires <paramref name="command"/>. Pass
    /// <paramref name="isEnabled"/> as <c>false</c> to start it greyed out until the host enables it.</summary>
    public static TrayMenuItem Action(string header, TrayCommand command, bool isEnabled = true) =>
        new(TrayMenuItemKind.Command, header, command, IsEnabled: isEnabled);

    /// <summary>A tickable item whose new checked state is reported back on click.</summary>
    public static TrayMenuItem Checkable(string header, TrayCommand command, bool isChecked) =>
        new(TrayMenuItemKind.Command, header, command, IsCheckable: true, IsChecked: isChecked);

    /// <summary>A non-interactive divider.</summary>
    public static TrayMenuItem Separator { get; } = new(TrayMenuItemKind.Separator);

    /// <summary>The non-interactive status line at the top of the menu, under the app name.</summary>
    public static TrayMenuItem Status(string text) => new(TrayMenuItemKind.Status, text);

    /// <summary>An item that opens <paramref name="children"/> as a submenu.</summary>
    public static TrayMenuItem Submenu(string header, params TrayMenuItem[] children) =>
        new(TrayMenuItemKind.Submenu, header, Children: children);
}

/// <summary>What kind of entry a <see cref="TrayMenuItem"/> is.</summary>
internal enum TrayMenuItemKind
{
    /// <summary>A clickable item that fires its command.</summary>
    Command,

    /// <summary>A visual divider between groups.</summary>
    Separator,

    /// <summary>The app name and its current status; not clickable.</summary>
    Status,

    /// <summary>An item that opens its children as a submenu.</summary>
    Submenu,
}

/// <summary>
/// A menu click reported from the surface: the <see cref="Command"/> that fired and, for a checkable
/// item, the <see cref="IsChecked"/> state after the click (the menu item is the source of truth for
/// the new state, mirroring WPF's auto-toggle).
/// </summary>
internal readonly record struct TrayMenuCommand(TrayCommand Command, bool IsChecked);
