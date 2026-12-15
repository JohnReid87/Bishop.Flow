using Wafl.Overlay;

namespace Wafl.Tests.Overlay;

public class OverlayMetricsTests
{
    // The logical (96-DPI) geometry the live window feeds in.
    private const int Dot = 14;
    private const int Window = 40;
    private const int Gap = 2;

    [Fact]
    public void Compute_NoDpiScaling_BacksWindowOffByThePad()
    {
        OverlayMetrics.WindowRect rect = OverlayMetrics.Compute(
            cursorX: 800, cursorY: 400, dpiScale: 1.0,
            Dot, Window, Gap,
            workLeft: 0, workTop: 0, workRight: 1920, workBottom: 1080);

        // Dot placement is (800-14-2, 400-14-2) = (784, 384); pad = (40-14)/2 = 13, so the window
        // origin is backed off by 13 and sized to the full 40px stage.
        rect.X.Should().Be(771);
        rect.Y.Should().Be(371);
        rect.Size.Should().Be(40);
    }

    [Fact]
    public void Compute_HighDpi150Percent_ScalesEveryDimension()
    {
        OverlayMetrics.WindowRect rect = OverlayMetrics.Compute(
            cursorX: 1440, cursorY: 810, dpiScale: 1.5,
            Dot, Window, Gap,
            workLeft: 0, workTop: 0, workRight: 2880, workBottom: 1620);

        // dot=21, win=60, gap=3, pad=(60-21)/2=19. Placement=(1440-21-3, 810-21-3)=(1416,786).
        rect.X.Should().Be(1416 - 19);
        rect.Y.Should().Be(786 - 19);
        rect.Size.Should().Be(60);
    }

    [Fact]
    public void Compute_CursorNearLeftEdge_ClampsDotThenAppliesPad()
    {
        OverlayMetrics.WindowRect rect = OverlayMetrics.Compute(
            cursorX: 5, cursorY: 400, dpiScale: 1.0,
            Dot, Window, Gap,
            workLeft: 0, workTop: 0, workRight: 1920, workBottom: 1080);

        // The dot clamps to x=0 at the work-area edge; the window then sits one pad (13) left of it.
        rect.X.Should().Be(-13);
        rect.Size.Should().Be(40);
    }

    [Fact]
    public void Compute_SecondaryMonitorNegativeOrigin_StaysWithinThatMonitor()
    {
        OverlayMetrics.WindowRect rect = OverlayMetrics.Compute(
            cursorX: -900, cursorY: 500, dpiScale: 1.0,
            Dot, Window, Gap,
            workLeft: -1920, workTop: 0, workRight: 0, workBottom: 1080);

        // Placement=(-916, 484); pad=13.
        rect.X.Should().Be(-916 - 13);
        rect.Y.Should().Be(484 - 13);
    }

    [Theory]
    [InlineData(0, 144u, 1.5)]    // success, 144 DPI -> 1.5x
    [InlineData(0, 96u, 1.0)]     // success, 96 DPI -> 1.0x
    [InlineData(0, 192u, 2.0)]    // success, 192 DPI -> 2.0x
    public void DpiScaleFromRaw_SuccessWithDpi_ReturnsRatioOverNinetySix(int hresult, uint dpiX, double expected)
    {
        OverlayMetrics.DpiScaleFromRaw(hresult, dpiX).Should().Be(expected);
    }

    [Fact]
    public void DpiScaleFromRaw_SuccessButZeroDpi_FallsBackToUnity()
    {
        OverlayMetrics.DpiScaleFromRaw(hresult: 0, dpiX: 0).Should().Be(1.0);
    }

    [Fact]
    public void DpiScaleFromRaw_FailedCall_FallsBackToUnityEvenWithReportedDpi()
    {
        // A non-zero HRESULT means the query failed; the reported DPI must be ignored.
        OverlayMetrics.DpiScaleFromRaw(hresult: unchecked((int)0x80070057), dpiX: 192).Should().Be(1.0);
    }

    [Fact]
    public void WithLabel_PutsTheLabelLeftOfTheStage_KeepingTheStageInPlace()
    {
        var stage = new OverlayMetrics.WindowRect(500, 300, 40);

        OverlayMetrics.WithLabel(stage, labelWidth: 150, workLeft: 0)
            .Should().Be(new OverlayMetrics.LabelledRect(350, 300, 190, 40, LabelOnLeft: true));
    }

    [Theory]
    [InlineData(149, false)]
    [InlineData(150, true)] // exactly fits
    public void WithLabel_NearTheLeftEdge_PutsTheLabelOnTheRight(int stageX, bool onLeft)
    {
        var stage = new OverlayMetrics.WindowRect(stageX, 300, 40);

        OverlayMetrics.LabelledRect rect = OverlayMetrics.WithLabel(stage, labelWidth: 150, workLeft: 0);

        rect.LabelOnLeft.Should().Be(onLeft);
        rect.X.Should().Be(onLeft ? stageX - 150 : stageX);
        rect.Width.Should().Be(190);
    }
}
