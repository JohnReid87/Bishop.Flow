using System.Windows;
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

    [Fact]
    public void CopyDataObject_NullSource_ReturnsNull()
    {
        Assert.Null(TextInjector.CopyDataObject(null));
    }

    [Fact]
    public void CopyDataObject_EmptySource_ReturnsNull()
    {
        Assert.Null(TextInjector.CopyDataObject(new DataObject()));
    }

    [Fact]
    public void CopyDataObject_PreservesDataAcrossFormats()
    {
        var source = new DataObject();
        source.SetData(DataFormats.UnicodeText, "prior clipboard text");
        source.SetData("Custom", 42);

        var copy = TextInjector.CopyDataObject(source);

        Assert.NotNull(copy);
        Assert.Equal("prior clipboard text", copy!.GetData(DataFormats.UnicodeText));
        Assert.Equal(42, copy.GetData("Custom"));
    }

    [Fact]
    public void CopyDataObject_IsDetachedFromSource()
    {
        var source = new DataObject();
        source.SetData(DataFormats.UnicodeText, "original");

        var copy = TextInjector.CopyDataObject(source);

        // Mutating the source after the copy must not bleed into the snapshot.
        source.SetData(DataFormats.UnicodeText, "mutated");

        Assert.NotNull(copy);
        Assert.Equal("original", copy!.GetData(DataFormats.UnicodeText));
    }
}
