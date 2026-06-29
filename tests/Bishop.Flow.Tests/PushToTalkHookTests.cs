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

    [Fact]
    public void ProcessKey_RightWinDown_RaisesPressedAndSwallows()
    {
        var hook = new PushToTalkHook();
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        bool swallowed = hook.ProcessKey(WM_KEYDOWN, VK_RWIN);

        Assert.True(swallowed);
        Assert.Equal(1, pressed);
    }

    [Fact]
    public void ProcessKey_RightWinAutoRepeat_RaisesPressedOnlyOnce()
    {
        var hook = new PushToTalkHook();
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
        var hook = new PushToTalkHook();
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
    }

    [Fact]
    public void ProcessKey_FullHoldCycle_RepeatsCleanly()
    {
        var hook = new PushToTalkHook();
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
        var hook = new PushToTalkHook();
        var released = 0;
        hook.PttReleased += (_, _) => released++;

        bool swallowed = hook.ProcessKey(WM_KEYUP, VK_RWIN);

        Assert.True(swallowed);
        Assert.Equal(0, released);
    }

    [Theory]
    [InlineData(WM_SYSKEYDOWN)]
    [InlineData(WM_SYSKEYUP)]
    public void ProcessKey_SystemKeyMessages_AreHandled(int message)
    {
        var hook = new PushToTalkHook();

        bool swallowed = hook.ProcessKey(message, VK_RWIN);

        Assert.True(swallowed);
    }

    [Theory]
    [InlineData(WM_KEYDOWN)]
    [InlineData(WM_KEYUP)]
    public void ProcessKey_OtherKey_IsIgnoredAndNotSwallowed(int message)
    {
        var hook = new PushToTalkHook();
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
        var hook = new PushToTalkHook(VK_A);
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
}
