using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Bishop.Flow.Injection;

/// <summary>
/// Reads the process that owns the current foreground window. Used to scope window-aware behaviour
/// (e.g. Discord mode) to a specific target app. Unlike <see cref="TextInjector"/>, which reads the
/// window <em>class</em>, this resolves the owning <em>process name</em>: Electron apps such as
/// Discord all share the <c>Chrome_WidgetWin_1</c> class, so the class can't disambiguate them.
/// </summary>
public static class ForegroundWindow
{
    /// <summary>
    /// Returns the process name (without extension, e.g. <c>Discord</c>) that owns the foreground
    /// window, or the empty string when there is no foreground window or the process can't be read.
    /// </summary>
    public static string ProcessName()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return string.Empty;
        }

        _ = GetWindowThreadProcessId(hwnd, out uint processId);
        if (processId == 0)
        {
            return string.Empty;
        }

        try
        {
            using Process process = Process.GetProcessById((int)processId);
            return process.ProcessName;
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
