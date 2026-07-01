using Bishop.Flow.Tray;

namespace Bishop.Flow.Overlay;

/// <summary>
/// Pure mapping from a <see cref="TrayIconState"/> to which recording-indicator motions should be
/// active. <see cref="TrayIconState.Recording"/> shows the core dot inside a breathing ring;
/// <see cref="TrayIconState.Processing"/> shows the same dot with a sweeping arc; every other state
/// hides the dot. Side-effect-free so the state-to-visual decision is testable without driving the
/// live overlay window.
/// </summary>
/// <param name="ShowDot">The core dot is visible and follows the cursor.</param>
/// <param name="BreatheRing">The Recording breathing ring is animated.</param>
/// <param name="SpinArc">The Processing orbit arc is animated.</param>
internal readonly record struct OverlayMotion(bool ShowDot, bool BreatheRing, bool SpinArc)
{
    public static OverlayMotion For(TrayIconState state) => state switch
    {
        TrayIconState.Recording => new OverlayMotion(ShowDot: true, BreatheRing: true, SpinArc: false),
        TrayIconState.Processing => new OverlayMotion(ShowDot: true, BreatheRing: false, SpinArc: true),
        _ => new OverlayMotion(ShowDot: false, BreatheRing: false, SpinArc: false),
    };
}
