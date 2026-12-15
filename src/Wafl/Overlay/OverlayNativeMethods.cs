using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows;

namespace Wafl.Overlay;

/// <summary>
/// Win32 interop for the recording-indicator overlay: applying the click-through/no-activate
/// extended styles, reading the cursor position and its monitor's DPI and work area, and parking or
/// topmost-placing the surface. Split out of <see cref="RecordingIndicatorWindow"/> so the window
/// codebehind stays focused on the state-to-motion orchestration and the platform calls live apart.
/// </summary>
[ExcludeFromCodeCoverage]
internal static class OverlayNativeMethods
{
    /// <summary>
    /// Adds <c>WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT</c> to the window so it never
    /// activates, steals focus, or intercepts clicks — focus theft would break the SendInput paste.
    /// </summary>
    public static void ApplyClickThroughStyles(IntPtr hwnd)
    {
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    /// <summary>
    /// Reads the current cursor position. Returns <c>false</c> (leaving the outputs zeroed) when the
    /// platform call fails, so callers can skip a reposition rather than jump the dot to the origin.
    /// </summary>
    public static bool TryGetCursorPosition(out int x, out int y)
    {
        if (GetCursorPos(out POINT cursor))
        {
            x = cursor.X;
            y = cursor.Y;
            return true;
        }

        x = 0;
        y = 0;
        return false;
    }

    /// <summary>Resolves the monitor nearest a screen point.</summary>
    public static IntPtr MonitorForPoint(int x, int y) =>
        MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);

    /// <summary>
    /// The monitor's DPI scale (1.0 at 96 DPI). Delegates the success/failure decision to the pure
    /// <see cref="OverlayMetrics.DpiScaleFromRaw"/> so that mapping stays testable without a monitor.
    /// </summary>
    public static double DpiScaleFor(IntPtr monitor)
    {
        int hr = GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint dpiX, out _);
        return OverlayMetrics.DpiScaleFromRaw(hr, dpiX);
    }

    /// <summary>
    /// The monitor's work area in physical pixels, falling back to the primary screen bounds if the
    /// query fails (it should not for a valid monitor handle).
    /// </summary>
    public static (int Left, int Top, int Right, int Bottom) WorkAreaFor(IntPtr monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(monitor, ref info))
        {
            RECT work = info.rcWork;
            return (work.Left, work.Top, work.Right, work.Bottom);
        }

        return (0, 0, (int)SystemParameters.PrimaryScreenWidth, (int)SystemParameters.PrimaryScreenHeight);
    }

    /// <summary>
    /// Parks the surface to a 1px window far off any monitor, so nothing shows while idle. No-ops on a
    /// null handle (the window has been closed).
    /// </summary>
    public static void ParkOffScreen(IntPtr hwnd, int parkedCoordinate)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(hwnd, IntPtr.Zero, parkedCoordinate, parkedCoordinate, 1, 1, SWP_NOACTIVATE | SWP_NOZORDER);
    }

    /// <summary>
    /// Places the surface at the given physical-pixel rect and re-asserts <c>HWND_TOPMOST</c> (no
    /// <c>SWP_NOZORDER</c>): if another window pushed us down the z-order, the next reposition raises
    /// the dot back into the topmost band, so it self-heals over a normal app window. No-ops on a null
    /// handle.
    /// </summary>
    public static void PlaceTopmost(IntPtr hwnd, int x, int y, int size) => PlaceTopmost(hwnd, x, y, size, size);

    /// <summary>As the square overload, for a window wider than it is tall (the dot plus a label).</summary>
    public static void PlaceTopmost(IntPtr hwnd, int x, int y, int width, int height)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);
    }

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TRANSPARENT = 0x00000020;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const long WS_EX_NOACTIVATE = 0x08000000;

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    private static readonly IntPtr HWND_TOPMOST = new(-1);

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("Shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}
