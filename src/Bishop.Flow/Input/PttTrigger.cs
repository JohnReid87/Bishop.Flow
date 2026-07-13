namespace Bishop.Flow.Input;

/// <summary>Which kind of input a <see cref="PttTrigger"/> binds — a keyboard key or a mouse button.</summary>
internal enum PttTriggerKind
{
    /// <summary>A keyboard virtual-key (the default: Right Windows).</summary>
    Keyboard,

    /// <summary>A mouse button (e.g. MB4), bound directly via a low-level mouse hook.</summary>
    Mouse,
}

/// <summary>
/// The configured push-to-talk trigger, modelled as a small discriminated type — either a keyboard
/// virtual-key or a mouse button — rather than a bare VK, so the two trigger kinds can't be confused
/// and <see cref="App"/> can pick the matching hook. Keyboard PTT stays the default and a first-class
/// trigger; the mouse button is an added alternative.
/// </summary>
internal sealed record PttTrigger
{
    private PttTrigger(PttTriggerKind kind, int keyboardKey, PttMouseButton? mouseButton)
    {
        Kind = kind;
        KeyboardKey = keyboardKey;
        MouseButton = mouseButton;
    }

    /// <summary>Whether this trigger is a keyboard key or a mouse button.</summary>
    public PttTriggerKind Kind { get; }

    /// <summary>The bound keyboard virtual-key code. Meaningful only when <see cref="Kind"/> is
    /// <see cref="PttTriggerKind.Keyboard"/>.</summary>
    public int KeyboardKey { get; }

    /// <summary>The bound mouse button, or <c>null</c> when the trigger is a keyboard key.</summary>
    public PttMouseButton? MouseButton { get; }

    /// <summary>A keyboard-key trigger bound to <paramref name="virtualKey"/>.</summary>
    public static PttTrigger Keyboard(int virtualKey) => new(PttTriggerKind.Keyboard, virtualKey, null);

    /// <summary>A mouse-button trigger bound to <paramref name="button"/>.</summary>
    public static PttTrigger Mouse(PttMouseButton button) => new(PttTriggerKind.Mouse, 0, button);
}
