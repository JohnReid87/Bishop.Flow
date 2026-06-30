using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests;

public class TrayIconControllerTests
{
    [Fact]
    public void FormatConnectingToolTip_ShowsConnectingBeforeBytesFlow()
    {
        // Shown between a download starting and the first byte landing, when a static 0% would read
        // as "stuck" rather than "connecting".
        string tooltip = TrayIconController.FormatConnectingToolTip("small.en");

        Assert.Equal("Bishop Flow - downloading small.en — connecting...", tooltip);
    }

    [Fact]
    public void FormatDownloadToolTip_ShowsModelReceivedTotalAndPercent()
    {
        string tooltip = TrayIconController.FormatDownloadToolTip("small.en", 142_000_000, 466_000_000);

        Assert.Equal("Bishop Flow - downloading small.en 142/466 MB (30%)", tooltip);
    }

    [Fact]
    public void FormatDownloadToolTip_AtZeroBytes_ReadsZeroPercent()
    {
        string tooltip = TrayIconController.FormatDownloadToolTip("small.en", 0, 466_000_000);

        Assert.Equal("Bishop Flow - downloading small.en 0/466 MB (0%)", tooltip);
    }

    [Fact]
    public void FormatDownloadToolTip_ClampsToNinetyNinePercentUntilBytesFinish()
    {
        // The total is only approximate, so a near-complete (or over-shooting) download must never
        // claim 100% — that is reserved for the "ready" balloon after warm-up.
        string nearlyDone = TrayIconController.FormatDownloadToolTip("small.en", 466_000_000, 466_000_000);

        Assert.Contains("(99%)", nearlyDone);
    }

    [Fact]
    public void FormatDownloadToolTip_ZeroTotal_DoesNotDivideByZero()
    {
        string tooltip = TrayIconController.FormatDownloadToolTip("small.en", 0, 0);

        Assert.Equal("Bishop Flow - downloading small.en 0/0 MB (0%)", tooltip);
    }
}
