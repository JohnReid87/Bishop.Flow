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
        WhisperBackendDiagnostics.DescribeBackend(library).Should().Be(expected);
    }

    [Fact]
    public void DescribeBackend_NullLibrary_IsUnknown()
    {
        WhisperBackendDiagnostics.DescribeBackend(null).Should().Be("unknown");
    }

    [Fact]
    public void DescribeMissingCudaRedist_CpuWithNvidiaGpu_NamesTheMissingDlls()
    {
        string? warning = WhisperBackendDiagnostics.DescribeMissingCudaRedist(
            RuntimeLibrary.Cpu, nvidiaGpuPresent: true);

        warning.Should().NotBeNull();
        warning.Should().Contain("cudart64_13.dll");
        warning.Should().Contain("cublas64_13.dll");
        warning.Should().Contain("cublasLt64_13.dll");
        warning.Should().Contain("install.ps1");
    }

    [Fact]
    public void DescribeMissingCudaRedist_CpuWithoutGpu_IsSilent()
    {
        // No GPU: CPU is the expected backend, so there is nothing to warn about.
        WhisperBackendDiagnostics.DescribeMissingCudaRedist(
            RuntimeLibrary.Cpu, nvidiaGpuPresent: false).Should().BeNull();
    }

    [Theory]
    [InlineData(RuntimeLibrary.Cuda12)]
    [InlineData(RuntimeLibrary.Vulkan)]
    [InlineData(null)]
    public void DescribeMissingCudaRedist_NonCpuBackend_IsSilent(RuntimeLibrary? loaded)
    {
        // A GPU backend loaded (or none reported yet) — the redist warning only applies to a CPU load.
        WhisperBackendDiagnostics.DescribeMissingCudaRedist(loaded, nvidiaGpuPresent: true).Should().BeNull();
    }

    [Fact]
    public void DescribeForcedBackendFallback_ForcedGpuFellBackToCpu_NamesTheRequestedBackend()
    {
        string? warning = WhisperBackendDiagnostics.DescribeForcedBackendFallback(
            WhisperBackend.Vulkan, RuntimeLibrary.Cpu);

        warning.Should().NotBeNull();
        warning.Should().Contain(WhisperBackend.Vulkan.DisplayName);
        warning.Should().Contain("CPU");
    }

    [Fact]
    public void DescribeForcedBackendFallback_ForcedGpuLoadedAsRequested_IsSilent()
    {
        // The requested backend loaded — nothing fell back, so there is nothing to warn about.
        WhisperBackendDiagnostics.DescribeForcedBackendFallback(
            WhisperBackend.Vulkan, RuntimeLibrary.Vulkan).Should().BeNull();
    }

    [Fact]
    public void DescribeForcedBackendFallback_Auto_IsSilent()
    {
        // Auto never "fails to load" its pick — a CPU landing is the expected tail of the probe order.
        WhisperBackendDiagnostics.DescribeForcedBackendFallback(
            WhisperBackend.Auto, RuntimeLibrary.Cpu).Should().BeNull();
    }

    [Fact]
    public void DescribeForcedBackendFallback_ForcedCpuLoadedCpu_IsSilent()
    {
        // Forcing CPU and landing on CPU is success, not a fallback.
        WhisperBackendDiagnostics.DescribeForcedBackendFallback(
            WhisperBackend.Cpu, RuntimeLibrary.Cpu).Should().BeNull();
    }
}
