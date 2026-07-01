namespace Bishop.Flow.Overlay;

/// <summary>
/// Pure placement maths for the recording-indicator dot. Works entirely in physical pixels so it
/// can be exercised without a window, monitor, or DPI context: callers scale the logical
/// offset/size by the target monitor's DPI before calling, then clamp against that monitor's work
/// area. Keeping this side-effect-free is what makes the high-DPI / secondary-monitor / screen-edge
/// behaviour testable.
/// </summary>
internal static class IndicatorPlacement
{
    /// <summary>
    /// Positions a <paramref name="size"/>×<paramref name="size"/> dot up-left of the cursor, so the
    /// dot's bottom-right corner sits <paramref name="gap"/> pixels above and left of the cursor
    /// hotspot, clamped so it stays fully inside the work area. All values are physical pixels;
    /// <paramref name="workRight"/> / <paramref name="workBottom"/> are the exclusive right/bottom
    /// edges (left + width, top + height).
    /// </summary>
    public static (int X, int Y) Compute(
        int cursorX, int cursorY, int gap, int size,
        int workLeft, int workTop, int workRight, int workBottom)
    {
        int x = Clamp(cursorX - size - gap, workLeft, workRight - size);
        int y = Clamp(cursorY - size - gap, workTop, workBottom - size);
        return (x, y);
    }

    // Math.Clamp throws when max < min (a dot larger than the work area); pin to the low edge instead.
    private static int Clamp(int value, int min, int max) =>
        // Stryker disable once all : max<min vs max<=min collapse when max==min (equivalent mutant)
        max < min ? min : Math.Clamp(value, min, max);
}
