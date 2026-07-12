using Bishop.Flow.Input;

namespace Bishop.Flow.Tests.Input;

public class PttKeyGateTests
{
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int VK_RWIN = 0x5C;
    private const int VK_A = 0x41;

    [Fact]
    public void Evaluate_FirstPttDown_IsPress()
    {
        var gate = new PttKeyGate(VK_RWIN);

        gate.Evaluate(WM_KEYDOWN, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Press);
    }

    [Fact]
    public void Evaluate_AutoRepeatDown_IsSwallowedAfterTheFirstPress()
    {
        var gate = new PttKeyGate(VK_RWIN);

        gate.Evaluate(WM_KEYDOWN, VK_RWIN, isSelfInjected: false);

        // A second down while still held does not re-press; it is just swallowed.
        gate.Evaluate(WM_KEYDOWN, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Swallow);
    }

    [Fact]
    public void Evaluate_UpAfterHeldDown_IsRelease()
    {
        var gate = new PttKeyGate(VK_RWIN);

        gate.Evaluate(WM_KEYDOWN, VK_RWIN, isSelfInjected: false);

        gate.Evaluate(WM_KEYUP, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Release);
    }

    [Fact]
    public void Evaluate_UpWithoutPriorDown_IsSwallowedNotReleased()
    {
        var gate = new PttKeyGate(VK_RWIN);

        // Nothing is held, so an up is swallowed but signals no release.
        gate.Evaluate(WM_KEYUP, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Swallow);
    }

    [Fact]
    public void Evaluate_FullHoldCycle_PressesAndReleasesEachTime()
    {
        var gate = new PttKeyGate(VK_RWIN);

        gate.Evaluate(WM_KEYDOWN, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Press);
        gate.Evaluate(WM_KEYUP, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Release);
        gate.Evaluate(WM_KEYDOWN, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Press);
        gate.Evaluate(WM_KEYUP, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Release);
    }

    [Fact]
    public void Evaluate_SystemKeyDown_IsPressLikeAPlainDown()
    {
        var gate = new PttKeyGate(VK_RWIN);

        gate.Evaluate(WM_SYSKEYDOWN, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Press);
    }

    [Fact]
    public void Evaluate_SystemKeyUpWithoutPriorDown_IsSwallowedLikeAPlainUp()
    {
        var gate = new PttKeyGate(VK_RWIN);

        gate.Evaluate(WM_SYSKEYUP, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Swallow);
    }

    [Theory]
    [InlineData(WM_KEYDOWN)]
    [InlineData(WM_KEYUP)]
    public void Evaluate_OtherKey_PassesThrough(int message)
    {
        var gate = new PttKeyGate(VK_RWIN);

        gate.Evaluate(message, VK_A, isSelfInjected: false).Should().Be(PttKeyAction.PassThrough);
    }

    [Theory]
    [InlineData(WM_KEYDOWN)]
    [InlineData(WM_KEYUP)]
    [InlineData(WM_SYSKEYDOWN)]
    [InlineData(WM_SYSKEYUP)]
    public void Evaluate_SelfInjectedPttKey_PassesThroughWithoutChangingState(int message)
    {
        var gate = new PttKeyGate(VK_RWIN);

        gate.Evaluate(message, VK_RWIN, isSelfInjected: true).Should().Be(PttKeyAction.PassThrough);
    }

    [Fact]
    public void Evaluate_SelfInjectedUp_DoesNotEndAHeldPress()
    {
        var gate = new PttKeyGate(VK_RWIN);

        gate.Evaluate(WM_KEYDOWN, VK_RWIN, isSelfInjected: false);
        // The app's own auto-release up passes through and leaves the hold intact...
        gate.Evaluate(WM_KEYUP, VK_RWIN, isSelfInjected: true).Should().Be(PttKeyAction.PassThrough);
        // ...so the genuine physical up still releases.
        gate.Evaluate(WM_KEYUP, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Release);
    }

    [Fact]
    public void Evaluate_ForeignInjectedDown_IsPressLikeAPhysicalKey()
    {
        var gate = new PttKeyGate(VK_RWIN);

        // Foreign injected input (e.g. a firmware-remapped mouse button) is not self-injected, so a
        // down matching the PTT key triggers a real press rather than being passed through.
        gate.Evaluate(WM_KEYDOWN, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Press);
    }

    [Fact]
    public void Evaluate_ForeignInjectedHoldCycle_PressesThenReleases()
    {
        var gate = new PttKeyGate(VK_RWIN);

        // A full press/release delivered entirely by a foreign injector behaves like a physical hold.
        gate.Evaluate(WM_KEYDOWN, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Press);
        gate.Evaluate(WM_KEYUP, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.Release);
    }

    [Fact]
    public void Evaluate_UnknownMessage_PassesThrough()
    {
        var gate = new PttKeyGate(VK_RWIN);

        // A message that is neither a down nor an up for the PTT key is not swallowed.
        gate.Evaluate(0x0200, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.PassThrough);
    }

    [Fact]
    public void Evaluate_ConfiguredKey_BindsToThatKeyAndIgnoresTheDefault()
    {
        var gate = new PttKeyGate(VK_A);

        gate.Evaluate(WM_KEYDOWN, VK_A, isSelfInjected: false).Should().Be(PttKeyAction.Press);
        gate.Evaluate(WM_KEYDOWN, VK_RWIN, isSelfInjected: false).Should().Be(PttKeyAction.PassThrough);
    }
}
