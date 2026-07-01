namespace Bishop.Flow.Startup;

/// <summary>
/// Seam over the <see cref="System.Diagnostics.Process"/> calls the relaunch handshake makes, so
/// <see cref="RelaunchCoordinator"/>'s wait/restart decisions can be unit-tested without spawning or
/// waiting on real processes.
/// </summary>
internal interface IProcessController
{
    /// <summary>
    /// Blocks until the process with <paramref name="processId"/> exits or <paramref name="timeout"/>
    /// elapses. A no-op when no such process exists (it has already exited).
    /// </summary>
    void WaitForExit(int processId, TimeSpan timeout);

    /// <summary>Starts <paramref name="fileName"/> with <paramref name="arguments"/> as a detached process.</summary>
    void Start(string fileName, string arguments);
}
