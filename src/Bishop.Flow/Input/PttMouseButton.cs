namespace Bishop.Flow.Input;

/// <summary>
/// One selectable mouse button that can serve as the push-to-talk trigger: its persisted id, a
/// human-readable name for the settings dropdown, and the Win32 details the mouse gate/hook need — the
/// button-down and button-up window messages, and (for the two thumb buttons, which share one message
/// pair) the <c>XBUTTON</c> discriminator carried in the high word of the hook's <c>mouseData</c>.
/// </summary>
/// <param name="XButton">
/// The <c>XBUTTON1</c>/<c>XBUTTON2</c> discriminator this button matches in the high word of
/// <c>MSLLHOOKSTRUCT.mouseData</c>, or <c>0</c> for the middle button, whose own messages are already
/// unambiguous so no discriminator check applies.
/// </param>
internal sealed record PttMouseButton(string Id, string DisplayName, int DownMessage, int UpMessage, int XButton)
{
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;

    // The XBUTTON discriminator lives in the high word of mouseData: XBUTTON1 is the primary thumb
    // button (MB4, Windows' default Back), XBUTTON2 the secondary (MB5, default Forward).
    private const int XBUTTON1 = 0x0001;
    private const int XBUTTON2 = 0x0002;

    /// <summary>The primary thumb button (MB4) — Windows' default Back, and this card's target button.</summary>
    public static readonly PttMouseButton XButton1 =
        new("x1", "Mouse Button 4", WM_XBUTTONDOWN, WM_XBUTTONUP, XBUTTON1);

    /// <summary>The secondary thumb button (MB5) — Windows' default Forward.</summary>
    public static readonly PttMouseButton XButton2 =
        new("x2", "Mouse Button 5", WM_XBUTTONDOWN, WM_XBUTTONUP, XBUTTON2);

    /// <summary>The middle (wheel) button.</summary>
    public static readonly PttMouseButton Middle =
        new("middle", "Middle mouse button", WM_MBUTTONDOWN, WM_MBUTTONUP, 0);

    /// <summary>All offered mouse buttons, for the settings dropdown.</summary>
    public static IReadOnlyList<PttMouseButton> All { get; } = [XButton1, XButton2, Middle];

    /// <summary>
    /// Resolves a persisted id to a mouse button, case-insensitively, or <c>null</c> when the id is
    /// unset or unknown — which the trigger model reads as "the trigger is a keyboard key, not a mouse
    /// button", so a hand-edited <c>settings.json</c> can never wedge push-to-talk.
    /// </summary>
    public static PttMouseButton? FromId(string? id) =>
        All.FirstOrDefault(button => string.Equals(button.Id, id, StringComparison.OrdinalIgnoreCase));
}
