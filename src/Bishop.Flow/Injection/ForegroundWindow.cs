using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Bishop.Flow.Injection;

/// <summary>
/// Reads the process that owns the current foreground window. Used to scope window-aware behaviour
/// (e.g. Discord mode) to a specific target app. Unlike <see cref="TextInjector"/>, which reads the
/// window <em>class</em>, this resolves the owning <em>process name</em>: Electron apps such as
/// Discord all share the <c>Chrome_WidgetWin_1</c> class, so the class can't disambiguate them.
/// </summary>
internal static class ForegroundWindow
{
    /// <summary>
    /// Returns the process name (without extension, e.g. <c>Discord</c>) that owns the foreground
    /// window, or the empty string when there is no foreground window or the process can't be read.
    /// </summary>
    public static string ProcessName() =>
        ProcessName(
            GetForegroundWindow,
            static hwnd =>
            {
                _ = GetWindowThreadProcessId(hwnd, out uint processId);
                return processId;
            },
            ImageNameOf);

    /// <summary>
    /// The native-seamed core of <see cref="ProcessName()"/>: resolves the foreground window to its
    /// owning process name, handling the no-window, no-process, and exited-process cases. The Win32
    /// calls are passed in as delegates so the control flow can be unit-tested without a live window.
    /// </summary>
    /// <param name="getForegroundWindow">Returns the foreground window handle (<c>GetForegroundWindow</c>).</param>
    /// <param name="processIdForWindow">Maps a window handle to its owning process id, or 0 when unknown.</param>
    /// <param name="processNameById">
    /// Resolves a process id to its process name; may throw <see cref="ArgumentException"/> or
    /// <see cref="InvalidOperationException"/> if the process has exited, which is treated as "unknown".
    /// </param>
    internal static string ProcessName(
        Func<IntPtr> getForegroundWindow,
        Func<IntPtr, uint> processIdForWindow,
        Func<uint, string> processNameById)
    {
        IntPtr hwnd = getForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return string.Empty;
        }

        uint processId = processIdForWindow(hwnd);
        if (processId == 0)
        {
            return string.Empty;
        }

        try
        {
            return processNameById(processId);
        }
        catch (ArgumentException)
        {
            // The process exited between the window query and the lookup — treat as "unknown".
            return string.Empty;
        }
        catch (InvalidOperationException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// True when <paramref name="processName"/> names a Discord client — its name starts with
    /// <c>Discord</c> (case-insensitive), covering <c>Discord</c>, <c>DiscordCanary</c>, and
    /// <c>DiscordPTB</c>. Pure so the decision can be unit-tested without a live window.
    /// </summary>
    public static bool IsDiscord(string? processName) =>
        !string.IsNullOrEmpty(processName)
        && processName.StartsWith("Discord", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The executable name (without extension) of <paramref name="processId"/>, or the empty string when
    /// the process can't be opened. Uses <c>QueryFullProcessImageName</c> on a limited-query handle rather
    /// than <see cref="System.Diagnostics.Process.ProcessName"/>, which snapshots every process on the
    /// machine: this runs inside the push-to-talk hook callback, which must return within Windows'
    /// low-level hook timeout or the key leaks through un-swallowed.
    /// </summary>
    private static string ImageNameOf(uint processId)
    {
        IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            int size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size)
                ? Path.GetFileNameWithoutExtension(buffer.ToString(0, size))
                : string.Empty;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(
        IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
