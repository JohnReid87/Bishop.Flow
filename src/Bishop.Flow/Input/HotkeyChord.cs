using System.Windows.Input;

namespace Bishop.Flow.Input;

/// <summary>Modifier keys of a <see cref="HotkeyChord"/>. Values match Win32's <c>MOD_*</c> flags.</summary>
[Flags]
internal enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Ctrl = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>
/// A global key combination such as <c>Win+Alt+V</c>: one or more modifiers plus a non-modifier key,
/// persisted in settings as its display text. At least one modifier is required, so a chord can never
/// swallow a plain key the user types.
/// </summary>
internal sealed record HotkeyChord(HotkeyModifiers Modifiers, int VirtualKey)
{
    /// <summary>The default "paste last transcript" chord: Win+Alt+V (alongside Windows' Win+V).</summary>
    public static HotkeyChord DefaultPasteLastTranscript { get; } = new(HotkeyModifiers.Win | HotkeyModifiers.Alt, 0x56);

    // Display order, and the names Parse accepts for each modifier.
    private static readonly (HotkeyModifiers Flag, string Name)[] ModifierNames =
    [
        (HotkeyModifiers.Win, "Win"),
        (HotkeyModifiers.Ctrl, "Ctrl"),
        (HotkeyModifiers.Alt, "Alt"),
        (HotkeyModifiers.Shift, "Shift"),
    ];

    /// <summary>
    /// Parses chord text like <c>"Ctrl+Shift+F9"</c> (case-insensitive). Returns <c>null</c> for blank
    /// text (no chord bound), or for text without a modifier or a recognisable final key.
    /// </summary>
    public static HotkeyChord? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string[] parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = HotkeyModifiers.None;
        foreach (string part in parts[..^1])
        {
            (HotkeyModifiers flag, string _) = ModifierNames.FirstOrDefault(
                m => string.Equals(m.Name, part, StringComparison.OrdinalIgnoreCase));
            if (flag == HotkeyModifiers.None)
            {
                return null;
            }

            modifiers |= flag;
        }

        int vk = ParseKey(parts[^1]);
        return modifiers == HotkeyModifiers.None || vk == 0 ? null : new HotkeyChord(modifiers, vk);
    }

    /// <summary>
    /// Builds a chord from a key press in the settings window's capture box. Returns <c>null</c> while
    /// the press is only a modifier, or has no modifier held, so capture keeps waiting for a full chord.
    /// </summary>
    public static HotkeyChord? FromKeyPress(Key key, ModifierKeys held)
    {
        if (IsModifierKey(key))
        {
            return null;
        }

        var modifiers = HotkeyModifiers.None;
        if (held.HasFlag(ModifierKeys.Windows)) modifiers |= HotkeyModifiers.Win;
        if (held.HasFlag(ModifierKeys.Control)) modifiers |= HotkeyModifiers.Ctrl;
        if (held.HasFlag(ModifierKeys.Alt)) modifiers |= HotkeyModifiers.Alt;
        if (held.HasFlag(ModifierKeys.Shift)) modifiers |= HotkeyModifiers.Shift;

        int vk = KeyInterop.VirtualKeyFromKey(key);
        return modifiers == HotkeyModifiers.None || vk == 0 ? null : new HotkeyChord(modifiers, vk);
    }

    /// <summary>The chord as display (and persisted) text, e.g. <c>Win+Alt+V</c>.</summary>
    public override string ToString() =>
        string.Join('+', ModifierNames.Where(m => Modifiers.HasFlag(m.Flag)).Select(m => m.Name).Append(KeyName(VirtualKey)));

    private static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System;

    // Digits read as "5" rather than WPF's "D5"; everything else uses the WPF Key name ("V", "F9").
    private static string KeyName(int vk) =>
        KeyInterop.KeyFromVirtualKey(vk) is var key && key is >= Key.D0 and <= Key.D9
            ? ((char)('0' + (key - Key.D0))).ToString()
            : KeyInterop.KeyFromVirtualKey(vk).ToString();

    private static int ParseKey(string name)
    {
        if (name.Length == 1 && char.IsAsciiDigit(name[0]))
        {
            return KeyInterop.VirtualKeyFromKey(Key.D0 + (name[0] - '0'));
        }

        return Enum.TryParse(name, ignoreCase: true, out Key key) && !IsModifierKey(key) && !int.TryParse(name, out _)
            ? KeyInterop.VirtualKeyFromKey(key)
            : 0;
    }
}
