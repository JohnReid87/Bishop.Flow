using System.ComponentModel;
using System.Runtime.InteropServices;
using Bishop.Flow.Input;

namespace Bishop.Flow.Tests.Input;

public class PushToTalkHookTests
{
    private const int HC_ACTION = 0;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int VK_RWIN = 0x5C;
    private const int VK_A = 0x41;
    private const int LLKHF_INJECTED = 0x10;

    /// <summary>Records the keys passed to <see cref="IKeyReleaser.Release"/> so tests can assert the
    /// hook's defensive Win-key release without touching the host's real keyboard state.</summary>
    private sealed class RecordingKeyReleaser : IKeyReleaser
    {
        public List<IReadOnlyList<ushort>> Releases { get; } = [];

        public void Release(IReadOnlyList<ushort> virtualKeys) => Releases.Add([.. virtualKeys]);
    }

    /// <summary>A fake native hook that records install/uninstall/chain calls and returns canned
    /// handles, so the install/dispose/callback paths run without touching the real keyboard hook.</summary>
    private sealed class FakeKeyboardHook : IKeyboardHook
    {
        public IntPtr HandleToReturn { get; init; } = (IntPtr)0x1234;
        public bool ThrowOnInstall { get; init; }
        public IntPtr CallNextResult { get; init; } = (IntPtr)0x99;

        public int InstallCount { get; private set; }
        public int UninstallCount { get; private set; }
        public int CallNextCount { get; private set; }
        public IntPtr LastUninstalled { get; private set; }

        public IntPtr Install(LowLevelKeyboardProc proc)
        {
            InstallCount++;
            if (ThrowOnInstall)
            {
                throw new Win32Exception(5);
            }

            return HandleToReturn;
        }

        public void Uninstall(IntPtr handle)
        {
            UninstallCount++;
            LastUninstalled = handle;
        }

        public IntPtr CallNext(IntPtr handle, int nCode, IntPtr wParam, IntPtr lParam)
        {
            CallNextCount++;
            return CallNextResult;
        }
    }

    private static PushToTalkHook CreateHook(RecordingKeyReleaser releaser, int pttKey = VK_RWIN) =>
        new(pttKey, releaser);

    /// <summary>Allocates an unmanaged KBDLLHOOKSTRUCT-shaped buffer (vkCode, scanCode, flags) and runs
    /// <paramref name="body"/> with its pointer, freeing it afterwards.</summary>
    private static void WithHookStruct(int vkCode, int flags, Action<IntPtr> body)
    {
        IntPtr lParam = Marshal.AllocHGlobal(12);
        try
        {
            Marshal.WriteInt32(lParam, 0, vkCode);  // vkCode
            Marshal.WriteInt32(lParam, 4, 0);       // scanCode
            Marshal.WriteInt32(lParam, 8, flags);   // flags (LLKHF_INJECTED lives here)
            body(lParam);
        }
        finally
        {
            Marshal.FreeHGlobal(lParam);
        }
    }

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

    [Fact]
    public void DefaultConstructor_BuildsHookWithRealCollaborators()
    {
        // Exercises the public ctor's wiring of the real KeyReleaser + Win32 hook; disposing without
        // installing must not touch the native hook (handle stays zero) so this is host-safe.
        using var hook = new PushToTalkHook();

        // A non-PTT key still flows through ProcessKey unswallowed, proving the instance is usable.
        Assert.False(hook.ProcessKey(WM_KEYDOWN, VK_A));
    }

    [Fact]
    public void Install_StoresHandleFromHook_AndIsIdempotent()
    {
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, new RecordingKeyReleaser(), hookSeam);

        hook.Install();
        hook.Install();

        // The second call sees a non-zero handle and returns early, so the seam installs exactly once.
        Assert.Equal(1, hookSeam.InstallCount);
    }

    [Fact]
    public void Install_WhenSeamThrows_PropagatesWin32Exception()
    {
        var hookSeam = new FakeKeyboardHook { ThrowOnInstall = true };
        var hook = new PushToTalkHook(VK_RWIN, new RecordingKeyReleaser(), hookSeam);

        Assert.Throws<Win32Exception>(hook.Install);
    }

    [Fact]
    public void HookCallback_ActionPttKeyDown_SwallowsAndRaisesPressed()
    {
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, new RecordingKeyReleaser(), hookSeam);
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        WithHookStruct(VK_RWIN, flags: 0, lParam =>
        {
            IntPtr result = hook.HookCallback(HC_ACTION, (IntPtr)WM_KEYDOWN, lParam);

            // Swallowed (returns 1) and never chained to the next hook.
            Assert.Equal((IntPtr)1, result);
            Assert.Equal(1, pressed);
            Assert.Equal(0, hookSeam.CallNextCount);
        });
    }

    [Fact]
    public void HookCallback_ActionInjectedPttKey_ChainsToNextHook()
    {
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, new RecordingKeyReleaser(), hookSeam);
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        WithHookStruct(VK_RWIN, flags: LLKHF_INJECTED, lParam =>
        {
            IntPtr result = hook.HookCallback(HC_ACTION, (IntPtr)WM_KEYDOWN, lParam);

            // Injected events are not swallowed: they fall through to CallNext and raise no PTT state.
            Assert.Equal(hookSeam.CallNextResult, result);
            Assert.Equal(1, hookSeam.CallNextCount);
            Assert.Equal(0, pressed);
        });
    }

    [Fact]
    public void HookCallback_NonActionCode_ChainsWithoutProcessing()
    {
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, new RecordingKeyReleaser(), hookSeam);
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        WithHookStruct(VK_RWIN, flags: 0, lParam =>
        {
            // nCode < HC_ACTION means "must not process" — the event is passed straight on.
            IntPtr result = hook.HookCallback(-1, (IntPtr)WM_KEYDOWN, lParam);

            Assert.Equal(hookSeam.CallNextResult, result);
            Assert.Equal(1, hookSeam.CallNextCount);
            Assert.Equal(0, pressed);
        });
    }

    [Fact]
    public void Dispose_AfterInstall_ReleasesWinKeysAndUninstalls()
    {
        var releaser = new RecordingKeyReleaser();
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, releaser, hookSeam);
        hook.Install();

        hook.Dispose();

        IReadOnlyList<ushort> release = Assert.Single(releaser.Releases);
        Assert.Equal(KeyReleaser.WinKeys, release);
        Assert.Equal(1, hookSeam.UninstallCount);
        Assert.Equal(hookSeam.HandleToReturn, hookSeam.LastUninstalled);
    }

    [Fact]
    public void Dispose_WithoutInstall_ReleasesWinKeysButDoesNotUninstall()
    {
        var releaser = new RecordingKeyReleaser();
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, releaser, hookSeam);

        hook.Dispose();

        Assert.Single(releaser.Releases);
        Assert.Equal(0, hookSeam.UninstallCount);
    }

    [Fact]
    public void Dispose_CalledTwice_RunsCleanupOnce()
    {
        var releaser = new RecordingKeyReleaser();
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, releaser, hookSeam);
        hook.Install();

        hook.Dispose();
        hook.Dispose();

        Assert.Single(releaser.Releases);
        Assert.Equal(1, hookSeam.UninstallCount);
    }
}
