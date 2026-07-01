using System.Diagnostics;
using System.Runtime.InteropServices;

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
            static processId =>
            {
                using Process process = Process.GetProcessById((int)processId);
                return process.ProcessName;
            });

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

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
