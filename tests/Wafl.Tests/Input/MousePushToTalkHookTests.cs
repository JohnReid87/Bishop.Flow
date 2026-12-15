using System.ComponentModel;
using System.Runtime.InteropServices;
using Wafl.Input;

namespace Wafl.Tests.Input;

public class MousePushToTalkHookTests
{
    private const int HC_ACTION = 0;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_A = 0x41;

    // The XBUTTON discriminator lives in the high word of mouseData: 1 = MB4 (XButton1), 2 = MB5.
    private const int Mb4MouseData = 0x0001 << 16;
    private const int Mb5MouseData = 0x0002 << 16;

    /// <summary>A fake native hook that records install/uninstall/chain calls and returns canned handles,
    /// so the install/dispose/callback paths run without touching the real mouse hook.</summary>
    private sealed class FakeMouseHook : IMouseHook
    {
        public IntPtr HandleToReturn { get; init; } = (IntPtr)0x1234;
        public bool ThrowOnInstall { get; init; }
        public IntPtr CallNextResult { get; init; } = (IntPtr)0x99;

        public int InstallCount { get; private set; }
        public int UninstallCount { get; private set; }
        public int CallNextCount { get; private set; }
        public IntPtr LastUninstalled { get; private set; }

        public IntPtr Install(LowLevelMouseProc proc)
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

    private static MousePushToTalkHook CreateHook(PttMouseButton? button = null) =>
        new(button ?? PttMouseButton.XButton1);

    /// <summary>Allocates a MSLLHOOKSTRUCT-shaped buffer and runs <paramref name="body"/> with its
    /// pointer, freeing it afterwards. Only the mouseData field (offset 8 on x64) is read by the hook,
    /// but the buffer spans the full struct so the read never runs off the end.</summary>
    private static void WithHookStruct(int mouseData, Action<IntPtr> body)
    {
        // pt.x (4) + pt.y (4) + mouseData (4) + flags (4) + time (4) + padding (4) + dwExtraInfo (8) = 32.
        IntPtr lParam = Marshal.AllocHGlobal(32);
        try
        {
            Marshal.WriteInt32(lParam, 0, 0);          // pt.x
            Marshal.WriteInt32(lParam, 4, 0);          // pt.y
            Marshal.WriteInt32(lParam, 8, mouseData);  // mouseData (XBUTTON discriminator in high word)
            Marshal.WriteInt32(lParam, 12, 0);         // flags
            Marshal.WriteInt32(lParam, 16, 0);         // time
            Marshal.WriteIntPtr(lParam, 24, IntPtr.Zero); // dwExtraInfo
            body(lParam);
        }
        finally
        {
            Marshal.FreeHGlobal(lParam);
        }
    }

    [Fact]
    public void ProcessMouse_ButtonDown_RaisesPressedAndSwallows()
    {
        var hook = CreateHook();
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        bool swallowed = hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);

        swallowed.Should().BeTrue();
        pressed.Should().Be(1);
    }

    [Fact]
    public void ProcessMouse_RepeatDown_RaisesPressedOnlyOnce()
    {
        var hook = CreateHook();
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);
        hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);
        hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);

        pressed.Should().Be(1);
    }

    [Fact]
    public void ProcessMouse_DownThenUp_RaisesPressedThenReleasedOnce()
    {
        var hook = CreateHook();
        var pressed = 0;
        var released = 0;
        hook.PttPressed += (_, _) => pressed++;
        hook.PttReleased += (_, _) => released++;

        bool downSwallowed = hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);
        bool upSwallowed = hook.ProcessMouse(WM_XBUTTONUP, Mb4MouseData);

        downSwallowed.Should().BeTrue();
        upSwallowed.Should().BeTrue();
        pressed.Should().Be(1);
        released.Should().Be(1);
    }

    [Fact]
    public void ProcessMouse_FullHoldCycle_RepeatsCleanly()
    {
        var hook = CreateHook();
        var pressed = 0;
        var released = 0;
        hook.PttPressed += (_, _) => pressed++;
        hook.PttReleased += (_, _) => released++;

        hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);
        hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);
        hook.ProcessMouse(WM_XBUTTONUP, Mb4MouseData);
        hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);
        hook.ProcessMouse(WM_XBUTTONUP, Mb4MouseData);

        pressed.Should().Be(2);
        released.Should().Be(2);
    }

    [Fact]
    public void ProcessMouse_UpWithoutPriorDown_DoesNotRaiseReleased()
    {
        var hook = CreateHook();
        var released = 0;
        hook.PttReleased += (_, _) => released++;

        bool swallowed = hook.ProcessMouse(WM_XBUTTONUP, Mb4MouseData);

        swallowed.Should().BeTrue();
        released.Should().Be(0);
    }

    [Theory]
    [InlineData(WM_LBUTTONDOWN)]
    [InlineData(0x0200)] // WM_MOUSEMOVE
    public void ProcessMouse_OtherMessage_IsIgnoredAndNotSwallowed(int message)
    {
        var hook = CreateHook();
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        bool swallowed = hook.ProcessMouse(message, Mb4MouseData);

        swallowed.Should().BeFalse();
        pressed.Should().Be(0);
    }

    [Fact]
    public void ProcessMouse_OtherThumbButton_PassesThroughUntouched()
    {
        var hook = CreateHook(PttMouseButton.XButton1);
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        // MB5 shares the WM_XBUTTON* messages; binding MB4 must leave MB5 working normally.
        bool swallowed = hook.ProcessMouse(WM_XBUTTONDOWN, Mb5MouseData);

        swallowed.Should().BeFalse();
        pressed.Should().Be(0);
    }

    [Fact]
    public void ProcessMouse_ConfiguredButton_BindsToThatButtonAndIgnoresTheDefault()
    {
        var hook = CreateHook(PttMouseButton.XButton2);
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        // The configured button (MB5) drives PTT and is swallowed...
        bool mb5Swallowed = hook.ProcessMouse(WM_XBUTTONDOWN, Mb5MouseData);
        // ...while the default (MB4) passes through untouched.
        bool mb4Swallowed = hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);

        mb5Swallowed.Should().BeTrue();
        mb4Swallowed.Should().BeFalse();
        pressed.Should().Be(1);
    }

    [Fact]
    public void DefaultConstructor_BuildsHookWithRealCollaborators()
    {
        // Exercises the public ctor's wiring of the real Win32 hook; disposing without installing must
        // not touch the native hook (handle stays zero) so this is host-safe.
        using var hook = new MousePushToTalkHook(PttMouseButton.XButton1);

        // A non-PTT message still flows through ProcessMouse unswallowed, proving the instance is usable.
        hook.ProcessMouse(WM_LBUTTONDOWN, 0).Should().BeFalse();
    }

    [Fact]
    public void Install_StoresHandleFromHook_AndIsIdempotent()
    {
        var hookSeam = new FakeMouseHook();
        var hook = new MousePushToTalkHook(PttMouseButton.XButton1, hookSeam, new FakeKeyboardHook());

        hook.Install();
        hook.Install();

        // The second call sees a non-zero handle and returns early, so the seam installs exactly once.
        hookSeam.InstallCount.Should().Be(1);
    }

    [Fact]
    public void Install_WhenSeamThrows_PropagatesWin32Exception()
    {
        var hookSeam = new FakeMouseHook { ThrowOnInstall = true };
        var hook = new MousePushToTalkHook(PttMouseButton.XButton1, hookSeam, new FakeKeyboardHook());

        Assert.Throws<Win32Exception>(hook.Install);
    }

    [Fact]
    public void HookCallback_ActionButtonDown_SwallowsAndRaisesPressed()
    {
        var hookSeam = new FakeMouseHook();
        var hook = new MousePushToTalkHook(PttMouseButton.XButton1, hookSeam, new FakeKeyboardHook());
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        WithHookStruct(Mb4MouseData, lParam =>
        {
            IntPtr result = hook.HookCallback(HC_ACTION, (IntPtr)WM_XBUTTONDOWN, lParam);

            // Swallowed (returns 1) and never chained to the next hook.
            result.Should().Be((IntPtr)1);
            pressed.Should().Be(1);
            hookSeam.CallNextCount.Should().Be(0);
        });
    }

    [Fact]
    public void HookCallback_ActionOtherThumbButton_ChainsToNextHook()
    {
        var hookSeam = new FakeMouseHook();
        var hook = new MousePushToTalkHook(PttMouseButton.XButton1, hookSeam, new FakeKeyboardHook());
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        // MB5's down carries a different discriminator, so it falls through to CallNext un-swallowed.
        WithHookStruct(Mb5MouseData, lParam =>
        {
            IntPtr result = hook.HookCallback(HC_ACTION, (IntPtr)WM_XBUTTONDOWN, lParam);

            result.Should().Be(hookSeam.CallNextResult);
            hookSeam.CallNextCount.Should().Be(1);
            pressed.Should().Be(0);
        });
    }

    [Fact]
    public void HookCallback_NonActionCode_ChainsWithoutProcessing()
    {
        var hookSeam = new FakeMouseHook();
        var hook = new MousePushToTalkHook(PttMouseButton.XButton1, hookSeam, new FakeKeyboardHook());
        var pressed = 0;
        hook.PttPressed += (_, _) => pressed++;

        WithHookStruct(Mb4MouseData, lParam =>
        {
            // nCode < HC_ACTION means "must not process" — the event is passed straight on.
            IntPtr result = hook.HookCallback(-1, (IntPtr)WM_XBUTTONDOWN, lParam);

            result.Should().Be(hookSeam.CallNextResult);
            hookSeam.CallNextCount.Should().Be(1);
            pressed.Should().Be(0);
        });
    }

    [Fact]
    public void Dispose_AfterInstall_Uninstalls()
    {
        var hookSeam = new FakeMouseHook();
        var hook = new MousePushToTalkHook(PttMouseButton.XButton1, hookSeam, new FakeKeyboardHook());
        hook.Install();

        hook.Dispose();

        hookSeam.UninstallCount.Should().Be(1);
        hookSeam.LastUninstalled.Should().Be(hookSeam.HandleToReturn);
    }

    [Fact]
    public void Dispose_WithoutInstall_DoesNotUninstall()
    {
        var hookSeam = new FakeMouseHook();
        var hook = new MousePushToTalkHook(PttMouseButton.XButton1, hookSeam, new FakeKeyboardHook());

        hook.Dispose();

        hookSeam.UninstallCount.Should().Be(0);
    }

    [Fact]
    public void Dispose_CalledTwice_UninstallsOnce()
    {
        var hookSeam = new FakeMouseHook();
        var hook = new MousePushToTalkHook(PttMouseButton.XButton1, hookSeam, new FakeKeyboardHook());
        hook.Install();

        hook.Dispose();
        hook.Dispose();

        hookSeam.UninstallCount.Should().Be(1);
    }

    [Theory]
    [InlineData(WM_LBUTTONDOWN, 0)]
    [InlineData(0x0204, 0)] // WM_RBUTTONDOWN
    [InlineData(0x0207, 0)] // WM_MBUTTONDOWN
    [InlineData(WM_XBUTTONDOWN, Mb5MouseData)] // the other thumb button
    public void ProcessMouse_OtherButtonDown_RaisesOtherInputAndPassesThrough(int message, int mouseData)
    {
        var hook = CreateHook();
        int otherInput = 0;
        hook.OtherInput += (_, _) => otherInput++;

        bool swallowed = hook.ProcessMouse(message, mouseData);

        swallowed.Should().BeFalse();
        otherInput.Should().Be(1);
    }

    [Theory]
    [InlineData(0x0200, 0)] // WM_MOUSEMOVE
    [InlineData(0x020A, 0)] // WM_MOUSEWHEEL
    [InlineData(0x0202, 0)] // WM_LBUTTONUP
    public void ProcessMouse_MoveWheelOrButtonUp_DoesNotRaiseOtherInput(int message, int mouseData)
    {
        var hook = CreateHook();
        int otherInput = 0;
        hook.OtherInput += (_, _) => otherInput++;

        hook.ProcessMouse(message, mouseData);

        otherInput.Should().Be(0);
    }

    [Fact]
    public void ProcessMouse_PttButton_DoesNotRaiseOtherInput()
    {
        var hook = CreateHook();
        int otherInput = 0;
        hook.OtherInput += (_, _) => otherInput++;

        hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);
        hook.ProcessMouse(WM_XBUTTONUP, Mb4MouseData);

        otherInput.Should().Be(0);
    }

    [Fact]
    public void Install_AlsoInstallsTheKeyboardHook_AndDisposeRemovesIt()
    {
        var keyboard = new FakeKeyboardHook();
        var hook = new MousePushToTalkHook(PttMouseButton.XButton1, new FakeMouseHook(), keyboard);

        hook.Install();
        hook.Dispose();

        keyboard.InstallCount.Should().Be(1);
        keyboard.UninstallCount.Should().Be(1);
        keyboard.LastUninstalled.Should().Be(keyboard.HandleToReturn);
    }

    [Fact]
    public void ProcessKey_EscWhileButtonHeld_RaisesCancelledAndSwallows()
    {
        var hook = CreateHook();
        int cancelled = 0;
        hook.PttCancelled += (_, _) => cancelled++;
        hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);

        hook.ProcessKey(WM_KEYDOWN, VK_ESCAPE).Should().BeTrue();
        hook.ProcessKey(WM_KEYUP, VK_ESCAPE).Should().BeTrue();

        cancelled.Should().Be(1);
    }

    [Fact]
    public void ProcessKey_WithoutButtonHeld_PassesEverythingThroughAndRaisesNothing()
    {
        var hook = CreateHook();
        int events = 0;
        hook.PttCancelled += (_, _) => events++;
        hook.OtherInput += (_, _) => events++;

        hook.ProcessKey(WM_KEYDOWN, VK_ESCAPE).Should().BeFalse();
        hook.ProcessKey(WM_KEYDOWN, VK_A).Should().BeFalse();

        // With a mouse trigger, typing still doesn't count as other input.
        events.Should().Be(0);
    }

    [Fact]
    public void KeyboardHookCallback_EscWhileButtonHeld_SwallowsWithoutChaining()
    {
        var keyboard = new FakeKeyboardHook();
        var hook = new MousePushToTalkHook(PttMouseButton.XButton1, new FakeMouseHook(), keyboard);
        hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);

        WithKeyboardHookStruct(VK_ESCAPE, lParam =>
        {
            hook.KeyboardHookCallback(HC_ACTION, (IntPtr)WM_KEYDOWN, lParam).Should().Be((IntPtr)1);
        });

        keyboard.CallNextCount.Should().Be(0);
    }

    [Fact]
    public void KeyboardHookCallback_OtherKey_ChainsToNextHook()
    {
        var keyboard = new FakeKeyboardHook();
        var hook = new MousePushToTalkHook(PttMouseButton.XButton1, new FakeMouseHook(), keyboard);
        hook.ProcessMouse(WM_XBUTTONDOWN, Mb4MouseData);

        WithKeyboardHookStruct(VK_A, lParam =>
        {
            hook.KeyboardHookCallback(HC_ACTION, (IntPtr)WM_KEYDOWN, lParam).Should().Be(keyboard.CallNextResult);
        });

        keyboard.CallNextCount.Should().Be(1);
    }

    /// <summary>A zeroed KBDLLHOOKSTRUCT (24 bytes on x64) carrying <paramref name="vkCode"/>.</summary>
    private static void WithKeyboardHookStruct(int vkCode, Action<IntPtr> body)
    {
        IntPtr lParam = Marshal.AllocHGlobal(24);
        try
        {
            for (int offset = 0; offset < 24; offset += 4)
            {
                Marshal.WriteInt32(lParam, offset, 0);
            }

            Marshal.WriteInt32(lParam, vkCode);
            body(lParam);
        }
        finally
        {
            Marshal.FreeHGlobal(lParam);
        }
    }
}
