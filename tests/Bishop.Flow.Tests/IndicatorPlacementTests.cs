using Bishop.Flow.Overlay;

namespace Bishop.Flow.Tests;

public class IndicatorPlacementTests
{
    // A typical 1920×1080 primary monitor work area (no DPI scaling, no taskbar reservation here).
    private const int Left = 0;
    private const int Top = 0;
    private const int Right = 1920;
    private const int Bottom = 1080;

    [Fact]
    public void Compute_CursorWellInsideWorkArea_OffsetsDownAndRight()
    {
        (int x, int y) = IndicatorPlacement.Compute(
            cursorX: 800, cursorY: 400, offset: 18, size: 14,
            Left, Top, Right, Bottom);

        Assert.Equal(818, x);
        Assert.Equal(418, y);
    }

    [Fact]
    public void Compute_CursorNearRightEdge_ClampsDotFullyOnScreen()
    {
        (int x, int _) = IndicatorPlacement.Compute(
            cursorX: 1915, cursorY: 400, offset: 18, size: 14,
            Left, Top, Right, Bottom);

        // The dot's right edge (x + size) must not exceed the work-area right edge.
        Assert.Equal(Right - 14, x);
    }

    [Fact]
    public void Compute_CursorNearBottomEdge_ClampsDotFullyOnScreen()
    {
        (int _, int y) = IndicatorPlacement.Compute(
            cursorX: 800, cursorY: 1078, offset: 18, size: 14,
            Left, Top, Right, Bottom);

        Assert.Equal(Bottom - 14, y);
    }

    [Fact]
    public void Compute_SecondaryMonitorWithNegativeOrigin_StaysWithinThatMonitor()
    {
        // A secondary monitor to the left of the primary: its work area spans negative X.
        (int x, int y) = IndicatorPlacement.Compute(
            cursorX: -1910, cursorY: 500, offset: 18, size: 14,
            workLeft: -1920, workTop: 0, workRight: 0, workBottom: 1080);

        // Cursor + offset would land at -1892; clamp keeps the dot inside [-1920, 0 - 14].
        Assert.Equal(-1892, x);
        Assert.Equal(518, y);
        Assert.True(x >= -1920 && x + 14 <= 0);
    }

    [Fact]
    public void Compute_HighDpiScaledOffsetAndSize_ClampsAgainstScaledWorkArea()
    {
        // 150% scaling: caller passes physical offset/size (18→27, 14→21) and a 2880×1620 work area.
        (int x, int y) = IndicatorPlacement.Compute(
            cursorX: 2875, cursorY: 1615, offset: 27, size: 21,
            workLeft: 0, workTop: 0, workRight: 2880, workBottom: 1620);

        Assert.Equal(2880 - 21, x);
        Assert.Equal(1620 - 21, y);
    }

    [Fact]
    public void Compute_DotLargerThanWorkArea_PinsToLowEdgeWithoutThrowing()
    {
        (int x, int y) = IndicatorPlacement.Compute(
            cursorX: 5, cursorY: 5, offset: 18, size: 100,
            workLeft: 0, workTop: 0, workRight: 40, workBottom: 40);

        Assert.Equal(0, x);
        Assert.Equal(0, y);
    }
}
