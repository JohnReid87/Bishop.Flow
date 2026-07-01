using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Bishop.Flow.Startup;

/// <summary>Production <see cref="IProcessController"/> backed by <see cref="Process"/>.</summary>
[ExcludeFromCodeCoverage]
internal sealed class SystemProcessController : IProcessController
{
    public void WaitForExit(int processId, TimeSpan timeout)
    {
        try
        {
            using Process prior = Process.GetProcessById(processId);
            prior.WaitForExit((int)timeout.TotalMilliseconds);
        }
        catch (ArgumentException)
        {
            // No process with that id — the prior instance already exited, so the mutex is free.
        }
    }

    public void Start(string fileName, string arguments) =>
        Process.Start(new ProcessStartInfo(fileName, arguments) { UseShellExecute = false });
}
