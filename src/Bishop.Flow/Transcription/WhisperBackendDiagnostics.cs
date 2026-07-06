using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Serilog;
using Whisper.net.LibraryLoader;

namespace Bishop.Flow.Transcription;

/// <summary>
/// Diagnostics for the Whisper inference backend Whisper.net actually loaded: naming it for the
/// startup log, probing for an NVIDIA GPU, and warning when a CPU fallback on a GPU box means the
/// CUDA redist DLLs are missing. Split out of <see cref="WhisperTranscriptionService"/> so the
/// transcription pipeline stays focused on capture-to-text and the GPU/backend concern lives apart.
/// </summary>
internal static class WhisperBackendDiagnostics
{
    /// <summary>
    /// The NVIDIA CUDA redist DLLs the GPU backend needs beside the exe. Shipped by
    /// <c>install.ps1</c>; named here so the fallback warning tells the user exactly what is missing.
    /// </summary>
    private static readonly string[] CudaRedistDlls = ["cudart64_13.dll", "cublas64_13.dll", "cublasLt64_13.dll"];

    /// <summary>
    /// Maps the runtime Whisper.net actually loaded onto a human-readable backend name for the
    /// startup log. A <c>null</c> library means the loader has not reported one yet.
    /// </summary>
    internal static string DescribeBackend(RuntimeLibrary? library) => library switch
    {
        // Whisper.net's CUDA runtime reports the generic Cuda member, not Cuda12 — map both so a
        // GPU load is never mislabelled "unknown".
        RuntimeLibrary.Cuda or RuntimeLibrary.Cuda12 => "GPU (CUDA)",
        RuntimeLibrary.Vulkan => "GPU (Vulkan)",
        RuntimeLibrary.CoreML => "GPU (CoreML)",
        RuntimeLibrary.OpenVino => "OpenVINO",
        RuntimeLibrary.Cpu => "CPU",
        RuntimeLibrary.CpuNoAvx => "CPU (no AVX)",
        _ => "unknown",
    };

    /// <summary>
    /// Decides whether a CPU load on this machine warrants a warning. Whisper falling back to CPU
    /// on a box that actually has an NVIDIA GPU almost always means the CUDA redist DLLs are missing
    /// from the install folder — returns an actionable message naming them. Returns <c>null</c> when
    /// CPU is expected (no GPU) or a GPU backend already loaded.
    /// </summary>
    internal static string? DescribeMissingCudaRedist(RuntimeLibrary? loaded, bool nvidiaGpuPresent)
    {
        if (loaded != RuntimeLibrary.Cpu || !nvidiaGpuPresent)
        {
            return null;
        }

        return $"Whisper is running on CPU but an NVIDIA GPU is present. The CUDA redist DLLs " +
            $"({string.Join(", ", CudaRedistDlls)}) are missing from the install folder beside the exe — " +
            $"re-run install.ps1 to download them for GPU acceleration.";
    }

    /// <summary>
    /// Decides whether a forced GPU backend that fell back to CPU warrants a warning. When the user pins
    /// a specific GPU backend (CUDA or Vulkan) but it fails to load and CPU takes over, returns a message
    /// naming the requested backend so the log explains the fallback — the settings readout already shows
    /// what actually loaded. Returns <c>null</c> for <see cref="WhisperBackend.Auto"/>, a forced CPU, or a
    /// forced GPU backend that loaded as requested.
    /// </summary>
    internal static string? DescribeForcedBackendFallback(WhisperBackend requested, RuntimeLibrary? loaded)
    {
        if (requested.ForcedLibrary is not RuntimeLibrary forced || forced == RuntimeLibrary.Cpu || loaded == forced)
        {
            return null;
        }

        return $"Requested inference backend '{requested.DisplayName}' failed to load; fell back to " +
            $"{DescribeBackend(loaded)}. Pick a different backend in Settings if this is unexpected.";
    }

    /// <summary>
    /// Probes for a usable NVIDIA driver by running <c>nvidia-smi</c>: a clean exit means a
    /// CUDA-capable driver is installed. A missing executable or non-zero exit means no NVIDIA GPU,
    /// so CPU is the expected backend. Only called on the CPU path, so non-NVIDIA machines never
    /// pay for the probe.
    /// </summary>
    // OS-bound seam: spawns the external nvidia-smi process, so its result and branches depend on
    // the host's driver rather than test inputs. Excluded from coverage like the app's other
    // platform/process shells; the pure DescribeBackend / DescribeMissingCudaRedist seams are tested.
    [ExcludeFromCodeCoverage]
    internal static bool NvidiaGpuPresent()
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });

            if (process is null)
            {
                return false;
            }

            // Bound the wait: a wedged driver can leave nvidia-smi hanging indefinitely. If it
            // overruns, kill it and treat the GPU as absent — the worst case is a missed redist
            // warning, never a stuck startup.
            if (!process.WaitForExit(5000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex)
                {
                    // Already exiting or gone — nothing to clean up, but record why the kill no-opped.
                    Log.Debug(ex, "Killing the timed-out nvidia-smi probe no-opped (already exited)");
                }

                return false;
            }

            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            // nvidia-smi not on PATH (no NVIDIA driver installed) — the common, expected case.
            return false;
        }
        catch (Exception ex)
        {
            // Anything else is unexpected (e.g. a programming error). Surface it as a warning rather
            // than silently reporting "no GPU", which would only show up as a missing redist warning.
            Log.Warning(ex, "Unexpected failure probing for an NVIDIA GPU; treating GPU as absent");
            return false;
        }
    }
}
