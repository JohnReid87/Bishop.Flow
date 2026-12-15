using Wafl.Input;

namespace Wafl.Tests.Input;

public class EscapeCancelGateTests
{
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_A = 0x41;

    [Theory]
    [InlineData(WM_KEYDOWN, WM_KEYUP)]
    [InlineData(WM_SYSKEYDOWN, WM_SYSKEYUP)] // Esc pressed with Alt held
    public void EscWhileHeld_CancelsOnce_ThenSwallowsRepeatsAndTheKeyUp(int down, int up)
    {
        var gate = new EscapeCancelGate();

        gate.Evaluate(down, VK_ESCAPE, isSelfInjected: false, pttHeld: true).Should().Be(CancelKeyAction.Cancel);
        gate.Evaluate(down, VK_ESCAPE, isSelfInjected: false, pttHeld: true).Should().Be(CancelKeyAction.Swallow);
        gate.Evaluate(up, VK_ESCAPE, isSelfInjected: false, pttHeld: true).Should().Be(CancelKeyAction.Swallow);
    }

    [Fact]
    public void EscWhileNotHeld_PassesThrough()
    {
        var gate = new EscapeCancelGate();

        gate.Evaluate(WM_KEYDOWN, VK_ESCAPE, isSelfInjected: false, pttHeld: false).Should().Be(CancelKeyAction.PassThrough);
        gate.Evaluate(WM_KEYUP, VK_ESCAPE, isSelfInjected: false, pttHeld: false).Should().Be(CancelKeyAction.PassThrough);
    }

    [Fact]
    public void KeyUpAfterTheTriggerIsReleased_IsStillSwallowed()
    {
        var gate = new EscapeCancelGate();
        gate.Evaluate(WM_KEYDOWN, VK_ESCAPE, isSelfInjected: false, pttHeld: true);

        // The trigger came up before Esc did; the app must not see half a key press.
        gate.Evaluate(WM_KEYDOWN, VK_ESCAPE, isSelfInjected: false, pttHeld: false).Should().Be(CancelKeyAction.Swallow);
        gate.Evaluate(WM_KEYUP, VK_ESCAPE, isSelfInjected: false, pttHeld: false).Should().Be(CancelKeyAction.Swallow);

        // A fresh Esc afterwards is the app's again.
        gate.Evaluate(WM_KEYDOWN, VK_ESCAPE, isSelfInjected: false, pttHeld: false).Should().Be(CancelKeyAction.PassThrough);
    }

    [Fact]
    public void SecondEscInTheSameHold_CancelsAgain()
    {
        var gate = new EscapeCancelGate();
        gate.Evaluate(WM_KEYDOWN, VK_ESCAPE, isSelfInjected: false, pttHeld: true);
        gate.Evaluate(WM_KEYUP, VK_ESCAPE, isSelfInjected: false, pttHeld: true);

        gate.Evaluate(WM_KEYDOWN, VK_ESCAPE, isSelfInjected: false, pttHeld: true).Should().Be(CancelKeyAction.Cancel);
    }

    [Fact]
    public void OtherKeysAndSelfInjectedEsc_PassThrough()
    {
        var gate = new EscapeCancelGate();

        gate.Evaluate(WM_KEYDOWN, VK_A, isSelfInjected: false, pttHeld: true).Should().Be(CancelKeyAction.PassThrough);
        gate.Evaluate(WM_KEYDOWN, VK_ESCAPE, isSelfInjected: true, pttHeld: true).Should().Be(CancelKeyAction.PassThrough);
    }

    [Fact]
    public void UnhandledMessage_PassesThrough()
    {
        var gate = new EscapeCancelGate();

        gate.Evaluate(0x0102 /* WM_CHAR */, VK_ESCAPE, isSelfInjected: false, pttHeld: true).Should().Be(CancelKeyAction.PassThrough);
    }
}
