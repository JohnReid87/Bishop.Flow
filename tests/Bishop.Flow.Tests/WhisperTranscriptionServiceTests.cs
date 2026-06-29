using System.IO;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Transcription;
using Whisper.net.Ggml;
using Whisper.net.LibraryLoader;

namespace Bishop.Flow.Tests;

public class WhisperTranscriptionServiceTests
{
    [Fact]
    public void ModelType_IsSmallEn()
    {
        Assert.Equal(GgmlType.SmallEn, WhisperTranscriptionService.ModelType);
    }

    [Fact]
    public void ResolveModelPath_SitsUnderModelsDirectoryWithModelFileName()
    {
        var paths = new AppPaths(Path.Combine(Path.GetTempPath(), "roaming"), Path.Combine(Path.GetTempPath(), "local"));

        string modelPath = WhisperTranscriptionService.ResolveModelPath(paths);

        Assert.Equal(WhisperTranscriptionService.ModelFileName, Path.GetFileName(modelPath));
        Assert.Equal(paths.ModelsDirectory, Path.GetDirectoryName(modelPath));
    }

    [Fact]
    public void CombineSegments_ConcatenatesAndTrims()
    {
        // Whisper emits segments with leading spaces; concatenation then trim restores spacing.
        string[] segments = [" Hello", " there", " world."];

        string transcript = WhisperTranscriptionService.CombineSegments(segments);

        Assert.Equal("Hello there world.", transcript);
    }

    [Fact]
    public void CombineSegments_NoSegments_IsEmpty()
    {
        Assert.Equal(string.Empty, WhisperTranscriptionService.CombineSegments([]));
    }

    [Theory]
    [InlineData(RuntimeLibrary.Cuda12, "GPU (CUDA)")]
    [InlineData(RuntimeLibrary.Vulkan, "GPU (Vulkan)")]
    [InlineData(RuntimeLibrary.CoreML, "GPU (CoreML)")]
    [InlineData(RuntimeLibrary.OpenVino, "OpenVINO")]
    [InlineData(RuntimeLibrary.Cpu, "CPU")]
    [InlineData(RuntimeLibrary.CpuNoAvx, "CPU (no AVX)")]
    public void DescribeBackend_MapsRuntimeToReadableName(RuntimeLibrary library, string expected)
    {
        Assert.Equal(expected, WhisperTranscriptionService.DescribeBackend(library));
    }

    [Fact]
    public void DescribeBackend_NullLibrary_IsUnknown()
    {
        Assert.Equal("unknown", WhisperTranscriptionService.DescribeBackend(null));
    }
}
