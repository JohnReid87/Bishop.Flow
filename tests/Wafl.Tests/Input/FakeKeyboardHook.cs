using System.ComponentModel;
using Wafl.Input;

namespace Wafl.Tests.Input;

/// <summary>A fake native hook that records install/uninstall/chain calls and returns canned
/// handles, so the install/dispose/callback paths run without touching the real keyboard hook.</summary>
internal sealed class FakeKeyboardHook : IKeyboardHook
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
