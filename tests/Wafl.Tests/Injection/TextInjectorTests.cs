using System.IO;
using System.Windows;
using System.Windows.Threading;
using Wafl.Injection;

namespace Wafl.Tests.Injection;

public class TextInjectorTests
{
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_RWIN = 0x5C;
    private const ushort VK_V = 0x56;

    private static TextInjector NewInjector(FakeTextInjectionPlatform platform) =>
        new(Dispatcher.CurrentDispatcher, platform);

    [Fact]
    public void ExcludeFromClipboardHistory_AddsEachPrivacyFormatAsZeroDword()
    {
        var data = new DataObject();
        data.SetText("transcript");

        DataObject marked = TextInjector.ExcludeFromClipboardHistory(data);

        marked.Should().BeSameAs(data);
        marked.GetText().Should().Be("transcript");
        foreach (string format in new[]
                 {
                     "ExcludeClipboardContentFromMonitorProcessing",
                     "CanIncludeInClipboardHistory",
                     "CanUploadToCloudClipboard",
                 })
        {
            var stream = marked.GetData(format).Should().BeOfType<MemoryStream>().Subject;
            stream.ToArray().Should().Equal(0, 0, 0, 0);
        }
    }

    [Fact]
    public void Inject_BackToBackIntoSameWindow_SpacesTheSecondTranscript()
    {
        var platform = new FakeTextInjectionPlatform { WindowClass = "Notepad" };
        var injector = NewInjector(platform);

        injector.Inject("First sentence.");
        injector.Inject("Second sentence.");

        platform.ClipboardText.Should().Equal("First sentence.", " Second sentence.");
    }

    [Fact]
    public void Inject_BackToBackIntoTerminal_SpacesTheTypedTranscript()
    {
        var platform = new FakeTextInjectionPlatform { WindowClass = "CASCADIA_HOSTING_WINDOW_CLASS" };
        var injector = NewInjector(platform);

        injector.Inject("one.");
        injector.Inject("two.");

        platform.UnicodeSent.Should().Equal("one.", " two.");
    }

    [Fact]
    public void Inject_NullOrWhitespace_DoesNothing()
    {
        var platform = new FakeTextInjectionPlatform();
        var injector = NewInjector(platform);

        injector.Inject(null);
        injector.Inject(string.Empty);
        injector.Inject("   ");

        platform.ForegroundWindowClassCalls.Should().Be(0);
        platform.UnicodeSent.Should().BeEmpty();
        platform.ClipboardText.Should().BeEmpty();
        platform.SendCtrlVCalls.Should().Be(0);
    }

    [Theory]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS")]
    [InlineData("ConsoleWindowClass")]
    public void Inject_TerminalWindow_TypesUnicodeAndLeavesClipboardUntouched(string windowClass)
    {
        var platform = new FakeTextInjectionPlatform { WindowClass = windowClass };
        var injector = NewInjector(platform);

        injector.Inject("hello");

        platform.UnicodeSent.Should().Equal(["hello"]);
        platform.ClipboardText.Should().BeEmpty();
        platform.SendCtrlVCalls.Should().Be(0);
        platform.RestoreClipboardCalls.Should().Be(0);
    }

    [Fact]
    public void Inject_TerminalWindow_FlattensNewlinesBeforeTyping()
    {
        var platform = new FakeTextInjectionPlatform { WindowClass = "ConsoleWindowClass" };
        var injector = NewInjector(platform);

        injector.Inject("line one\r\nline two\nline three");

        platform.UnicodeSent.Should().Equal(["line one line two line three"]);
    }

    [Theory]
    [InlineData("Notepad")]
    [InlineData("Chrome_WidgetWin_1")]
    [InlineData("")]
    public void Inject_NonTerminalWindow_SetsClipboardAndPastes(string windowClass)
    {
        var platform = new FakeTextInjectionPlatform { WindowClass = windowClass };
        var injector = NewInjector(platform);

        injector.Inject("paste me");

        platform.ClipboardText.Should().Equal(["paste me"]);
        platform.SendCtrlVCalls.Should().Be(1);
        platform.UnicodeSent.Should().BeEmpty();
    }

    [Fact]
    public void Inject_NonTerminalWindow_RestoresSnapshotWhenClipboardHadContent()
    {
        var snapshot = new DataObject();
        snapshot.SetData(DataFormats.UnicodeText, "prior");
        var platform = new FakeTextInjectionPlatform { WindowClass = "Notepad", Snapshot = snapshot };
        var injector = NewInjector(platform);

        injector.Inject("new text");

        platform.RestoreClipboardCalls.Should().Be(1);
        platform.RestoredSnapshot.Should().BeSameAs(snapshot);
    }

    [Fact]
    public void Inject_NonTerminalWindow_EmptyClipboard_ClearsAfterPaste()
    {
        var platform = new FakeTextInjectionPlatform { WindowClass = "Notepad", Snapshot = null };
        var injector = NewInjector(platform);

        injector.Inject("new text");

        platform.RestoreClipboardCalls.Should().Be(1);
        platform.RestoredSnapshot.Should().BeNull();
    }

    [Fact]
    public void Inject_UnreadableClipboard_TypesWithoutOverwritingIt()
    {
        var platform = new FakeTextInjectionPlatform { Unreadable = true };
        NewInjector(platform).Inject("text");
        platform.ClipboardText.Should().BeEmpty();
        platform.UnicodeSent.Should().Equal("text");
    }

    [Fact]
    public void Inject_PasteThrows_StillRestores()
    {
        var platform = new FakeTextInjectionPlatform { ThrowOnPaste = true };
        NewInjector(platform).Inject("text");
        platform.RestoreClipboardCalls.Should().Be(1);
    }

    [Fact]
    public void Inject_NewCopyBeforeTimer_PreservesNewClipboard()
    {
        var platform = new FakeTextInjectionPlatform { Deferred = true };
        NewInjector(platform).Inject("text");
        platform.ClipboardSequence++;
        platform.Timers.Dequeue()();
        platform.RestoreClipboardCalls.Should().Be(0);
    }

    [Fact]
    public void Inject_OverlappingPastes_RestoreOriginalOnce()
    {
        var original = new DataObject();
        var platform = new FakeTextInjectionPlatform { Deferred = true, Snapshot = original };
        var injector = NewInjector(platform);
        injector.Inject("first");
        platform.Snapshot = new DataObject();
        injector.Inject("second");
        platform.Timers.Dequeue()();
        platform.RestoreClipboardCalls.Should().Be(0);
        platform.Timers.Dequeue()();
        platform.RestoredSnapshot.Should().BeSameAs(original);
    }

    [Fact]
    public void Inject_SetsClipboardBeforePasting()
    {
        var platform = new FakeTextInjectionPlatform { WindowClass = "Notepad" };
        var injector = NewInjector(platform);

        injector.Inject("ordered");

        // The clipboard must be set before Ctrl+V is synthesised, else the paste reads stale content.
        platform.OrderLog.Should().Equal(["set:ordered", "ctrlv"]);
    }

    [Fact]
    public void Inject_PlatformThrows_IsSwallowed()
    {
        var platform = new FakeTextInjectionPlatform { WindowClass = "Notepad", ThrowOnSetClipboard = true };
        var injector = NewInjector(platform);

        // A failure in the injection path is logged, not propagated to the caller.
        injector.Inject("boom");
    }

    [Fact]
    public void CtrlVSequence_ClearsWinKeysThenPressesAndReleasesCtrlAroundV()
    {
        var sequence = TextInjector.CtrlVSequence();

        sequence.Should().Equal(
            [
                (VK_LWIN, true),
                (VK_RWIN, true),
                (VK_CONTROL, false),
                (VK_V, false),
                (VK_V, true),
                (VK_CONTROL, true),
            ]);
    }

    [Fact]
    public void CtrlVSequence_BeginsWithLeadingWinKeyUps()
    {
        var sequence = TextInjector.CtrlVSequence();

        // The leading LWin↑ RWin↑ defensively clears a held Win key before the injected Ctrl+V,
        // so the paste cannot land as Win+Ctrl+V (the audio-output selector).
        sequence[0].Should().Be((VK_LWIN, true));
        sequence[1].Should().Be((VK_RWIN, true));
    }

    [Fact]
    public void CtrlVSequence_HasBalancedDownAndUpPerKey()
    {
        var sequence = TextInjector.CtrlVSequence();

        foreach (ushort key in new[] { VK_CONTROL, VK_V })
        {
            sequence.Count(k => k.VirtualKey == key && !k.KeyUp).Should().Be(1);
            sequence.Count(k => k.VirtualKey == key && k.KeyUp).Should().Be(1);
        }
    }

    [Theory]
    [InlineData(true, false, "LWin")]
    [InlineData(false, true, "RWin")]
    [InlineData(true, true, "LWin and RWin")]
    public void HeldWinKeyWarning_NamesHeldKeys(bool lwinDown, bool rwinDown, string expected)
    {
        TextInjector.HeldWinKeyWarning(lwinDown, rwinDown).Should().Be(expected);
    }

    [Fact]
    public void HeldWinKeyWarning_NoKeyHeld_ReturnsNull()
    {
        TextInjector.HeldWinKeyWarning(lwinDown: false, rwinDown: false).Should().BeNull();
    }

    [Fact]
    public void CopyDataObject_NullSource_ReturnsNull()
    {
        TextInjector.CopyDataObject(null).Should().BeNull();
    }

    [Fact]
    public void CopyDataObject_EmptySource_ReturnsNull()
    {
        TextInjector.CopyDataObject(new DataObject()).Should().BeNull();
    }

    [Fact]
    public void CopyDataObject_PreservesDataAcrossFormats()
    {
        var source = new DataObject();
        source.SetData(DataFormats.UnicodeText, "prior clipboard text");
        source.SetData("Custom", 42);

        var copy = TextInjector.CopyDataObject(source);

        copy.Should().NotBeNull();
        copy!.GetData(DataFormats.UnicodeText).Should().Be("prior clipboard text");
        copy.GetData("Custom").Should().Be(42);
    }

    [Fact]
    public void CopyDataObject_IsDetachedFromSource()
    {
        var source = new DataObject();
        source.SetData(DataFormats.UnicodeText, "original");

        var copy = TextInjector.CopyDataObject(source);

        // Mutating the source after the copy must not bleed into the snapshot.
        source.SetData(DataFormats.UnicodeText, "mutated");

        copy.Should().NotBeNull();
        copy!.GetData(DataFormats.UnicodeText).Should().Be("original");
    }

    [Theory]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS")]
    [InlineData("ConsoleWindowClass")]
    public void IsTerminalWindowClass_RecognisedTerminals_ReturnsTrue(string windowClass)
    {
        TextInjector.IsTerminalWindowClass(windowClass).Should().BeTrue();
    }

    [Theory]
    [InlineData("Notepad")]
    [InlineData("Chrome_WidgetWin_1")]
    [InlineData("")]
    [InlineData(null)]
    public void IsTerminalWindowClass_OtherWindows_ReturnsFalse(string? windowClass)
    {
        TextInjector.IsTerminalWindowClass(windowClass).Should().BeFalse();
    }

    [Fact]
    public void IsTerminalWindowClass_IsCaseSensitive()
    {
        // Win32 class names are exact; a different-cased string is a different class.
        TextInjector.IsTerminalWindowClass("consolewindowclass").Should().BeFalse();
    }

    [Theory]
    [InlineData("line one\r\nline two", "line one line two")]
    [InlineData("line one\nline two", "line one line two")]
    [InlineData("line one\rline two", "line one line two")]
    [InlineData("a\r\n\r\nb", "a  b")]
    [InlineData("no newlines here", "no newlines here")]
    public void FlattenNewlines_ReplacesEveryLineBreakWithASpace(string input, string expected)
    {
        TextInjector.FlattenNewlines(input).Should().Be(expected);
    }

    [Fact]
    public void UnicodeKeystrokes_EmitsKeydownThenKeyupPerCharacter()
    {
        var keystrokes = TextInjector.UnicodeKeystrokes("Hi");

        keystrokes.Should().Equal(
            [
                ((ushort)'H', false),
                ((ushort)'H', true),
                ((ushort)'i', false),
                ((ushort)'i', true),
            ]);
    }

    [Fact]
    public void UnicodeKeystrokes_EmptyString_ReturnsEmpty()
    {
        TextInjector.UnicodeKeystrokes(string.Empty).Should().BeEmpty();
    }

    [Fact]
    public void UnicodeKeystrokes_NonAsciiCharacter_UsesItsCodeUnitAsScanCode()
    {
        // The scan code carries the literal UTF-16 code unit under KEYEVENTF_UNICODE.
        var keystrokes = TextInjector.UnicodeKeystrokes("é");

        keystrokes.Count.Should().Be(2);
        keystrokes[0].Should().Be(((ushort)'é', false));
        keystrokes[1].Should().Be(((ushort)'é', true));
    }

    [Fact]
    public void UnicodeKeystrokes_SupplementaryCharacter_EmitsBothSurrogateUnits()
    {
        // "😀" (U+1F600) is a surrogate pair in UTF-16; each unit goes out as its own keystroke.
        const string emoji = "😀";
        var keystrokes = TextInjector.UnicodeKeystrokes(emoji);

        keystrokes.Count.Should().Be(4);
        keystrokes[0].Should().Be(((ushort)emoji[0], false));
        keystrokes[1].Should().Be(((ushort)emoji[0], true));
        keystrokes[2].Should().Be(((ushort)emoji[1], false));
        keystrokes[3].Should().Be(((ushort)emoji[1], true));
    }

    /// <summary>
    /// Records which injection path <see cref="TextInjector.Inject"/> took without touching the real
    /// desktop — the clipboard, foreground window, or <c>SendInput</c>.
    /// </summary>
    private sealed class FakeTextInjectionPlatform : ITextInjectionPlatform
    {
        public string WindowClass { get; set; } = string.Empty;
        public DataObject? Snapshot { get; set; }
        public bool ThrowOnSetClipboard { get; set; }

        public int ForegroundWindowClassCalls { get; private set; }
        public int SendCtrlVCalls { get; private set; }
        public int RestoreClipboardCalls { get; private set; }
        public DataObject? RestoredSnapshot { get; private set; }
        public List<string> ClipboardText { get; } = [];
        public List<string> UnicodeSent { get; } = [];
        public List<string> OrderLog { get; } = [];

        public string ForegroundWindowClass()
        {
            ForegroundWindowClassCalls++;
            return WindowClass;
        }

        public IntPtr WindowHandle { get; set; } = new(0x1234);

        public IntPtr ForegroundWindowHandle() => WindowHandle;

        public uint ClipboardSequence { get; set; }
        public bool ThrowOnPaste { get; init; }
        public bool Unreadable { get; init; }
        public bool Deferred { get; init; }
        public Queue<Action> Timers { get; } = new();

        public bool TrySnapshotClipboard(out DataObject? snapshot)
        {
            snapshot = Snapshot;
            return !Unreadable;
        }

        public void AfterPaste(Action cleanup)
        {
            if (Deferred)
            {
                Timers.Enqueue(cleanup);
            }
            else
            {
                cleanup();
            }
        }

        public void SetClipboardText(string text)
        {
            if (ThrowOnSetClipboard)
            {
                throw new InvalidOperationException("clipboard busy");
            }

            ClipboardSequence++;
            ClipboardText.Add(text);
            OrderLog.Add($"set:{text}");
        }

        public void SendCtrlV()
        {
            if (ThrowOnPaste)
            {
                throw new InvalidOperationException("paste failed");
            }

            SendCtrlVCalls++;
            OrderLog.Add("ctrlv");
        }

        public void SendUnicode(string text) => UnicodeSent.Add(text);

        public void RestoreClipboard(DataObject? snapshot)
        {
            RestoreClipboardCalls++;
            RestoredSnapshot = snapshot;
        }
    }
}
