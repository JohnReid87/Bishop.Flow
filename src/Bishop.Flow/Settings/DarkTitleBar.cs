using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Bishop.Flow.Settings;

/// <summary>
/// Switches a window's native title bar to dark mode via DWM. WPF themes the window's own content
/// but not the OS-drawn caption, so without this the title bar stays light against the dark body.
/// </summary>
// A thin DWM P/Invoke against a live HWND — no extractable pure logic, and exercising it means
// driving a real window. Excluded from coverage like the other window-bound bootstrap code.
[ExcludeFromCodeCoverage]
internal static class DarkTitleBar
{
    // DWMWA_USE_IMMERSIVE_DARK_MODE — attribute 20 on Windows 10 2004+ / 11, 19 on the 1809–1909
    // builds. Try the current value first and fall back for the older numbering.
    private const int UseImmersiveDarkMode = 20;
    private const int UseImmersiveDarkModeBefore20H1 = 19;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    public static void Apply(Window window)
    {
        nint hwnd = new WindowInteropHelper(window).EnsureHandle();
        int enabled = 1;
        if (DwmSetWindowAttribute(hwnd, UseImmersiveDarkMode, ref enabled, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(hwnd, UseImmersiveDarkModeBefore20H1, ref enabled, sizeof(int));
        }
    }
}
