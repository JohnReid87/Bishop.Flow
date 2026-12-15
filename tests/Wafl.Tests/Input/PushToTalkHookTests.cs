using System.ComponentModel;
using System.Runtime.InteropServices;
using Wafl.Input;

namespace Wafl.Tests.Input;

public class PushToTalkHookTests
{
    private const int HC_ACTION = 0;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int VK_RWIN = 0x5C;
    private const int VK_MENU = 0x12; // Alt — a non-Windows PTT binding
    private const int VK_A = 0x41;
    private const int VK_ESCAPE = 0x1B;
    private const int LLKHF_INJECTED = 0x10;

    /// <summary>Records the keys passed to <see cref="IKeyReleaser.Release"/> so tests can assert the
    /// hook's defensive Win-key release without touching the host's real keyboard state.</summary>
    private sealed class RecordingKeyReleaser : IKeyReleaser
    {
        public List<IReadOnlyList<ushort>> Releases { get; } = [];

        public void Release(IReadOnlyList<ushort> virtualKeys) => Releases.Add([.. virtualKeys]);
    }

    private static PushToTalkHook CreateHook(RecordingKeyReleaser releaser, int pttKey = VK_RWIN) =>
        new(pttKey, releaser);

    /// <summary>Allocates a full unmanaged KBDLLHOOKSTRUCT-shaped buffer (vkCode, scanCode, flags,
    /// time, dwExtraInfo) and runs <paramref name="body"/> with its pointer, freeing it afterwards.
    /// The buffer must span through dwExtraInfo (offset 16, x64) because the hook reads that field to
    /// tell self-injected input from foreign.</summary>
    private static void WithHookStruct(int vkCode, int flags, Action<IntPtr> body, IntPtr? extraInfo = null)
    {
        // vkCode (4) + scanCode (4) + flags (4) + time (4) + dwExtraInfo (8) = 24 bytes on x64.
        IntPtr lParam = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.WriteInt32(lParam, 0, vkCode);            // vkCode
            Marshal.WriteInt32(lParam, 4, 0);                 // scanCode
            Marshal.WriteInt32(lParam, 8, flags);             // flags (LLKHF_INJECTED lives here)
            Marshal.WriteInt32(lParam, 12, 0);                // time
            Marshal.WriteIntPtr(lParam, 16, extraInfo ?? IntPtr.Zero); // dwExtraInfo (self-injected signature)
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

        swallowed.Should().BeTrue();
        pressed.Should().Be(1);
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

        pressed.Should().Be(1);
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

        downSwallowed.Should().BeTrue();
        upSwallowed.Should().BeTrue();
        pressed.Should().Be(1);
        released.Should().Be(1);
        // The release fires the defensive clear of the configured PTT key exactly once.
        IReadOnlyList<ushort> release = Assert.Single(releaser.Releases);
        release.Should().Equal((ushort)VK_RWIN);
    }

    [Fact]
    public void ProcessKey_NonWindowsPttKey_Release_ClearsThatKey()
    {
        // A non-Windows PTT binding (Alt) is the only key a hook timeout could leak, so the defensive
        // release on PTT-up must clear that configured key rather than the Windows keys.
        var releaser = new RecordingKeyReleaser();
        var hook = CreateHook(releaser, VK_MENU);

        hook.ProcessKey(WM_KEYDOWN, VK_MENU);
        hook.ProcessKey(WM_KEYUP, VK_MENU);

        IReadOnlyList<ushort> release = Assert.Single(releaser.Releases);
        release.Should().Equal((ushort)VK_MENU);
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

        pressed.Should().Be(2);
        released.Should().Be(2);
    }

    [Fact]
    public void ProcessKey_UpWithoutPriorDown_DoesNotRaiseReleased()
    {
        var releaser = new RecordingKeyReleaser();
        var hook = CreateHook(releaser);
        var released = 0;
        hook.PttReleased += (_, _) => released++;

        bool swallowed = hook.ProcessKey(WM_KEYUP, VK_RWIN);

        swallowed.Should().BeTrue();
        released.Should().Be(0);
        // No prior press means nothing was held, so no defensive release fires either.
        releaser.Releases.Should().BeEmpty();
    }

    [Theory]
    [InlineData(WM_SYSKEYDOWN)]
    [InlineData(WM_SYSKEYUP)]
    public void ProcessKey_SystemKeyMessages_AreHandled(int message)
    {
        var hook = CreateHook(new RecordingKeyReleaser());

        bool swallowed = hook.ProcessKey(message, VK_RWIN);

        swallowed.Should().BeTrue();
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

        swallowed.Should().BeFalse();
        pressed.Should().Be(0);
        released.Should().Be(0);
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

        aSwallowed.Should().BeTrue();
        rwinSwallowed.Should().BeFalse();
        pressed.Should().Be(1);
    }

    [Theory]
    [InlineData(WM_KEYDOWN)]
    [InlineData(WM_KEYUP)]
    [InlineData(WM_SYSKEYDOWN)]
    [InlineData(WM_SYSKEYUP)]
    public void ProcessKey_SelfInjectedPttKey_PassesThroughWithoutSwallowingOrRaising(int message)
    {
        var releaser = new RecordingKeyReleaser();
        var hook = CreateHook(releaser);
        var pressed = 0;
        var released = 0;
        hook.PttPressed += (_, _) => pressed++;
        hook.PttReleased += (_, _) => released++;

        // The app's own injected event on the PTT key (our SendInput release) must reach the OS, so it
        // is never swallowed and drives no PTT state.
        bool swallowed = hook.ProcessKey(message, VK_RWIN, isSelfInjected: true);

        swallowed.Should().BeFalse();
        pressed.Should().Be(0);
        released.Should().Be(0);
        releaser.Releases.Should().BeEmpty();
    }

    [Fact]
    public void ProcessKey_SelfInjectedUp_DoesNotEndAHeldPress()
    {
        var releaser = new RecordingKeyReleaser();
        var hook = CreateHook(releaser);
        var released = 0;
        hook.PttReleased += (_, _) => released++;

        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        // The app's own injected up passes through and leaves the physical hold intact...
        bool injectedUpSwallowed = hook.ProcessKey(WM_KEYUP, VK_RWIN, isSelfInjected: true);
        // ...so the genuine physical up still raises Released exactly once.
        bool physicalUpSwallowed = hook.ProcessKey(WM_KEYUP, VK_RWIN);

        injectedUpSwallowed.Should().BeFalse();
        physicalUpSwallowed.Should().BeTrue();
        released.Should().Be(1);
        releaser.Releases.Should().ContainSingle();
    }

    [Fact]
    public void DefaultConstructor_BuildsHookWithRealCollaborators()
    {
        // Exercises the public ctor's wiring of the real KeyReleaser + Win32 hook; disposing without
        // installing must not touch the native hook (handle stays zero) so this is host-safe.
        using var hook = new PushToTalkHook();

        // A non-PTT key still flows through ProcessKey unswallowed, proving the instance is usable.
        hook.ProcessKey(WM_KEYDOWN, VK_A).Should().BeFalse();
    }

    [Fact]
    public void Install_StoresHandleFromHook_AndIsIdempotent()
    {
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, new RecordingKeyReleaser(), hookSeam);

        hook.Install();
        hook.Install();

        // The second call sees a non-zero handle and returns early, so the seam installs exactly once.
        hookSeam.InstallCount.Should().Be(1);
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
            result.Should().Be((IntPtr)1);
            pressed.Should().Be(1);
            hookSeam.CallNextCount.Should().Be(0);
        });
    }

    [Fact]
    public void HookCallback_ActionSelfInjectedPttKey_ChainsToNextHook()
    {
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, new RecordingKeyReleaser(), hookSeam);
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        // Injected AND carrying the app's signature = the app's own auto-release. It must reach the OS,
        // so it falls through to CallNext and raises no PTT state.
        WithHookStruct(VK_RWIN, flags: LLKHF_INJECTED, lParam =>
        {
            IntPtr result = hook.HookCallback(HC_ACTION, (IntPtr)WM_KEYDOWN, lParam);

            result.Should().Be(hookSeam.CallNextResult);
            hookSeam.CallNextCount.Should().Be(1);
            pressed.Should().Be(0);
        }, extraInfo: KeyboardInput.InjectedEventSignature);
    }

    [Fact]
    public void HookCallback_ActionForeignInjectedPttKey_SwallowsAndRaisesPressed()
    {
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, new RecordingKeyReleaser(), hookSeam);
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        // Injected but WITHOUT the app's signature = foreign input (e.g. a firmware-remapped mouse
        // button mapped to Win). It is treated as a real press: swallowed and never chained.
        WithHookStruct(VK_RWIN, flags: LLKHF_INJECTED, lParam =>
        {
            IntPtr result = hook.HookCallback(HC_ACTION, (IntPtr)WM_KEYDOWN, lParam);

            result.Should().Be((IntPtr)1);
            pressed.Should().Be(1);
            hookSeam.CallNextCount.Should().Be(0);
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

            result.Should().Be(hookSeam.CallNextResult);
            hookSeam.CallNextCount.Should().Be(1);
            pressed.Should().Be(0);
        });
    }

    [Fact]
    public void Dispose_AfterInstall_ReleasesPttKeyAndUninstalls()
    {
        var releaser = new RecordingKeyReleaser();
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, releaser, hookSeam);
        hook.Install();

        hook.Dispose();

        IReadOnlyList<ushort> release = Assert.Single(releaser.Releases);
        release.Should().Equal((ushort)VK_RWIN);
        hookSeam.UninstallCount.Should().Be(1);
        hookSeam.LastUninstalled.Should().Be(hookSeam.HandleToReturn);
    }

    [Fact]
    public void Dispose_WithoutInstall_ReleasesPttKeyButDoesNotUninstall()
    {
        var releaser = new RecordingKeyReleaser();
        var hookSeam = new FakeKeyboardHook();
        var hook = new PushToTalkHook(VK_RWIN, releaser, hookSeam);

        hook.Dispose();

        releaser.Releases.Should().ContainSingle();
        hookSeam.UninstallCount.Should().Be(0);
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

        releaser.Releases.Should().ContainSingle();
        hookSeam.UninstallCount.Should().Be(1);
    }

    [Theory]
    [InlineData(WM_KEYDOWN)]
    [InlineData(WM_SYSKEYDOWN)]
    public void ProcessKey_OtherKeyDown_RaisesOtherInputAndPassesThrough(int message)
    {
        var hook = CreateHook(new RecordingKeyReleaser());
        int otherInput = 0;
        hook.OtherInput += (_, _) => otherInput++;

        bool swallowed = hook.ProcessKey(message, VK_A);

        swallowed.Should().BeFalse();
        otherInput.Should().Be(1);
    }

    [Fact]
    public void ProcessKey_OtherKeyUp_DoesNotRaiseOtherInput()
    {
        var hook = CreateHook(new RecordingKeyReleaser());
        int otherInput = 0;
        hook.OtherInput += (_, _) => otherInput++;

        hook.ProcessKey(WM_KEYUP, VK_A);

        otherInput.Should().Be(0);
    }

    [Fact]
    public void ProcessKey_SelfInjectedKeyDown_DoesNotRaiseOtherInput()
    {
        var hook = CreateHook(new RecordingKeyReleaser());
        int otherInput = 0;
        hook.OtherInput += (_, _) => otherInput++;

        // The app's own Ctrl+V and typed transcript must not break the continuation they create.
        hook.ProcessKey(WM_KEYDOWN, VK_A, isSelfInjected: true);

        otherInput.Should().Be(0);
    }

    [Fact]
    public void ProcessKey_PttKeyDownAndUp_DoesNotRaiseOtherInput()
    {
        var hook = CreateHook(new RecordingKeyReleaser());
        int otherInput = 0;
        hook.OtherInput += (_, _) => otherInput++;

        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        hook.ProcessKey(WM_KEYUP, VK_RWIN);

        otherInput.Should().Be(0);
    }

    [Fact]
    public void ProcessKey_EscWhilePttHeld_RaisesCancelledAndSwallowsTheWholePress()
    {
        var hook = CreateHook(new RecordingKeyReleaser());
        int cancelled = 0;
        int otherInput = 0;
        hook.PttCancelled += (_, _) => cancelled++;
        hook.OtherInput += (_, _) => otherInput++;
        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);

        bool downSwallowed = hook.ProcessKey(WM_KEYDOWN, VK_ESCAPE);
        bool repeatSwallowed = hook.ProcessKey(WM_KEYDOWN, VK_ESCAPE);
        bool upSwallowed = hook.ProcessKey(WM_KEYUP, VK_ESCAPE);

        (downSwallowed, repeatSwallowed, upSwallowed).Should().Be((true, true, true));
        cancelled.Should().Be(1);
        otherInput.Should().Be(0); // the app never saw the Esc, so the caret didn't move
    }

    [Fact]
    public void ProcessKey_EscWithoutPttHeld_PassesThroughAsOtherInput()
    {
        var hook = CreateHook(new RecordingKeyReleaser());
        int cancelled = 0;
        int otherInput = 0;
        hook.PttCancelled += (_, _) => cancelled++;
        hook.OtherInput += (_, _) => otherInput++;

        hook.ProcessKey(WM_KEYDOWN, VK_ESCAPE).Should().BeFalse();
        hook.ProcessKey(WM_KEYUP, VK_ESCAPE).Should().BeFalse();

        cancelled.Should().Be(0);
        otherInput.Should().Be(1);
    }

    [Fact]
    public void ProcessKey_PttReleaseAfterCancel_StillRaisesReleased()
    {
        var hook = CreateHook(new RecordingKeyReleaser());
        int released = 0;
        hook.PttReleased += (_, _) => released++;
        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        hook.ProcessKey(WM_KEYDOWN, VK_ESCAPE);

        hook.ProcessKey(WM_KEYUP, VK_RWIN);

        released.Should().Be(1);
    }
}
