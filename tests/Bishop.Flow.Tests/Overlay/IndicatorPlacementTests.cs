using Bishop.Flow.Overlay;

namespace Bishop.Flow.Tests.Overlay;

public class IndicatorPlacementTests
{
    // A typical 1920×1080 primary monitor work area (no DPI scaling, no taskbar reservation here).
    private const int Left = 0;
    private const int Top = 0;
    private const int Right = 1920;
    private const int Bottom = 1080;

    [Fact]
    public void Compute_CursorWellInsideWorkArea_OffsetsUpAndLeft()
    {
        (int x, int y) = IndicatorPlacement.Compute(
            cursorX: 800, cursorY: 400, gap: 2, size: 14,
            Left, Top, Right, Bottom);

        // Dot's bottom-right corner sits `gap` up-and-left of the cursor: x = cursor - size - gap.
        Assert.Equal(784, x);
        Assert.Equal(384, y);
    }

    [Fact]
    public void Compute_CursorNearLeftEdge_ClampsDotFullyOnScreen()
    {
        (int x, int _) = IndicatorPlacement.Compute(
            cursorX: 5, cursorY: 400, gap: 2, size: 14,
            Left, Top, Right, Bottom);

        // The dot's left edge must not cross the work-area left edge.
        Assert.Equal(Left, x);
    }

    [Fact]
    public void Compute_CursorNearTopEdge_ClampsDotFullyOnScreen()
    {
        (int _, int y) = IndicatorPlacement.Compute(
            cursorX: 800, cursorY: 5, gap: 2, size: 14,
            Left, Top, Right, Bottom);

        Assert.Equal(Top, y);
    }

    [Fact]
    public void Compute_CursorNearRightEdge_ClampsDotRightEdgeToWorkArea()
    {
        // Cursor - size - gap = 1914 overshoots the upper bound (workRight - size = 1906),
        // so x pins to 1906 and the dot's right edge sits exactly on the work-area boundary.
        (int x, int _) = IndicatorPlacement.Compute(
            cursorX: 1930, cursorY: 400, gap: 2, size: 14,
            Left, Top, Right, Bottom);

        Assert.Equal(1906, x);
        Assert.Equal(Right, x + 14);
    }

    [Fact]
    public void Compute_CursorNearBottomEdge_ClampsDotBottomEdgeToWorkArea()
    {
        // Mirror of the right-edge case on the Y axis: cursor - size - gap = 1074 overshoots
        // workBottom - size = 1066, so y pins to 1066 and the dot's bottom edge sits on the boundary.
        (int _, int y) = IndicatorPlacement.Compute(
            cursorX: 800, cursorY: 1090, gap: 2, size: 14,
            Left, Top, Right, Bottom);

        Assert.Equal(1066, y);
        Assert.Equal(Bottom, y + 14);
    }

    [Fact]
    public void Compute_SecondaryMonitorWithNegativeOrigin_StaysWithinThatMonitor()
    {
        // A secondary monitor to the left of the primary: its work area spans negative X.
        (int x, int y) = IndicatorPlacement.Compute(
            cursorX: -900, cursorY: 500, gap: 2, size: 14,
            workLeft: -1920, workTop: 0, workRight: 0, workBottom: 1080);

        // Cursor - size - gap lands at -916; inside [-1920, 0 - 14] so it is not clamped.
        Assert.Equal(-916, x);
        Assert.Equal(484, y);
        Assert.True(x >= -1920 && x + 14 <= 0);
    }

    [Fact]
    public void Compute_HighDpiScaledGapAndSize_AppliesScaledOffset()
    {
        // 150% scaling: caller passes physical gap/size (2→3, 14→21) and a 2880×1620 work area.
        (int x, int y) = IndicatorPlacement.Compute(
            cursorX: 1440, cursorY: 810, gap: 3, size: 21,
            workLeft: 0, workTop: 0, workRight: 2880, workBottom: 1620);

        Assert.Equal(1440 - 21 - 3, x);
        Assert.Equal(810 - 21 - 3, y);
    }

    [Fact]
    public void Compute_DotLargerThanWorkArea_PinsToLowEdgeWithoutThrowing()
    {
        (int x, int y) = IndicatorPlacement.Compute(
            cursorX: 5, cursorY: 5, gap: 18, size: 100,
            workLeft: 0, workTop: 0, workRight: 40, workBottom: 40);

        Assert.Equal(0, x);
        Assert.Equal(0, y);
    }
}
