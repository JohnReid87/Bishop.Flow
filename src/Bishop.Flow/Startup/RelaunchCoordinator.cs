using Serilog;

namespace Bishop.Flow.Startup;

/// <summary>
/// The relaunch/single-instance handshake pulled out of the WPF <see cref="System.Windows.Application"/>
/// so its decisions are unit-testable over an <see cref="IProcessController"/> seam. The WPF host owns
/// the surrounding lifecycle (creating the single-instance guard, shutting down); this type only
/// decides when to wait for a prior instance and how to launch a replacement.
/// </summary>
internal sealed class RelaunchCoordinator
{
    // How long a relaunched copy waits for the prior instance to release the single-instance mutex.
    // Bounded so a wedged old process can never hang startup — the worst case is the guard then
    // treating this launch as a second instance, no worse than before the wait.
    private static readonly TimeSpan PriorInstanceExitTimeout = TimeSpan.FromSeconds(5);

    private readonly IProcessController _process;

    public RelaunchCoordinator(IProcessController process) => _process = process;

    /// <summary>
    /// When launched by a "Save &amp; Restart" relaunch, blocks until the prior process exits so its
    /// single-instance mutex is released. A no-op on a normal launch (no flag) or if the prior process
    /// is already gone.
    /// </summary>
    public void WaitForPriorInstanceExit(string[] args)
    {
        if (StartupArguments.Parse(args).RelaunchAfterProcessId is int priorPid)
        {
            _process.WaitForExit(priorPid, PriorInstanceExitTimeout);
        }
    }

    /// <summary>
    /// Launches a fresh copy that waits for the current process (<paramref name="currentProcessId"/>) to
    /// exit before claiming the mutex. Returns <c>true</c> when the replacement started — the caller then
    /// shuts the current instance down. Returns <c>false</c> (leaving the app running) when the
    /// executable path is unknown or the launch fails, so a failed relaunch never closes the app out
    /// from under the user.
    /// </summary>
    public bool RequestRestart(string? executablePath, int currentProcessId)
    {
        if (executablePath is null)
        {
            Log.Error("Cannot restart: process path is unknown");
            return false;
        }

        try
        {
            Log.Information("Restarting to apply settings");
            _process.Start(executablePath, StartupArguments.ForRelaunchAfter(currentProcessId));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to launch replacement instance; leaving the current one running");
            return false;
        }

        return true;
    }
}
