using Bishop.Flow.Input;

namespace Bishop.Flow.Tests;

public class PushToTalkHookTests
{
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int VK_RWIN = 0x5C;
    private const int VK_A = 0x41;

    /// <summary>Records the keys passed to <see cref="IKeyReleaser.Release"/> so tests can assert the
    /// hook's defensive Win-key release without touching the host's real keyboard state.</summary>
    private sealed class RecordingKeyReleaser : IKeyReleaser
    {
        public List<IReadOnlyList<ushort>> Releases { get; } = [];

        public void Release(IReadOnlyList<ushort> virtualKeys) => Releases.Add([.. virtualKeys]);
    }

    private static PushToTalkHook CreateHook(RecordingKeyReleaser releaser, int pttKey = VK_RWIN) =>
        new(pttKey, releaser);

    [Fact]
    public void ProcessKey_RightWinDown_RaisesPressedAndSwallows()
    {
        var hook = CreateHook(new RecordingKeyReleaser());
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        bool swallowed = hook.ProcessKey(WM_KEYDOWN, VK_RWIN);

        Assert.True(swallowed);
        Assert.Equal(1, pressed);
    }

    [Fact]
    public void ProcessKey_RightWinAutoRepeat_RaisesPressedOnlyOnce()
    {
        var hook = CreateHook(new RecordingKeyReleaser());
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);

        Assert.Equal(1, pressed);
    }

    [Fact]
    public void ProcessKey_DownThenUp_RaisesPressedThenReleasedOnce()
    {
        var releaser = new RecordingKeyReleaser();
        var hook = CreateHook(releaser);
        var pressed = 0;
        var released = 0;
        hook.PttPressed += (_, _) => pressed++;
        hook.PttReleased += (_, _) => released++;

        bool downSwallowed = hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        bool upSwallowed = hook.ProcessKey(WM_KEYUP, VK_RWIN);

        Assert.True(downSwallowed);
        Assert.True(upSwallowed);
        Assert.Equal(1, pressed);
        Assert.Equal(1, released);
        // The release fires the defensive Win-key clear exactly once.
        IReadOnlyList<ushort> release = Assert.Single(releaser.Releases);
        Assert.Equal(KeyReleaser.WinKeys, release);
    }

    [Fact]
    public void ProcessKey_FullHoldCycle_RepeatsCleanly()
    {
        var hook = CreateHook(new RecordingKeyReleaser());
        var pressed = 0;
        var released = 0;
        hook.PttPressed += (_, _) => pressed++;
        hook.PttReleased += (_, _) => released++;

        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        hook.ProcessKey(WM_KEYUP, VK_RWIN);
        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        hook.ProcessKey(WM_KEYUP, VK_RWIN);

        Assert.Equal(2, pressed);
        Assert.Equal(2, released);
    }

    [Fact]
    public void ProcessKey_UpWithoutPriorDown_DoesNotRaiseReleased()
    {
        var releaser = new RecordingKeyReleaser();
        var hook = CreateHook(releaser);
        var released = 0;
        hook.PttReleased += (_, _) => released++;

        bool swallowed = hook.ProcessKey(WM_KEYUP, VK_RWIN);

        Assert.True(swallowed);
        Assert.Equal(0, released);
        // No prior press means nothing was held, so no defensive release fires either.
        Assert.Empty(releaser.Releases);
    }

    [Theory]
    [InlineData(WM_SYSKEYDOWN)]
    [InlineData(WM_SYSKEYUP)]
    public void ProcessKey_SystemKeyMessages_AreHandled(int message)
    {
        var hook = CreateHook(new RecordingKeyReleaser());

        bool swallowed = hook.ProcessKey(message, VK_RWIN);

        Assert.True(swallowed);
    }

    [Theory]
    [InlineData(WM_KEYDOWN)]
    [InlineData(WM_KEYUP)]
    public void ProcessKey_OtherKey_IsIgnoredAndNotSwallowed(int message)
    {
        var hook = CreateHook(new RecordingKeyReleaser());
        var pressed = 0;
        var released = 0;
        hook.PttPressed += (_, _) => pressed++;
        hook.PttReleased += (_, _) => released++;

        bool swallowed = hook.ProcessKey(message, VK_A);

        Assert.False(swallowed);
        Assert.Equal(0, pressed);
        Assert.Equal(0, released);
    }

    [Fact]
    public void ProcessKey_ConfiguredKey_BindsToThatKeyAndIgnoresTheDefault()
    {
        var hook = CreateHook(new RecordingKeyReleaser(), VK_A);
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        // The configured key (A) drives PTT and is swallowed...
        bool aSwallowed = hook.ProcessKey(WM_KEYDOWN, VK_A);
        // ...while the old default (Right Windows) now passes through untouched.
        bool rwinSwallowed = hook.ProcessKey(WM_KEYDOWN, VK_RWIN);

        Assert.True(aSwallowed);
        Assert.False(rwinSwallowed);
        Assert.Equal(1, pressed);
    }

    [Theory]
    [InlineData(WM_KEYDOWN)]
    [InlineData(WM_KEYUP)]
    [InlineData(WM_SYSKEYDOWN)]
    [InlineData(WM_SYSKEYUP)]
    public void ProcessKey_InjectedPttKey_PassesThroughWithoutSwallowingOrRaising(int message)
    {
        var releaser = new RecordingKeyReleaser();
        var hook = CreateHook(releaser);
        var pressed = 0;
        var released = 0;
        hook.PttPressed += (_, _) => pressed++;
        hook.PttReleased += (_, _) => released++;

        // An injected event on the PTT key (e.g. our own SendInput release) must reach the OS, so it
        // is never swallowed and drives no PTT state.
        bool swallowed = hook.ProcessKey(message, VK_RWIN, isInjected: true);

        Assert.False(swallowed);
        Assert.Equal(0, pressed);
        Assert.Equal(0, released);
        Assert.Empty(releaser.Releases);
    }

    [Fact]
    public void ProcessKey_InjectedUp_DoesNotEndAHeldPress()
    {
        var releaser = new RecordingKeyReleaser();
        var hook = CreateHook(releaser);
        var released = 0;
        hook.PttReleased += (_, _) => released++;

        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        // An injected up (our own release) passes through and leaves the physical hold intact...
        bool injectedUpSwallowed = hook.ProcessKey(WM_KEYUP, VK_RWIN, isInjected: true);
        // ...so the genuine physical up still raises Released exactly once.
        bool physicalUpSwallowed = hook.ProcessKey(WM_KEYUP, VK_RWIN);

        Assert.False(injectedUpSwallowed);
        Assert.True(physicalUpSwallowed);
        Assert.Equal(1, released);
        Assert.Single(releaser.Releases);
    }
}
