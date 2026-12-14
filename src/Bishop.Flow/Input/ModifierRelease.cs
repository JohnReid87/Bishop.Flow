using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Bishop.Flow.Input;

/// <summary>
/// Waits for the user to let go of a hotkey's modifier keys before the app synthesises its own
/// keystrokes. A Ctrl+V sent while Alt or Win is still physically held would reach the target app as
/// Ctrl+Alt+V or Win+Ctrl+V, so the paste must wait for the release.
/// </summary>
internal static class ModifierRelease
{
    // Unassigned virtual-key, tapped while the chord is still held. A keystroke between a modifier's
    // press and release stops a lone Alt from opening the focused app's menu bar, and a lone Win from
    // opening Start, once the user lets go (the "menu mask" trick AutoHotkey uses).
    private const ushort MaskKey = 0xE8;
    private const uint KeyEventFKeyUp = 0x0002;

    private static readonly int[] Modifiers =
    [
        KeyReleaser.VK_SHIFT, KeyReleaser.VK_CONTROL, KeyReleaser.VK_MENU, KeyReleaser.VK_LWIN, KeyReleaser.VK_RWIN,
    ];

    /// <summary>
    /// Polls <paramref name="isDown"/> until no modifier is held. Returns <c>false</c> if they are still
    /// held after <paramref name="timeout"/>, so the caller can skip rather than paste a mangled chord.
    /// </summary>
    internal static async Task<bool> WaitAsync(Func<int, bool> isDown, TimeSpan timeout, TimeSpan pollInterval)
    {
        var elapsed = Stopwatch.StartNew();
        while (Modifiers.Any(isDown))
        {
            if (elapsed.Elapsed >= timeout)
            {
                return false;
            }

            await Task.Delay(pollInterval);
        }

        return true;
    }

    /// <summary>Whether <paramref name="virtualKey"/> is physically down right now.</summary>
    internal static bool IsPhysicallyDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    /// <summary>Taps the mask key — see <see cref="MaskKey"/>.</summary>
    internal static void MaskMenuActivation() =>
        KeyboardInput.Send([new KeyboardInput.KeyboardEvent(MaskKey, 0, 0), new KeyboardInput.KeyboardEvent(MaskKey, 0, KeyEventFKeyUp)]);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
