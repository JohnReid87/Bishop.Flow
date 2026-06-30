using System.Windows;
using Bishop.Flow.Injection;

namespace Bishop.Flow.Tests;

public class TextInjectorTests
{
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_RWIN = 0x5C;
    private const ushort VK_V = 0x56;

    [Fact]
    public void CtrlVSequence_ClearsWinKeysThenPressesAndReleasesCtrlAroundV()
    {
        var sequence = TextInjector.CtrlVSequence();

        Assert.Equal(
            [
                (VK_LWIN, true),
                (VK_RWIN, true),
                (VK_CONTROL, false),
                (VK_V, false),
                (VK_V, true),
                (VK_CONTROL, true),
            ],
            sequence);
    }

    [Fact]
    public void CtrlVSequence_BeginsWithLeadingWinKeyUps()
    {
        var sequence = TextInjector.CtrlVSequence();

        // The leading LWin↑ RWin↑ defensively clears a held Win key before the injected Ctrl+V,
        // so the paste cannot land as Win+Ctrl+V (the audio-output selector).
        Assert.Equal((VK_LWIN, true), sequence[0]);
        Assert.Equal((VK_RWIN, true), sequence[1]);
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

    [Theory]
    [InlineData(true, false, "LWin")]
    [InlineData(false, true, "RWin")]
    [InlineData(true, true, "LWin and RWin")]
    public void HeldWinKeyWarning_NamesHeldKeys(bool lwinDown, bool rwinDown, string expected)
    {
        Assert.Equal(expected, TextInjector.HeldWinKeyWarning(lwinDown, rwinDown));
    }

    [Fact]
    public void HeldWinKeyWarning_NoKeyHeld_ReturnsNull()
    {
        Assert.Null(TextInjector.HeldWinKeyWarning(lwinDown: false, rwinDown: false));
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

    [Theory]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS")]
    [InlineData("ConsoleWindowClass")]
    public void IsTerminalWindowClass_RecognisedTerminals_ReturnsTrue(string windowClass)
    {
        Assert.True(TextInjector.IsTerminalWindowClass(windowClass));
    }

    [Theory]
    [InlineData("Notepad")]
    [InlineData("Chrome_WidgetWin_1")]
    [InlineData("")]
    [InlineData(null)]
    public void IsTerminalWindowClass_OtherWindows_ReturnsFalse(string? windowClass)
    {
        Assert.False(TextInjector.IsTerminalWindowClass(windowClass));
    }

    [Fact]
    public void IsTerminalWindowClass_IsCaseSensitive()
    {
        // Win32 class names are exact; a different-cased string is a different class.
        Assert.False(TextInjector.IsTerminalWindowClass("consolewindowclass"));
    }

    [Theory]
    [InlineData("line one\r\nline two", "line one line two")]
    [InlineData("line one\nline two", "line one line two")]
    [InlineData("line one\rline two", "line one line two")]
    [InlineData("a\r\n\r\nb", "a  b")]
    [InlineData("no newlines here", "no newlines here")]
    public void FlattenNewlines_ReplacesEveryLineBreakWithASpace(string input, string expected)
    {
        Assert.Equal(expected, TextInjector.FlattenNewlines(input));
    }

    [Fact]
    public void UnicodeKeystrokes_EmitsKeydownThenKeyupPerCharacter()
    {
        var keystrokes = TextInjector.UnicodeKeystrokes("Hi");

        Assert.Equal(
            [
                ((ushort)'H', false),
                ((ushort)'H', true),
                ((ushort)'i', false),
                ((ushort)'i', true),
            ],
            keystrokes);
    }

    [Fact]
    public void UnicodeKeystrokes_EmptyString_ReturnsEmpty()
    {
        Assert.Empty(TextInjector.UnicodeKeystrokes(string.Empty));
    }

    [Fact]
    public void UnicodeKeystrokes_NonAsciiCharacter_UsesItsCodeUnitAsScanCode()
    {
        // The scan code carries the literal UTF-16 code unit under KEYEVENTF_UNICODE.
        var keystrokes = TextInjector.UnicodeKeystrokes("é");

        Assert.Equal(2, keystrokes.Count);
        Assert.Equal(((ushort)'é', false), keystrokes[0]);
        Assert.Equal(((ushort)'é', true), keystrokes[1]);
    }

    [Fact]
    public void UnicodeKeystrokes_SupplementaryCharacter_EmitsBothSurrogateUnits()
    {
        // "😀" (U+1F600) is a surrogate pair in UTF-16; each unit goes out as its own keystroke.
        const string emoji = "😀";
        var keystrokes = TextInjector.UnicodeKeystrokes(emoji);

        Assert.Equal(4, keystrokes.Count);
        Assert.Equal(((ushort)emoji[0], false), keystrokes[0]);
        Assert.Equal(((ushort)emoji[0], true), keystrokes[1]);
        Assert.Equal(((ushort)emoji[1], false), keystrokes[2]);
        Assert.Equal(((ushort)emoji[1], true), keystrokes[3]);
    }
}
