namespace Bishop.Flow.Overlay;

/// <summary>
/// Pure window-rect maths for the recording indicator. Turns a cursor position, monitor DPI, and
/// work area into the physical-pixel origin and size of the overlay window, keeping the core dot at
/// its established spot up-left of the cursor. The artwork is centred in a larger motion stage, so
/// the window origin is the dot placement backed off by the surrounding pad. Side-effect-free so the
/// high-DPI / screen-edge placement is testable without a live window, monitor, or DPI context.
/// </summary>
internal static class OverlayMetrics
{
    public readonly record struct WindowRect(int X, int Y, int Size);

    /// <summary>
    /// Computes the overlay window's physical-pixel origin and size. <paramref name="dpiScale"/> is
    /// the target monitor's DPI ratio (1.0 at 96 DPI); the logical dot/window/gap sizes are scaled by
    /// it, the dot is placed up-left of the cursor and clamped to the work area, then the window is
    /// backed off by the pad that centres the dot within the motion stage.
    /// </summary>
    public static WindowRect Compute(
        int cursorX, int cursorY, double dpiScale,
        int dotDiameter, int windowDiameter, int cursorGap,
        int workLeft, int workTop, int workRight, int workBottom)
    {
        int dot = (int)Math.Round(dotDiameter * dpiScale);
        int win = (int)Math.Round(windowDiameter * dpiScale);
        int gap = (int)Math.Round(cursorGap * dpiScale);
        int pad = (win - dot) / 2;

        (int x, int y) = IndicatorPlacement.Compute(
            cursorX, cursorY, gap, dot,
            workLeft, workTop, workRight, workBottom);

        return new WindowRect(x - pad, y - pad, win);
    }

    /// <summary>
    /// Resolves a monitor DPI scale from a raw <c>GetDpiForMonitor</c> result: the ratio
    /// <paramref name="dpiX"/> / 96 when the call succeeded (<paramref name="hresult"/> == 0) and
    /// reported a non-zero DPI, otherwise 1.0. Keeping this pure makes the success/failure decision
    /// testable without a real monitor handle.
    /// </summary>
    public static double DpiScaleFromRaw(int hresult, uint dpiX) =>
        hresult == 0 && dpiX != 0 ? dpiX / 96.0 : 1.0;
}
