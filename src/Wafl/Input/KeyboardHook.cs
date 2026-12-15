using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Wafl.Input;

/// <summary>
/// The native callback signature for a <c>WH_KEYBOARD_LL</c> hook. Lifted to namespace scope (rather
/// than nested in <see cref="PushToTalkHook"/>) so the hook seam can name it.
/// </summary>
internal delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

/// <summary>
/// The fields a push-to-talk hook reads from a <c>KBDLLHOOKSTRUCT</c>: the key, and whether this app
/// synthesised the event. Shared by every hook that watches the keyboard.
/// </summary>
internal readonly record struct KeyboardHookEvent(int VkCode, bool IsSelfInjected)
{
    // KBDLLHOOKSTRUCT.flags bit set when the event was synthesised (e.g. our own SendInput releases)
    // rather than typed on a physical keyboard. Set for both our own and foreign injected input, so on
    // its own it can't tell the two apart — the dwExtraInfo signature below does.
    private const int LLKHF_INJECTED = 0x10;

    // Byte offset of the flags field in KBDLLHOOKSTRUCT: vkCode (4) + scanCode (4) = 8.
    private const int FlagsOffset = 8;

    // Byte offset of the dwExtraInfo field in KBDLLHOOKSTRUCT (x64): vkCode (4) + scanCode (4) +
    // flags (4) + time (4) = 16. Carries the app's signature on our own SendInput events (see
    // KeyboardInput.InjectedEventSignature) and zero on foreign injected input.
    private const int ExtraInfoOffset = 16;

    /// <summary>
    /// Reads the hook struct at <paramref name="lParam"/>. vkCode is its first field. Self-injected
    /// means injected AND carrying our signature; foreign injected input (unsigned) counts as typed.
    /// </summary>
    public static KeyboardHookEvent Read(IntPtr lParam)
    {
        int vkCode = Marshal.ReadInt32(lParam);
        bool isInjected = (Marshal.ReadInt32(lParam, FlagsOffset) & LLKHF_INJECTED) != 0;
        IntPtr extraInfo = Marshal.ReadIntPtr(lParam, ExtraInfoOffset);
        return new KeyboardHookEvent(vkCode, isInjected && extraInfo == KeyboardInput.InjectedEventSignature);
    }
}

/// <summary>
/// Abstracts the three Win32 calls a low-level keyboard hook needs — install, uninstall and
/// chain-to-next. Split behind an interface so <see cref="PushToTalkHook"/>'s install/dispose/callback
/// paths can be unit-tested with a fake instead of touching the real keyboard subsystem.
/// </summary>
internal interface IKeyboardHook
{
    /// <summary>Installs the hook and returns its handle. Throws <see cref="Win32Exception"/> on
    /// failure.</summary>
    IntPtr Install(LowLevelKeyboardProc proc);

    /// <summary>Removes a previously installed hook.</summary>
    void Uninstall(IntPtr handle);

    /// <summary>Passes the event on to the next hook in the chain.</summary>
    IntPtr CallNext(IntPtr handle, int nCode, IntPtr wParam, IntPtr lParam);
}

/// <summary>
/// The production <see cref="IKeyboardHook"/>, wrapping the <c>user32</c>/<c>kernel32</c> P/Invokes for
/// a global <c>WH_KEYBOARD_LL</c> hook.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class Win32KeyboardHook : IKeyboardHook
{
    private const int WH_KEYBOARD_LL = 13;

    public IntPtr Install(LowLevelKeyboardProc proc)
    {
        using Process process = Process.GetCurrentProcess();
        using ProcessModule module = process.MainModule!;
        IntPtr handle = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(module.ModuleName), 0);

        if (handle == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        return handle;
    }

    public void Uninstall(IntPtr handle) => UnhookWindowsHookEx(handle);

    public IntPtr CallNext(IntPtr handle, int nCode, IntPtr wParam, IntPtr lParam) =>
        CallNextHookEx(handle, nCode, wParam, lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);
}
