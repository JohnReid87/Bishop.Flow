using Wafl.Tray;

namespace Wafl.Overlay;

/// <summary>
/// Pure mapping from a <see cref="TrayIconState"/> to which recording-indicator motions should be
/// active. <see cref="TrayIconState.Recording"/> shows the core dot inside a breathing ring;
/// <see cref="TrayIconState.Processing"/> shows the same dot with a sweeping arc; every other state
/// hides the dot. While recording with the can't-hear-you warning up, the ring stops breathing and the
/// warning label shows instead. Side-effect-free so the state-to-visual decision is testable without driving the
/// live overlay window.
/// </summary>
/// <param name="ShowDot">The core dot is visible and follows the cursor.</param>
/// <param name="BreatheRing">The Recording breathing ring is animated.</param>
/// <param name="SpinArc">The Processing orbit arc is animated.</param>
/// <param name="NotHearing">The dot and a still ring turn grey beside a "can't hear you" label.</param>
internal readonly record struct OverlayMotion(bool ShowDot, bool BreatheRing, bool SpinArc, bool NotHearing = false)
{
    public static OverlayMotion For(TrayIconState state, bool notHearing = false) => state switch
    {
        TrayIconState.Recording when notHearing =>
            new OverlayMotion(ShowDot: true, BreatheRing: false, SpinArc: false, NotHearing: true),
        TrayIconState.Recording => new OverlayMotion(ShowDot: true, BreatheRing: true, SpinArc: false),
        TrayIconState.Processing => new OverlayMotion(ShowDot: true, BreatheRing: false, SpinArc: true),
        _ => new OverlayMotion(ShowDot: false, BreatheRing: false, SpinArc: false),
    };
}
