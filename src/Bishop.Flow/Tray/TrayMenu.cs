namespace Bishop.Flow.Tray;

/// <summary>The action a tray context-menu item triggers when clicked.</summary>
internal enum TrayCommand
{
    Settings,
    CopyLastTranscription,
    DiscordMode,
    Glossary,
    VerboseLogging,
    OpenLogsFolder,
    Quit,
}

/// <summary>
/// A single entry in the tray context menu, described as data so the menu structure can be built
/// and asserted without a live WPF <c>ContextMenu</c>. The <see cref="ITrayIconSurface"/> realizes
/// the model into real menu items; <see cref="TrayMenuItemKind.Separator"/> entries carry no command.
/// </summary>
internal sealed record TrayMenuItem(
    TrayMenuItemKind Kind,
    string? Header = null,
    TrayCommand Command = default,
    bool IsCheckable = false,
    bool IsChecked = false,
    bool IsEnabled = true)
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
}

/// <summary>Whether a <see cref="TrayMenuItem"/> is a clickable command or a visual separator.</summary>
internal enum TrayMenuItemKind
{
    Command,
    Separator,
}

/// <summary>
/// A menu click reported from the surface: the <see cref="Command"/> that fired and, for a checkable
/// item, the <see cref="IsChecked"/> state after the click (the menu item is the source of truth for
/// the new state, mirroring WPF's auto-toggle).
/// </summary>
internal readonly record struct TrayMenuCommand(TrayCommand Command, bool IsChecked);
