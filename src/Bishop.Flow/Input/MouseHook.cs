using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Bishop.Flow.Input;

/// <summary>
/// The native callback signature for a <c>WH_MOUSE_LL</c> hook. Lifted to namespace scope (rather than
/// nested in <see cref="MousePushToTalkHook"/>) so the hook seam can name it. Mirrors
/// <see cref="LowLevelKeyboardProc"/>.
/// </summary>
internal delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

/// <summary>
/// Abstracts the three Win32 calls a low-level mouse hook needs — install, uninstall and chain-to-next.
/// The mouse counterpart to <see cref="IKeyboardHook"/>, split behind an interface so
/// <see cref="MousePushToTalkHook"/>'s install/dispose/callback paths can be unit-tested with a fake
/// instead of touching the real mouse subsystem.
/// </summary>
internal interface IMouseHook
{
    /// <summary>Installs the hook and returns its handle. Throws <see cref="Win32Exception"/> on
    /// failure.</summary>
    IntPtr Install(LowLevelMouseProc proc);

    /// <summary>Removes a previously installed hook.</summary>
    void Uninstall(IntPtr handle);

    /// <summary>Passes the event on to the next hook in the chain.</summary>
    IntPtr CallNext(IntPtr handle, int nCode, IntPtr wParam, IntPtr lParam);
}

/// <summary>
/// The production <see cref="IMouseHook"/>, wrapping the <c>user32</c>/<c>kernel32</c> P/Invokes for a
/// global <c>WH_MOUSE_LL</c> hook. Mirrors <see cref="Win32KeyboardHook"/>.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class Win32MouseHook : IMouseHook
{
    private const int WH_MOUSE_LL = 14;

    public IntPtr Install(LowLevelMouseProc proc)
    {
        using Process process = Process.GetCurrentProcess();
        using ProcessModule module = process.MainModule!;
        IntPtr handle = SetWindowsHookEx(WH_MOUSE_LL, proc, GetModuleHandle(module.ModuleName), 0);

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
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);
}
