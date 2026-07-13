using Bishop.Flow.Input;

namespace Bishop.Flow.Tests.Input;

public class MouseButtonGateTests
{
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;

    // The XBUTTON discriminator lives in the high word of mouseData: 1 = MB4 (XButton1), 2 = MB5.
    private const int Mb4MouseData = 0x0001 << 16;
    private const int Mb5MouseData = 0x0002 << 16;

    [Fact]
    public void Evaluate_FirstButtonDown_IsPress()
    {
        var gate = new MouseButtonGate(PttMouseButton.XButton1);

        gate.Evaluate(WM_XBUTTONDOWN, Mb4MouseData).Should().Be(PttKeyAction.Press);
    }

    [Fact]
    public void Evaluate_RepeatDown_IsSwallowedAfterTheFirstPress()
    {
        var gate = new MouseButtonGate(PttMouseButton.XButton1);

        gate.Evaluate(WM_XBUTTONDOWN, Mb4MouseData);

        // A second down while still held does not re-press; it is just swallowed.
        gate.Evaluate(WM_XBUTTONDOWN, Mb4MouseData).Should().Be(PttKeyAction.Swallow);
    }

    [Fact]
    public void Evaluate_UpAfterHeldDown_IsRelease()
    {
        var gate = new MouseButtonGate(PttMouseButton.XButton1);

        gate.Evaluate(WM_XBUTTONDOWN, Mb4MouseData);

        gate.Evaluate(WM_XBUTTONUP, Mb4MouseData).Should().Be(PttKeyAction.Release);
    }

    [Fact]
    public void Evaluate_UpWithoutPriorDown_IsSwallowedNotReleased()
    {
        var gate = new MouseButtonGate(PttMouseButton.XButton1);

        // Nothing is held, so an up is swallowed but signals no release.
        gate.Evaluate(WM_XBUTTONUP, Mb4MouseData).Should().Be(PttKeyAction.Swallow);
    }

    [Fact]
    public void Evaluate_FullHoldCycle_PressesAndReleasesEachTime()
    {
        var gate = new MouseButtonGate(PttMouseButton.XButton1);

        gate.Evaluate(WM_XBUTTONDOWN, Mb4MouseData).Should().Be(PttKeyAction.Press);
        gate.Evaluate(WM_XBUTTONUP, Mb4MouseData).Should().Be(PttKeyAction.Release);
        gate.Evaluate(WM_XBUTTONDOWN, Mb4MouseData).Should().Be(PttKeyAction.Press);
        gate.Evaluate(WM_XBUTTONUP, Mb4MouseData).Should().Be(PttKeyAction.Release);
    }

    [Fact]
    public void Evaluate_OtherThumbButton_PassesThrough()
    {
        var gate = new MouseButtonGate(PttMouseButton.XButton1);

        // MB5 shares the WM_XBUTTON* messages but carries a different discriminator, so binding MB4
        // leaves MB5 working normally.
        gate.Evaluate(WM_XBUTTONDOWN, Mb5MouseData).Should().Be(PttKeyAction.PassThrough);
        gate.Evaluate(WM_XBUTTONUP, Mb5MouseData).Should().Be(PttKeyAction.PassThrough);
    }

    [Theory]
    [InlineData(WM_MBUTTONDOWN)]
    [InlineData(WM_MBUTTONUP)]
    [InlineData(0x0201)] // WM_LBUTTONDOWN
    [InlineData(0x0200)] // WM_MOUSEMOVE
    public void Evaluate_OtherMessages_PassThrough(int message)
    {
        var gate = new MouseButtonGate(PttMouseButton.XButton1);

        gate.Evaluate(message, Mb4MouseData).Should().Be(PttKeyAction.PassThrough);
    }

    [Fact]
    public void Evaluate_MiddleButton_IgnoresDiscriminatorAndTracksItsOwnMessages()
    {
        var gate = new MouseButtonGate(PttMouseButton.Middle);

        // The middle button has no XBUTTON discriminator, so any mouseData (here 0) still presses.
        gate.Evaluate(WM_MBUTTONDOWN, 0).Should().Be(PttKeyAction.Press);
        gate.Evaluate(WM_MBUTTONUP, 0).Should().Be(PttKeyAction.Release);
    }

    [Fact]
    public void Evaluate_MiddleButton_IgnoresThumbButtonMessages()
    {
        var gate = new MouseButtonGate(PttMouseButton.Middle);

        gate.Evaluate(WM_XBUTTONDOWN, Mb4MouseData).Should().Be(PttKeyAction.PassThrough);
    }

    [Fact]
    public void Evaluate_ConfiguredButton_BindsToThatButtonAndIgnoresTheOthers()
    {
        var gate = new MouseButtonGate(PttMouseButton.XButton2);

        gate.Evaluate(WM_XBUTTONDOWN, Mb5MouseData).Should().Be(PttKeyAction.Press);
        gate.Evaluate(WM_XBUTTONDOWN, Mb4MouseData).Should().Be(PttKeyAction.PassThrough);
    }
}
