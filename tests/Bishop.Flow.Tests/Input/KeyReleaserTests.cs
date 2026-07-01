using Bishop.Flow.Input;

namespace Bishop.Flow.Tests.Input;

public class KeyReleaserTests
{
    private const uint KEYEVENTF_KEYUP = 0x0002;

    /// <summary>Records the events handed to the send seam (and returns a configurable accepted-count)
    /// so the released keys can be asserted without SendInput touching the host keyboard.</summary>
    private sealed class RecordingSender
    {
        private readonly Func<int, uint> _result;

        public RecordingSender(Func<int, uint>? result = null) => _result = result ?? (count => (uint)count);

        public int CallCount { get; private set; }
        public IReadOnlyList<KeyboardInput.KeyboardEvent>? LastEvents { get; private set; }

        public uint Send(IReadOnlyList<KeyboardInput.KeyboardEvent> events)
        {
            CallCount++;
            LastEvents = [.. events];
            return _result(events.Count);
        }
    }

    [Fact]
    public void Release_EmptyList_DoesNotSend()
    {
        var sender = new RecordingSender();
        var releaser = new KeyReleaser(sender.Send);

        releaser.Release([]);

        sender.CallCount.Should().Be(0);
    }

    [Fact]
    public void Release_AllModifiers_SendsAKeyUpForEachInOrder()
    {
        var sender = new RecordingSender();
        var releaser = new KeyReleaser(sender.Send);

        releaser.Release(KeyReleaser.AllModifiers);

        sender.CallCount.Should().Be(1);
        sender.LastEvents.Should().NotBeNull();
        sender.LastEvents!.Count.Should().Be(KeyReleaser.AllModifiers.Count);
        for (int i = 0; i < KeyReleaser.AllModifiers.Count; i++)
        {
            KeyboardInput.KeyboardEvent ev = sender.LastEvents[i];
            ev.VirtualKey.Should().Be(KeyReleaser.AllModifiers[i]);
            ev.ScanCode.Should().Be((ushort)0);
            ev.Flags.Should().Be(KEYEVENTF_KEYUP);
        }
    }

    [Fact]
    public void Release_AllModifiers_SendsOneEventPerKey()
    {
        var sender = new RecordingSender();
        var releaser = new KeyReleaser(sender.Send);

        releaser.Release(KeyReleaser.AllModifiers);

        sender.LastEvents!.Count.Should().Be(KeyReleaser.AllModifiers.Count);
    }

    [Fact]
    public void Release_PartialSend_StillCompletes()
    {
        // The OS accepting fewer events than sent drives the error-logging branch; it must not throw.
        var sender = new RecordingSender(_ => 0);
        var releaser = new KeyReleaser(sender.Send);

        releaser.Release(KeyReleaser.AllModifiers);

        sender.CallCount.Should().Be(1);
    }
}
