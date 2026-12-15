using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using ICSharpCode.SharpZipLib.BZip2;
using Serilog;

namespace Wafl.Transcription;

/// <summary>
/// One archive the GPU runtime is unpacked from: where it's downloaded, its exact size and SHA-256,
/// and the file names to take from it (wherever they sit inside, and <c>*</c> wildcards allowed).
/// </summary>
internal sealed record GpuRuntimeArchive(string Url, long SizeBytes, string Sha256, IReadOnlyList<string> Files)
{
    public string FileName => Path.GetFileName(new Uri(Url).AbsolutePath);
}

/// <summary>
/// How far a GPU runtime install has got: bytes downloaded so far, and whether it's unpacking a
/// downloaded archive (which takes a while for the big ones, with no bytes moving).
/// </summary>
internal readonly record struct GpuRuntimeProgress(long Bytes, bool Installing);

/// <summary>
/// Downloads the GPU runtime (see <see cref="GpuRuntime"/>) from its publishers: NVIDIA's own
/// redistributable archives and sherpa-onnx's GitHub release. Each archive is checked against its
/// pinned size and SHA-256 before anything is unpacked, and the runtime is assembled in a staging
/// folder that only replaces the real one once complete, so a failed or cancelled download never
/// leaves a half-installed runtime that the app would try to load.
/// </summary>
internal sealed class GpuRuntimeDownloader
{
    private const string CudaRedist = "https://developer.download.nvidia.com/compute/cuda/redist";

    /// <summary>
    /// The pinned archives. CUDA must be 13.x, cuDNN 9 for CUDA 13, and sherpa-onnx the same version
    /// as the NuGet package (see <see cref="GpuRuntime.Build"/>). NVIDIA's hashes are from its
    /// redistrib JSON files; sherpa-onnx's from the GitHub release asset's digest.
    /// </summary>
    internal static readonly IReadOnlyList<GpuRuntimeArchive> Archives =
    [
        new(
            $"{CudaRedist}/cuda_cudart/windows-x86_64/cuda_cudart-windows-x86_64-13.0.96-archive.zip",
            2_873_447,
            "A2ED875F9997AA24904FB70CC9DB3ACD9308433CDE99BC8E63EC1271C9DA31B4",
            ["cudart64_13.dll"]),
        new(
            $"{CudaRedist}/libcublas/windows-x86_64/libcublas-windows-x86_64-13.1.0.3-archive.zip",
            403_672_823,
            "4AC4847BBE4F7709B244956FCFC32197A2954EE70B155CB67EEBD9EE26F7E339",
            ["cublas64_13.dll", "cublasLt64_13.dll"]),
        new(
            "https://developer.download.nvidia.com/compute/cudnn/redist/cudnn/windows-x86_64/cudnn-windows-x86_64-9.29.0.40_cuda13-archive.zip",
            1_300_282_963,
            "45EF0EF560BE027D3D3FEBACF6C1025A055766FF029F585BDD80481EC6078E3A",
            ["cudnn*64_9.dll"]),
        new(
            "https://github.com/k2-fsa/sherpa-onnx/releases/download/v2.0.4/sherpa-onnx-v2.0.4-cuda-13.x-cudnn-9.x-onnxruntime1.28.2-win-x64-cuda.tar.bz2",
            489_948_531,
            "7D8FB59CCF774A79C3718F93E7FA96FF0444D1F3BC5615DEE238245651F5187A",
            ["onnxruntime.dll", "onnxruntime_providers_cuda.dll", "onnxruntime_providers_shared.dll", "sherpa-onnx-c-api.dll"]),
    ];

    private readonly HttpClient _http;
    private readonly IReadOnlyList<GpuRuntimeArchive> _archives;
    private readonly IReadOnlyList<string> _requiredFiles;

    /// <param name="archives">Test seam; production uses <see cref="Archives"/>.</param>
    /// <param name="requiredFiles">Test seam; production uses <see cref="GpuRuntime.RequiredFiles"/>.</param>
    public GpuRuntimeDownloader(
        HttpClient http,
        IReadOnlyList<GpuRuntimeArchive>? archives = null,
        IReadOnlyList<string>? requiredFiles = null)
    {
        _http = http;
        _archives = archives ?? Archives;
        _requiredFiles = requiredFiles ?? GpuRuntime.RequiredFiles;
    }

    /// <summary>Total bytes to download.</summary>
    public long DownloadBytes => _archives.Sum(a => a.SizeBytes);

    /// <summary>
    /// Downloads and unpacks the runtime into <paramref name="directory"/>, replacing whatever is there,
    /// then removes any other build beside it. <paramref name="progress"/> receives bytes downloaded so
    /// far, out of <see cref="DownloadBytes"/>, and is told when each archive starts unpacking.
    /// </summary>
    public async Task InstallAsync(string directory, IProgress<GpuRuntimeProgress>? progress, CancellationToken cancellationToken)
    {
        string staging = directory + ".partial";
        DeleteDirectory(staging);
        Directory.CreateDirectory(staging);
        try
        {
            long done = 0;
            foreach (GpuRuntimeArchive archive in _archives)
            {
                long before = done;
                // Reported synchronously: Progress<T> would post every 80 KB buffer to the UI thread.
                var archiveProgress = new SyncProgress(bytes => progress?.Report(new(before + bytes, Installing: false)));
                string path = Path.Combine(staging, archive.FileName);
                await DownloadAsync(archive, path, archiveProgress, cancellationToken);
                done += archive.SizeBytes;
                progress?.Report(new(done, Installing: true));

                Extract(archive, path, staging, cancellationToken);
                File.Delete(path);
            }

            string[] missing = _requiredFiles.Where(f => !File.Exists(Path.Combine(staging, f))).ToArray();
            if (missing.Length > 0)
            {
                throw new InvalidDataException($"The downloaded GPU runtime is missing {string.Join(", ", missing)}");
            }

            DeleteDirectory(directory);
            Directory.Move(staging, directory);
        }
        catch
        {
            DeleteDirectory(staging);
            throw;
        }

        RemoveOtherBuilds(directory);
        Log.Information("GPU runtime installed to {Directory}", directory);
    }

    private async Task DownloadAsync(GpuRuntimeArchive archive, string path, IProgress<long> progress, CancellationToken cancellationToken)
    {
        Log.Information("Downloading {Archive}", archive.FileName);
        using HttpResponseMessage response = await _http.GetAsync(
            archive.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long written = 0;
        await using (Stream source = await response.Content.ReadAsStreamAsync(cancellationToken))
        await using (FileStream destination = File.Create(path))
        {
            byte[] buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                hash.AppendData(buffer, 0, read);
                written += read;
                progress.Report(written);
            }
        }

        Verify(archive, written, Convert.ToHexString(hash.GetHashAndReset()));
    }

    /// <summary>Throws when a download's size or SHA-256 isn't the pinned one.</summary>
    internal static void Verify(GpuRuntimeArchive archive, long size, string sha256)
    {
        if (size != archive.SizeBytes)
        {
            throw new InvalidDataException($"{archive.FileName}: downloaded {size} bytes, expected {archive.SizeBytes}");
        }

        if (!string.Equals(sha256, archive.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"{archive.FileName}: SHA-256 mismatch (got {sha256})");
        }
    }

    // Takes the wanted files from a .zip or .tar.bz2, flattened into the target folder.
    private static void Extract(GpuRuntimeArchive archive, string path, string target, CancellationToken cancellationToken)
    {
        if (archive.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using ZipArchive zip = ZipFile.OpenRead(path);
            foreach (ZipArchiveEntry entry in zip.Entries.Where(e => IsWanted(archive, e.Name)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                entry.ExtractToFile(Path.Combine(target, entry.Name), overwrite: true);
            }

            return;
        }

        using FileStream file = File.OpenRead(path);
        using var bzip2 = new BZip2InputStream(file);
        using var tar = new TarReader(bzip2);
        while (tar.GetNextEntry() is { } entry)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = Path.GetFileName(entry.Name);
            if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile && IsWanted(archive, name))
            {
                entry.ExtractToFile(Path.Combine(target, name), overwrite: true);
            }
        }
    }

    private static bool IsWanted(GpuRuntimeArchive archive, string name) =>
        name.Length > 0
        && archive.Files.Any(pattern => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, name));

    // A runtime for an older sherpa-onnx version can't be used by this build, so it only takes space.
    private static void RemoveOtherBuilds(string directory)
    {
        string? root = Path.GetDirectoryName(directory);
        if (root is null)
        {
            return;
        }

        foreach (string other in Directory.GetDirectories(root).Where(d => !string.Equals(d, directory, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                Directory.Delete(other, recursive: true);
            }
            catch (IOException ex)
            {
                Log.Warning(ex, "Could not remove the old GPU runtime {Directory}", other);
            }
            catch (UnauthorizedAccessException ex)
            {
                Log.Warning(ex, "Could not remove the old GPU runtime {Directory}", other);
            }
        }
    }

    private sealed class SyncProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
