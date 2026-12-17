using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using Wafl.Infrastructure;
using Serilog;

namespace Wafl.Transcription;

/// <summary>
/// Puts a Parakeet model's files on disk and keeps them sound: where they live, whether they're all
/// there, downloading what's missing (file by file, size- and SHA-256-verified, from the model's pinned
/// Hugging Face revision), and removing damaged ones so they can be downloaded again. Split out of
/// <see cref="ParakeetTranscriptionService"/>, which decides when to do each.
/// </summary>
internal sealed class ParakeetModelDownloader
{
    private static readonly HttpClient DefaultHttp = CreateHttpClient();

    private readonly HttpClient _http;

    /// <param name="http">Test seam; production uses a shared client.</param>
    public ParakeetModelDownloader(HttpClient? http = null)
    {
        _http = http ?? DefaultHttp;
    }

    /// <summary>The directory the model's files live in.</summary>
    public static string DirectoryFor(AppPaths paths, ParakeetModel model) =>
        Path.Combine(paths.ModelsDirectory, model.DirectoryName);

    /// <summary>
    /// Whether every model file is already on disk at its exact expected size. Size (not hash) is the
    /// check on each launch — re-hashing hundreds of MB every startup would cost seconds; the hash is verified
    /// once, at download time, before a file is ever moved into place.
    /// </summary>
    public static bool IsDownloaded(string directory, ParakeetModel model) =>
        model.Files.All(f =>
        {
            var info = new FileInfo(Path.Combine(directory, f.Name));
            return info.Exists && info.Length == f.SizeBytes;
        });

    /// <summary>
    /// Deletes every model file in <paramref name="directory"/> whose size or SHA-256 doesn't match the
    /// pinned values, and returns their names. Files without a pinned hash are checked by size only;
    /// missing files are skipped (the download step fetches them). Hashing the encoder takes seconds,
    /// so this runs only after a failed load, never on a normal start.
    /// </summary>
    public static IReadOnlyList<string> RemoveDamagedFiles(string directory, ParakeetModel model)
    {
        var removed = new List<string>();
        foreach (ParakeetModelFile file in model.Files)
        {
            string path = Path.Combine(directory, file.Name);
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                continue;
            }

            bool intact = info.Length == file.SizeBytes
                && (file.Sha256 is not { } expected || string.Equals(expected, HashFile(path), StringComparison.OrdinalIgnoreCase));
            if (intact)
            {
                continue;
            }

            try
            {
                File.Delete(path);
                removed.Add(file.Name);
            }
            catch (IOException ex)
            {
                Log.Warning(ex, "Could not remove damaged model file {Path}", path);
            }
            catch (UnauthorizedAccessException ex)
            {
                Log.Warning(ex, "Could not remove damaged model file {Path}", path);
            }
        }

        return removed;
    }

    /// <summary>Throws when a downloaded file's size or (when known) SHA-256 doesn't match the pinned values.</summary>
    public static void VerifyDownload(ParakeetModelFile file, long actualSize, string actualSha256)
    {
        if (actualSize != file.SizeBytes)
        {
            throw new InvalidDataException(
                $"{file.Name}: downloaded {actualSize} bytes, expected {file.SizeBytes}");
        }

        if (file.Sha256 is { } expected && !string.Equals(expected, actualSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"{file.Name}: SHA-256 mismatch (got {actualSha256})");
        }
    }

    /// <summary>
    /// Downloads every missing file of <paramref name="model"/> into <paramref name="directory"/>,
    /// reporting the bytes done across the whole model to <paramref name="progress"/>. Each file streams
    /// to a <c>.download</c> temp file while its SHA-256 is computed, is checked against the expected size
    /// and hash, and only then is moved into place — so an interrupted, truncated or tampered download
    /// never leaves a file that later passes the size check and loads.
    /// </summary>
    public async Task DownloadAsync(ParakeetModel model, string directory, IProgress<long> progress)
    {
        Log.Information("Downloading Parakeet model {Model} from {Repository}@{Revision}",
            model.Id, model.Repository, model.Revision);
        Directory.CreateDirectory(directory);

        long completedBytes = 0;

        foreach (ParakeetModelFile file in model.Files)
        {
            string target = Path.Combine(directory, file.Name);
            if (new FileInfo(target) is { Exists: true } existing && existing.Length == file.SizeBytes)
            {
                completedBytes += file.SizeBytes;
                progress.Report(completedBytes);
                continue;
            }

            string temp = target + ".download";
            try
            {
                using HttpResponseMessage response = await _http.GetAsync(
                    model.UrlFor(file), HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();

                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long written = 0;
                await using (Stream source = await response.Content.ReadAsStreamAsync())
                await using (FileStream destination = File.Create(temp))
                {
                    byte[] buffer = new byte[81920];
                    int read;
                    while ((read = await source.ReadAsync(buffer)) > 0)
                    {
                        await destination.WriteAsync(buffer.AsMemory(0, read));
                        hash.AppendData(buffer, 0, read);
                        written += read;
                        progress.Report(completedBytes + written);
                    }
                }

                VerifyDownload(file, written, Convert.ToHexStringLower(hash.GetHashAndReset()));
                File.Move(temp, target, overwrite: true);
                completedBytes += file.SizeBytes;
            }
            catch
            {
                TryDelete(temp);
                throw;
            }
        }

        Log.Information("Parakeet model downloaded to {Directory}", directory);
    }

    private static string HashFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException ex)
        {
            Log.Warning(ex, "Could not remove partial download {Path}", path);
        }
    }

    private static HttpClient CreateHttpClient()
    {
        // A generous ceiling rather than the 100 s default: the GPU model's encoder weights are 2.4 GB.
        var client = new HttpClient { Timeout = TimeSpan.FromHours(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Wafl");
        return client;
    }
}
