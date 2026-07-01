using Bishop.Flow.Transcription;
using Whisper.net.LibraryLoader;

namespace Bishop.Flow.Tests.Transcription;

public class WhisperBackendDiagnosticsTests
{
    [Theory]
    [InlineData(RuntimeLibrary.Cuda, "GPU (CUDA)")]
    [InlineData(RuntimeLibrary.Cuda12, "GPU (CUDA)")]
    [InlineData(RuntimeLibrary.Vulkan, "GPU (Vulkan)")]
    [InlineData(RuntimeLibrary.CoreML, "GPU (CoreML)")]
    [InlineData(RuntimeLibrary.OpenVino, "OpenVINO")]
    [InlineData(RuntimeLibrary.Cpu, "CPU")]
    [InlineData(RuntimeLibrary.CpuNoAvx, "CPU (no AVX)")]
    public void DescribeBackend_MapsRuntimeToReadableName(RuntimeLibrary library, string expected)
    {
        Assert.Equal(expected, WhisperBackendDiagnostics.DescribeBackend(library));
    }

    [Fact]
    public void DescribeBackend_NullLibrary_IsUnknown()
    {
        Assert.Equal("unknown", WhisperBackendDiagnostics.DescribeBackend(null));
    }

    [Fact]
    public void DescribeMissingCudaRedist_CpuWithNvidiaGpu_NamesTheMissingDlls()
    {
        string? warning = WhisperBackendDiagnostics.DescribeMissingCudaRedist(
            RuntimeLibrary.Cpu, nvidiaGpuPresent: true);

        Assert.NotNull(warning);
        Assert.Contains("cudart64_13.dll", warning);
        Assert.Contains("cublas64_13.dll", warning);
        Assert.Contains("cublasLt64_13.dll", warning);
        Assert.Contains("install.ps1", warning);
    }

    [Fact]
    public void DescribeMissingCudaRedist_CpuWithoutGpu_IsSilent()
    {
        // No GPU: CPU is the expected backend, so there is nothing to warn about.
        Assert.Null(WhisperBackendDiagnostics.DescribeMissingCudaRedist(
            RuntimeLibrary.Cpu, nvidiaGpuPresent: false));
    }

    [Theory]
    [InlineData(RuntimeLibrary.Cuda12)]
    [InlineData(RuntimeLibrary.Vulkan)]
    [InlineData(null)]
    public void DescribeMissingCudaRedist_NonCpuBackend_IsSilent(RuntimeLibrary? loaded)
    {
        // A GPU backend loaded (or none reported yet) — the redist warning only applies to a CPU load.
        Assert.Null(WhisperBackendDiagnostics.DescribeMissingCudaRedist(loaded, nvidiaGpuPresent: true));
    }
}
