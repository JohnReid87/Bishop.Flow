using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Tray;
using NAudio.Wave;
using Serilog;
using SherpaOnnx;

namespace Bishop.Flow.Transcription;

/// <summary>
/// Turns an in-memory WAV into text with an NVIDIA Parakeet model running on the CPU through
/// sherpa-onnx. Mirrors <see cref="WhisperTranscriptionService"/>'s lifecycle: a first run downloads
/// the model (file by file, size- and SHA-256-verified, from a pinned Hugging Face revision) into
/// <see cref="AppPaths.ModelsDirectory"/>, the recognizer is then loaded once and held warm, and each
/// press decodes against it without paying the load cost.
/// </summary>
/// <remarks>
/// sherpa-onnx's NuGet package is CPU-only, which is deliberate: in the Dec 2026 spike Parakeet on 8
/// CPU threads (~0.4 s a clip) matched or beat Whisper large-v3-turbo on a GPU for accuracy, and the
/// GPU build gave int8 models no speed-up. So this engine needs no CUDA, cuDNN or Vulkan runtime and
/// behaves the same on a GPU-less machine.
/// </remarks>
internal sealed class ParakeetTranscriptionService : ILocalTranscriptionService
{
    private static readonly HttpClient DefaultHttp = CreateHttpClient();

    private readonly IStatusReporter _status;
    private readonly AppPaths _paths;
    private readonly ParakeetModel _model;
    private readonly int _inferenceThreads;
    private readonly IReadOnlyList<string> _glossaryTerms;
    private readonly HttpClient _http;

    // The recognizer is not documented as safe for concurrent decodes; serialize like the Whisper path.
    private readonly SemaphoreSlim _transcribeLock = new(1, 1);

    private readonly TaskCompletionSource<string> _backendResolved =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private OfflineRecognizer? _recognizer;
    private volatile bool _ready;
    private volatile bool _disposed;

    /// <param name="inferenceThreads">CPU threads for decoding — the resolved performance-core count.</param>
    /// <param name="glossaryTerms">
    /// Glossary terms to boost as hotwords (see <see cref="ParakeetHotwords"/>). Empty keeps the faster
    /// greedy decoder; any terms switch to beam search, which hotwords require.
    /// </param>
    /// <param name="http">Test seam for the model download; production uses a shared client.</param>
    public ParakeetTranscriptionService(
        IStatusReporter status,
        AppPaths paths,
        ParakeetModel model,
        int inferenceThreads,
        IReadOnlyList<string>? glossaryTerms = null,
        HttpClient? http = null)
    {
        _status = status;
        _paths = paths;
        _model = model;
        _inferenceThreads = Math.Max(1, inferenceThreads);
        _glossaryTerms = glossaryTerms ?? [];
        _http = http ?? DefaultHttp;
    }

    /// <inheritdoc />
    public bool IsReady => _ready;

    /// <inheritdoc />
    public Task<string> BackendDescription => _backendResolved.Task;

    /// <inheritdoc />
    public event EventHandler? ModelReady;

    /// <inheritdoc />
    public event EventHandler<ModelDownloadProgressEventArgs>? DownloadStarted;

    /// <inheritdoc />
    public event EventHandler<ModelDownloadProgressEventArgs>? DownloadProgressChanged;

    /// <inheritdoc />
    public event EventHandler? ModelDownloadFailed;

    /// <inheritdoc />
    public event EventHandler? ModelLoadFailed;

    /// <summary>The directory the model's files live in.</summary>
    internal static string ResolveModelDirectory(AppPaths paths, ParakeetModel model) =>
        Path.Combine(paths.ModelsDirectory, model.DirectoryName);

    /// <summary>
    /// Whether every model file is already on disk at its exact expected size. Size (not hash) is the
    /// check on each launch — re-hashing ~650 MB every startup would cost seconds; the hash is verified
    /// once, at download time, before a file is ever moved into place.
    /// </summary>
    internal static bool IsDownloaded(string directory, ParakeetModel model) =>
        model.Files.All(f =>
        {
            var info = new FileInfo(Path.Combine(directory, f.Name));
            return info.Exists && info.Length == f.SizeBytes;
        });

    /// <inheritdoc />
    public async Task WarmUpAsync()
    {
        if (_disposed || _ready)
        {
            return;
        }

        string directory = ResolveModelDirectory(_paths, _model);

        if (!IsDownloaded(directory, _model))
        {
            _status.Report(TrayIconState.Downloading);
            DownloadStarted?.Invoke(this, new ModelDownloadProgressEventArgs(_model.Id, 0, _model.SizeBytes));
            try
            {
                await DownloadModelAsync(directory);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Parakeet model download failed ({Model})", _model.Id);
                _status.Report(TrayIconState.Idle);
                _backendResolved.TrySetException(ex);
                ModelDownloadFailed?.Invoke(this, EventArgs.Empty);
                return;
            }
        }

        try
        {
            // Native load plus a warm-up decode, both CPU-bound — keep them off the UI thread. The
            // warm-up decode pays ONNX Runtime's first-inference set-up cost here rather than on the
            // user's first press.
            _recognizer = await Task.Run(() =>
            {
                string? hotwordsFile = ParakeetHotwords.Prepare(directory, _glossaryTerms);
                var recognizer = new OfflineRecognizer(BuildConfig(directory, _inferenceThreads, hotwordsFile));
                using OfflineStream stream = recognizer.CreateStream();
                stream.AcceptWaveform(16000, new float[16000]);
                recognizer.Decode(stream);
                return recognizer;
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Parakeet model load failed ({Model})", _model.Id);
            _status.Report(TrayIconState.Idle);
            _backendResolved.TrySetException(ex);
            ModelLoadFailed?.Invoke(this, EventArgs.Empty);
            return;
        }

        int hotwords = ParakeetHotwords.FormatTerms(_glossaryTerms).Count;
        string backend = hotwords > 0
            ? $"CPU (sherpa-onnx, {_inferenceThreads} threads) · {hotwords} glossary {(hotwords == 1 ? "term" : "terms")}"
            : $"CPU (sherpa-onnx, {_inferenceThreads} threads)";
        Log.Information("Parakeet inference backend: {Backend}", backend);
        _backendResolved.TrySetResult(backend);

        _ready = true;
        _status.Report(TrayIconState.Idle);
        Log.Information("Parakeet model ready ({Model})", _model.Id);
        ModelReady?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The sherpa-onnx recognizer configuration for a NeMo TDT transducer in <paramref name="directory"/>.
    /// With a <paramref name="hotwordsFile"/> it decodes with modified beam search (the only decoder
    /// sherpa-onnx applies hotwords in — ~0.4 s slower a clip); without one, greedy search.
    /// </summary>
    internal static OfflineRecognizerConfig BuildConfig(string directory, int threads, string? hotwordsFile = null)
    {
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = 16000;
        config.FeatConfig.FeatureDim = 128; // NeMo Parakeet's mel-bin count
        config.ModelConfig.Transducer.Encoder = Path.Combine(directory, "encoder.int8.onnx");
        config.ModelConfig.Transducer.Decoder = Path.Combine(directory, "decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner = Path.Combine(directory, "joiner.int8.onnx");
        config.ModelConfig.Tokens = Path.Combine(directory, "tokens.txt");
        config.ModelConfig.ModelType = "nemo_transducer";
        config.ModelConfig.NumThreads = threads;
        config.ModelConfig.Provider = "cpu";
        config.ModelConfig.Debug = 0;
        config.DecodingMethod = "greedy_search";

        if (hotwordsFile is not null)
        {
            config.DecodingMethod = "modified_beam_search";
            config.MaxActivePaths = 4;
            config.ModelConfig.ModelingUnit = "bpe";
            config.ModelConfig.BpeVocab = Path.Combine(directory, ParakeetHotwords.BpeVocabFileName);
            config.HotwordsFile = hotwordsFile;
            config.HotwordsScore = ParakeetHotwords.Score;
        }

        return config;
    }

    /// <inheritdoc />
    public async Task<string?> TranscribeAsync(byte[] wav)
    {
        if (!_ready || _recognizer is null)
        {
            return null;
        }

        _status.Report(TrayIconState.Processing);
        try
        {
            return await Task.Run(() => RunTranscription(wav));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Transcription failed");
            return null;
        }
        finally
        {
            _status.Report(TrayIconState.Idle);
        }
    }

    private async Task<string> RunTranscription(byte[] wav)
    {
        await _transcribeLock.WaitAsync();
        try
        {
            var stopwatch = Stopwatch.StartNew();
            float[] samples = ReadSamples(wav);

            using OfflineStream stream = _recognizer!.CreateStream();
            stream.AcceptWaveform(16000, samples);
            _recognizer.Decode(stream);

            string transcript = TranscriptText.EnsureTerminalPunctuation(TranscriptText.Clean(stream.Result.Text));

            // As on the Whisper path: length and duration only at Information (the text can carry
            // passwords/PII and the file sink is unencrypted — CWE-532); raw text at Debug.
            Log.Information(
                "Transcribed {Length} chars in {Milliseconds:F0} ms",
                transcript.Length,
                stopwatch.Elapsed.TotalMilliseconds);
            Log.Debug("Raw transcript: {Transcript}", transcript);
            return transcript;
        }
        finally
        {
            _transcribeLock.Release();
        }
    }

    /// <summary>
    /// Decodes the capture WAV (16 kHz mono 16-bit, from <see cref="Audio.CaptureClip.BuildWav"/>) into
    /// the [-1, 1] float samples sherpa-onnx expects.
    /// </summary>
    internal static float[] ReadSamples(byte[] wav)
    {
        using var reader = new WaveFileReader(new MemoryStream(wav, writable: false));
        ISampleProvider provider = reader.ToSampleProvider();
        float[] samples = new float[reader.SampleCount];
        int total = 0;
        int read;
        while (total < samples.Length && (read = provider.Read(samples, total, samples.Length - total)) > 0)
        {
            total += read;
        }

        return total == samples.Length ? samples : samples[..total];
    }

    /// <summary>
    /// Downloads every missing model file into <paramref name="directory"/>. Each file streams to a
    /// <c>.download</c> temp file while its SHA-256 is computed, is checked against the expected size and
    /// hash, and only then is moved into place — so an interrupted, truncated or tampered download never
    /// leaves a file that later passes the size check and loads.
    /// </summary>
    internal async Task DownloadModelAsync(string directory)
    {
        Log.Information("Downloading Parakeet model {Model} from {Repository}@{Revision}",
            _model.Id, _model.Repository, _model.Revision);
        Directory.CreateDirectory(directory);

        IProgress<long> progress = CreateDownloadProgress();
        long completedBytes = 0;

        foreach (ParakeetModelFile file in _model.Files)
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
                    _model.UrlFor(file), HttpCompletionOption.ResponseHeadersRead);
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

    /// <summary>Throws when a downloaded file's size or (when known) SHA-256 doesn't match the pinned values.</summary>
    internal static void VerifyDownload(ParakeetModelFile file, long actualSize, string actualSha256)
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
    /// Progress reporter throttled like the Whisper path: fires on a ≥1% advance or every ~500 ms, so a
    /// fast download can't spam the tray. Percentage is against the model's total across all files.
    /// </summary>
    private IProgress<long> CreateDownloadProgress()
    {
        var stopwatch = Stopwatch.StartNew();
        int lastPercent = -1;
        long lastReportMs = 0;
        long total = _model.SizeBytes;

        return new Progress<long>(bytesReceived =>
        {
            int percent = (int)Math.Clamp(bytesReceived * 100 / total, 0, 99);
            long elapsed = stopwatch.ElapsedMilliseconds;
            if (percent > lastPercent || elapsed - lastReportMs >= 500)
            {
                lastPercent = percent;
                lastReportMs = elapsed;
                DownloadProgressChanged?.Invoke(
                    this, new ModelDownloadProgressEventArgs(_model.Id, bytesReceived, total));
            }
        });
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
        // A generous ceiling rather than the 100 s default: the encoder alone is ~650 MB.
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Bishop.Flow");
        return client;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _recognizer?.Dispose();
        _recognizer = null;
        _transcribeLock.Dispose();
    }
}
