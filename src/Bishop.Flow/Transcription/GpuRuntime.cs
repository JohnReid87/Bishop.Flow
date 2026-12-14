using System.IO;

namespace Bishop.Flow.Transcription;

/// <summary>
/// Whether the NVIDIA GPU runtime Parakeet needs is installed beside the exe: ONNX Runtime's CUDA
/// provider (from sherpa-onnx's CUDA build), cuDNN 9, and the CUDA 13 runtime and cuBLAS. The
/// NuGet package's ONNX Runtime is CPU-only, so <c>install.ps1</c> swaps in the CUDA build and adds
/// these on an NVIDIA machine; without them the GPU model isn't offered.
/// </summary>
internal static class GpuRuntime
{
    /// <summary>One file from each part of the runtime; any missing means the GPU can't be used.</summary>
    internal static readonly string[] RequiredFiles =
    [
        "onnxruntime_providers_cuda.dll",
        "onnxruntime_providers_shared.dll",
        "cudnn64_9.dll",
        "cudart64_13.dll",
        "cublas64_13.dll",
        "cublasLt64_13.dll",
    ];

    private static readonly Lazy<bool> Installed = new(() => IsInstalledIn(AppContext.BaseDirectory));

    /// <summary>Whether the runtime is installed beside this exe. Checked once per run.</summary>
    public static bool IsInstalled => Installed.Value;

    /// <summary>Whether every required file is in <paramref name="directory"/>.</summary>
    internal static bool IsInstalledIn(string directory) =>
        RequiredFiles.All(file => File.Exists(Path.Combine(directory, file)));
}
