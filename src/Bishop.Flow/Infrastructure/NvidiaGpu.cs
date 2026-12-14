using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Serilog;

namespace Bishop.Flow.Infrastructure;

/// <summary>Whether this PC has an NVIDIA graphics card with a working driver.</summary>
/// <remarks>Excluded from coverage: it only runs a process.</remarks>
[ExcludeFromCodeCoverage]
internal static class NvidiaGpu
{
    /// <summary>
    /// Runs <c>nvidia-smi</c>, which NVIDIA's driver installs into System32. A clean exit means a
    /// CUDA-capable driver; a missing tool, an error or a hang means no usable card. Takes up to a few
    /// seconds, so call it off the UI thread.
    /// </summary>
    public static bool IsPresent()
    {
        string tool = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        if (!File.Exists(tool))
        {
            return false;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(tool, "-L")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null)
            {
                return false;
            }

            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromSeconds(10)))
            {
                process.Kill();
                return false;
            }

            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Warning(ex, "Could not run nvidia-smi");
            return false;
        }
    }
}
