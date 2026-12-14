using System.Windows.Input;
using Bishop.Flow.Input;

namespace Bishop.Flow.Tests.Input;

public class HotkeyChordTests
{
    [Fact]
    public void Default_IsWinAltV()
    {
        HotkeyChord.DefaultPasteLastTranscript.ToString().Should().Be("Win+Alt+V");
        HotkeyChord.DefaultPasteLastTranscript.Modifiers.Should().Be(HotkeyModifiers.Win | HotkeyModifiers.Alt);
        HotkeyChord.DefaultPasteLastTranscript.VirtualKey.Should().Be(0x56);
    }

    [Theory]
    [InlineData("Win+Alt+V", "Win+Alt+V")]
    [InlineData("alt + win + v", "Win+Alt+V")]           // any order and case; display order is canonical
    [InlineData("Ctrl+Shift+F9", "Ctrl+Shift+F9")]
    [InlineData("Ctrl+Alt+5", "Ctrl+Alt+5")]              // digits read as "5", not WPF's "D5"
    [InlineData("Ctrl+D5", "Ctrl+5")]
    [InlineData("Win+Ctrl+Alt+Shift+Space", "Win+Ctrl+Alt+Shift+Space")]
    [InlineData("Win+Win+V", "Win+V")]                    // a repeated modifier is kept, not toggled off
    [InlineData("Ctrl+Alt+ctrl+V", "Ctrl+Alt+V")]
    public void Parse_RoundTripsThroughDisplayText(string text, string expected)
    {
        HotkeyChord.Parse(text)!.ToString().Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("V")]               // no modifier: would hijack plain typing
    [InlineData("Ctrl+Alt")]        // no final key
    [InlineData("Ctrl+Shift")]
    [InlineData("Hyper+V")]         // unknown modifier
    [InlineData("Ctrl+NotAKey")]
    [InlineData("Ctrl+42")]         // numeric enum value, not a key name
    public void Parse_BlankOrIncompleteText_IsNoChord(string? text)
    {
        HotkeyChord.Parse(text).Should().BeNull();
    }

    [Fact]
    public void FromKeyPress_KeyWithModifiers_BuildsTheChord()
    {
        HotkeyChord? chord = HotkeyChord.FromKeyPress(Key.V, ModifierKeys.Windows | ModifierKeys.Alt);

        chord.Should().Be(HotkeyChord.DefaultPasteLastTranscript);
    }

    [Theory]
    [InlineData(Key.LeftCtrl, ModifierKeys.Control)]   // only a modifier so far: keep waiting
    [InlineData(Key.LWin, ModifierKeys.Windows)]
    [InlineData(Key.System, ModifierKeys.Alt)]
    [InlineData(Key.V, ModifierKeys.None)]             // no modifier held
    public void FromKeyPress_IncompleteChord_IsNull(Key key, ModifierKeys held)
    {
        HotkeyChord.FromKeyPress(key, held).Should().BeNull();
    }
}
