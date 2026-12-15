using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Serilog;
using SherpaOnnx;

namespace Wafl.Transcription;

/// <summary>
/// The NVIDIA GPU runtime Parakeet needs: sherpa-onnx's CUDA build (its own ONNX Runtime with the
/// CUDA provider), cuDNN 9, and the CUDA 13 runtime and cuBLAS. The NuGet package's natives beside
/// the exe are CPU-only, so the CUDA build lives in its own folder under local app data (see
/// <see cref="DirectoryFor"/>), downloaded by <see cref="GpuRuntimeDownloader"/>, where an app update
/// can't remove it. <see cref="Activate"/> points sherpa-onnx at it at startup.
/// </summary>
internal static class GpuRuntime
{
    /// <summary>
    /// The runtime build, named for the sherpa-onnx version it matches: the C# bindings call into these
    /// DLLs, so this MUST change with the org.k2fsa.sherpa.onnx package version (and the pins in
    /// <see cref="GpuRuntimeDownloader.Archives"/> with it).
    /// </summary>
    internal const string Build = "sherpa-onnx-2.0.4-cuda13";

    private const string SherpaNativeLibrary = "sherpa-onnx-c-api";

    /// <summary>One file from each part of the runtime; any missing means the GPU can't be used.</summary>
    internal static readonly string[] RequiredFiles =
    [
        "sherpa-onnx-c-api.dll",
        "onnxruntime.dll",
        "onnxruntime_providers_cuda.dll",
        "onnxruntime_providers_shared.dll",
        "cudnn64_9.dll",
        "cudart64_13.dll",
        "cublas64_13.dll",
        "cublasLt64_13.dll",
    ];

    private static readonly object ActivationLock = new();

    /// <summary>
    /// Whether the GPU runtime was activated for this run, so the GPU model can be offered. Set once at
    /// startup by <see cref="Activate"/>; a runtime downloaded later takes effect after a restart.
    /// </summary>
    public static bool IsAvailable { get; private set; }

    /// <summary>Where this build of the runtime is installed.</summary>
    internal static string DirectoryFor(Infrastructure.AppPaths paths) => Path.Combine(paths.GpuRuntimeDirectory, Build);

    /// <summary>Whether every required file is in <paramref name="directory"/>.</summary>
    internal static bool IsInstalledIn(string directory) =>
        RequiredFiles.All(file => File.Exists(Path.Combine(directory, file)));

    /// <summary>
    /// When the runtime is installed in <paramref name="directory"/>, makes sherpa-onnx load its CUDA
    /// build from there instead of the CPU-only natives beside the exe. Must run before anything calls
    /// into sherpa-onnx: a native library already bound stays bound for the life of the process.
    /// </summary>
    /// <returns>Whether the GPU runtime is now in use (<see cref="IsAvailable"/>).</returns>
    public static bool Activate(string directory)
    {
        lock (ActivationLock)
        {
            if (IsAvailable)
            {
                return true;
            }

            if (!IsInstalledIn(directory))
            {
                return false;
            }

            try
            {
                // Loaded by full path, sherpa-onnx-c-api resolves its own ONNX Runtime from its folder;
                // the CUDA provider then finds cuDNN and cuBLAS through the DLL directory.
                if (!SetDllDirectory(directory))
                {
                    throw new IOException($"SetDllDirectory failed ({Marshal.GetLastPInvokeError()})");
                }

                IntPtr sherpa = NativeLibrary.Load(Path.Combine(directory, SherpaNativeLibrary + ".dll"));
                DllImportResolver resolver = (name, _, _) =>
                    name.StartsWith(SherpaNativeLibrary, StringComparison.OrdinalIgnoreCase) ? sherpa : IntPtr.Zero;
                NativeLibrary.SetDllImportResolver(typeof(OfflineRecognizer).Assembly, resolver);
                // Wafl's own calls into it too (SherpaResultJson), so they reach the same native library as
                // the recognizer whose streams they're handed, not the CPU copy beside the exe.
                NativeLibrary.SetDllImportResolver(typeof(GpuRuntime).Assembly, resolver);
                IsAvailable = true;
                Log.Information("GPU runtime {Build} activated from {Directory}", Build, directory);
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or IOException or InvalidOperationException)
            {
                // A damaged runtime must not stop the app: it falls back to the CPU model.
                Log.Error(ex, "Could not load the GPU runtime from {Directory}; using the CPU", directory);
            }

            return IsAvailable;
        }
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDllDirectory(string path);
}
