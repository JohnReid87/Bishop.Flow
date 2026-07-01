namespace Bishop.Flow.Startup;

/// <summary>
/// Parses and builds the process command line for the relaunch handshake. Pure and free of WPF or
/// process side effects so the handshake can be unit-tested: a "Save &amp; Restart" relaunch starts a
/// fresh copy with <see cref="RelaunchAfterFlag"/> followed by the prior process id, and the fresh
/// copy parses it back out so it can wait for the old instance to release the single-instance mutex.
/// </summary>
internal sealed class StartupArguments
{
    /// <summary>The relaunch flag a "Save &amp; Restart" passes, followed by the prior process id.</summary>
    public const string RelaunchAfterFlag = "--relaunch-after";

    private StartupArguments(int? relaunchAfterProcessId) =>
        RelaunchAfterProcessId = relaunchAfterProcessId;

    /// <summary>
    /// The process id this launch should wait to exit before claiming the single-instance mutex, or
    /// <c>null</c> on a normal launch (no flag, or a missing/malformed id after it).
    /// </summary>
    public int? RelaunchAfterProcessId { get; }

    /// <summary>Parses <paramref name="args"/> for the relaunch handshake.</summary>
    public static StartupArguments Parse(string[] args)
    {
        int flagIndex = Array.IndexOf(args, RelaunchAfterFlag);
        if (flagIndex < 0 || flagIndex + 1 >= args.Length ||
            !int.TryParse(args[flagIndex + 1], out int priorPid))
        {
            return new StartupArguments(null);
        }

        return new StartupArguments(priorPid);
    }

    /// <summary>
    /// Builds the argument string a relaunch passes so the fresh copy waits for
    /// <paramref name="priorProcessId"/> to exit before claiming the mutex.
    /// </summary>
    public static string ForRelaunchAfter(int priorProcessId) =>
        $"{RelaunchAfterFlag} {priorProcessId}";
}
