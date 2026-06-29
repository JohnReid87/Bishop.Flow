namespace Bishop.Flow.Overlay;

/// <summary>
/// Pure placement maths for the recording-indicator dot. Works entirely in physical pixels so it
/// can be exercised without a window, monitor, or DPI context: callers scale the logical
/// offset/size by the target monitor's DPI before calling, then clamp against that monitor's work
/// area. Keeping this side-effect-free is what makes the high-DPI / secondary-monitor / screen-edge
/// behaviour testable.
/// </summary>
public static class IndicatorPlacement
{
    /// <summary>
    /// Positions a <paramref name="size"/>×<paramref name="size"/> dot down-right of the cursor by
    /// <paramref name="offset"/>, clamped so it stays fully inside the work area. All values are
    /// physical pixels; <paramref name="workRight"/> / <paramref name="workBottom"/> are the
    /// exclusive right/bottom edges (left + width, top + height).
    /// </summary>
    public static (int X, int Y) Compute(
        int cursorX, int cursorY, int offset, int size,
        int workLeft, int workTop, int workRight, int workBottom)
    {
        int x = Clamp(cursorX + offset, workLeft, workRight - size);
        int y = Clamp(cursorY + offset, workTop, workBottom - size);
        return (x, y);
    }

    // Math.Clamp throws when max < min (a dot larger than the work area); pin to the low edge instead.
    private static int Clamp(int value, int min, int max) =>
        max < min ? min : Math.Clamp(value, min, max);
}
