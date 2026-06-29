using Bishop.Flow.Injection;

namespace Bishop.Flow.Tests;

public class TextInjectorTests
{
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_V = 0x56;

    [Fact]
    public void CtrlVSequence_PressesAndReleasesCtrlAroundV()
    {
        var sequence = TextInjector.CtrlVSequence();

        Assert.Equal(
            [
                (VK_CONTROL, false),
                (VK_V, false),
                (VK_V, true),
                (VK_CONTROL, true),
            ],
            sequence);
    }

    [Fact]
    public void CtrlVSequence_HasBalancedDownAndUpPerKey()
    {
        var sequence = TextInjector.CtrlVSequence();

        foreach (ushort key in new[] { VK_CONTROL, VK_V })
        {
            Assert.Equal(1, sequence.Count(k => k.VirtualKey == key && !k.KeyUp));
            Assert.Equal(1, sequence.Count(k => k.VirtualKey == key && k.KeyUp));
        }
    }
}
