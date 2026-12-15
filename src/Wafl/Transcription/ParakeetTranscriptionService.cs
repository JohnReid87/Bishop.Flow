using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using Wafl.Infrastructure;
using Wafl.Tray;
using NAudio.Wave;
using Serilog;
using SherpaOnnx;

namespace Wafl.Transcription;

/// <summary>
/// Turns an in-memory WAV into text with an NVIDIA Parakeet model running through sherpa-onnx, on the
/// CPU or (for <see cref="ParakeetModel.Gpu"/>) an NVIDIA GPU. A first run downloads the model (file
/// by file, size- and SHA-256-verified, from a pinned Hugging Face revision) into
/// <see cref="AppPaths.ModelsDirectory"/>, the recognizer is then loaded once and held warm, and each
/// press decodes against it without paying the load cost.
/// </summary>
/// <remarks>
/// sherpa-onnx's NuGet package is CPU-only. The GPU model needs the CUDA runtime <c>install.ps1</c>
/// places beside the exe (see <see cref="GpuRuntime"/>) and is only offered when it's there.
/// </remarks>
internal sealed class ParakeetTranscriptionService : ILocalTranscriptionService
{
    /// <summary>
    /// Hypotheses beam search keeps at each step when the glossary is on. On the GPU each decoder call
    /// costs more than its work, so the GPU keeps 2: in a Dec 2026 bench that halved the glossary's time
    /// with no accuracy lost, while on the CPU narrowing to 2 lost a little and gained less.
    /// </summary>
    internal static int BeamWidthFor(ParakeetModel model) => model.UsesGpu ? 2 : 4;

    private static readonly HttpClient DefaultHttp = CreateHttpClient();

    private readonly IStatusReporter _status;
    private readonly AppPaths _paths;
    private readonly ParakeetModel _model;
    private readonly int _inferenceThreads;
    private readonly int _beamWidth;
    // The glossary boosted as hotwords. Replaced by SetGlossaryAsync; read only under _reloadLock.
    private IReadOnlyList<string> _glossaryTerms;

    // The hotwords the loaded recognizer was built with, swapped together with it under the
    // transcribe lock, so repeat-collapsing always matches the recognizer that produced the text.
    private IReadOnlyList<string> _activeHotwords = [];
    private readonly HttpClient _http;

    // The recognizer is not documented as safe for concurrent decodes, so decodes are serialised.
    private readonly SemaphoreSlim _transcribeLock = new(1, 1);

    // Serialises recognizer builds (warm-up and glossary swaps), so two quick toggles can't race to
    // write the hotword files or swap recognizers out of order.
    private readonly SemaphoreSlim _reloadLock = new(1, 1);

    private readonly TaskCompletionSource<string> _backendResolved =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private OfflineRecognizer? _recognizer;
    private volatile bool _ready;
    private volatile bool _disposed;

    // The last dictation's decoded stream, kept rather than disposed so TakeLastWords can read how sure
    // the model was of each word after the paste, off the dictation path. Only ever touched under
    // _transcribeLock, and dropped when the recognizer it came from is swapped out or disposed.
    private OfflineStream? _lastDecode;

    /// <param name="inferenceThreads">
    /// CPU threads for decoding (see <see cref="ResolveInferenceThreads"/>). On the GPU they run only
    /// the few operations CUDA doesn't take.
    /// </param>
    /// <param name="glossaryTerms">
    /// Glossary terms to boost as hotwords (see <see cref="ParakeetHotwords"/>). Empty keeps the faster
    /// greedy decoder; any terms switch to beam search, which hotwords require.
    /// </param>
    /// <param name="http">Test seam for the model download; production uses a shared client.</param>
    /// <param name="beamWidth">
    /// Hypotheses beam search keeps; null uses <see cref="BeamWidthFor"/>. Only the benchmark sets it.
    /// </param>
    public ParakeetTranscriptionService(
        IStatusReporter status,
        AppPaths paths,
        ParakeetModel model,
        int inferenceThreads,
        IReadOnlyList<string>? glossaryTerms = null,
        HttpClient? http = null,
        int? beamWidth = null)
    {
        _beamWidth = Math.Max(1, beamWidth ?? BeamWidthFor(model));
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

    /// <summary>
    /// The ONNX Runtime CUDA options file, written beside the GPU model. sherpa-onnx reads it from a
    /// <c>cuda:&lt;path&gt;</c> provider string.
    /// </summary>
    internal const string CudaOptionsFileName = "cuda-options.txt";

    /// <summary>
    /// The CUDA provider options. ONNX Runtime's default layout for a 1-D convolution sends Parakeet's
    /// depthwise convolutions down a cuDNN path that costs ~60 ms each, ~1.4 s a clip whatever its
    /// length; padding them to 2-D cuts a short clip from ~1.5 s to ~0.14 s. Growing the memory arena
    /// only by what's requested, rather than doubling it, keeps long clips from filling the card: in
    /// the benchmark it cut the 90th-percentile time for 120 s clips from 3.9 s to 1.3 s.
    /// </summary>
    internal const string CudaOptions = "cudnn_conv1d_pad_to_nc1d=1\narena_extend_strategy=kSameAsRequested\n";

    /// <summary>
    /// The CPU thread count to decode on: the configured override when positive, otherwise the
    /// detected performance-core count on a hybrid CPU, falling back to the logical processor count.
    /// </summary>
    internal static int ResolveInferenceThreads(int configured, int? detectedPerformanceCores)
    {
        if (configured > 0)
        {
            return configured;
        }

        int resolved = detectedPerformanceCores is int cores && cores > 0
            ? cores
            : Environment.ProcessorCount;
        return Math.Max(1, resolved);
    }

    /// <summary>The directory the model's files live in.</summary>
    internal static string ResolveModelDirectory(AppPaths paths, ParakeetModel model) =>
        Path.Combine(paths.ModelsDirectory, model.DirectoryName);

    /// <summary>
    /// Whether every model file is already on disk at its exact expected size. Size (not hash) is the
    /// check on each launch — re-hashing hundreds of MB every startup would cost seconds; the hash is verified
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

        await WarmUpCoreAsync(allowRepair: true);
    }

    /// <summary>
    /// Downloads any missing files, then loads the recognizer. When the load fails and
    /// <paramref name="allowRepair"/> is set, the model files are hash-checked: the startup check only
    /// compares sizes, so a damaged file of the right size would otherwise fail every launch (and
    /// survive a reinstall, which never touches the models folder). Damaged files are deleted and the
    /// warm-up runs once more, downloading them again.
    /// </summary>
    private async Task WarmUpCoreAsync(bool allowRepair)
    {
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
            // Native load plus a warm-up decode, both slow — keep them off the UI thread. The warm-up
            // decode pays ONNX Runtime's first-inference set-up cost (and CUDA's) here rather than on
            // the user's first press.
            await _reloadLock.WaitAsync();
            try
            {
                IReadOnlyList<string> terms = _glossaryTerms;
                _recognizer = await Task.Run(() => LoadRecognizer(directory, terms));
                _activeHotwords = ParakeetHotwords.FormatTerms(terms);
            }
            finally
            {
                _reloadLock.Release();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Parakeet model load failed ({Model})", _model.Id);

            if (allowRepair && !_disposed)
            {
                IReadOnlyList<string> removed = await Task.Run(() => RemoveDamagedFiles(directory, _model));
                if (removed.Count > 0)
                {
                    Log.Warning(
                        "Removed damaged Parakeet model files ({Files}); downloading them again",
                        string.Join(", ", removed));
                    await WarmUpCoreAsync(allowRepair: false);
                    return;
                }
            }

            _status.Report(TrayIconState.Idle);
            _backendResolved.TrySetException(ex);
            ModelLoadFailed?.Invoke(this, EventArgs.Empty);
            return;
        }

        string backend = _model.UsesGpu ? "NVIDIA GPU (CUDA)" : $"CPU ({_inferenceThreads} threads)";
        Log.Information("Parakeet inference backend: {Backend}", backend);
        _backendResolved.TrySetResult(backend);

        _ready = true;
        _status.Report(TrayIconState.Idle);
        Log.Information("Parakeet model ready ({Model})", _model.Id);
        ModelReady?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Deletes every model file in <paramref name="directory"/> whose size or SHA-256 doesn't match the
    /// pinned values, and returns their names. Files without a pinned hash are checked by size only;
    /// missing files are skipped (the download step fetches them). Hashing the encoder takes seconds,
    /// so this runs only after a failed load, never on a normal start.
    /// </summary>
    internal static IReadOnlyList<string> RemoveDamagedFiles(string directory, ParakeetModel model)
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

    private static string HashFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>
    /// Loads a recognizer with <paramref name="terms"/> as hotwords (none: greedy decoding) and runs one
    /// silent decode, so ONNX Runtime's first-inference set-up is paid here rather than on a press.
    /// Slow; call off the UI thread.
    /// </summary>
    private OfflineRecognizer LoadRecognizer(string directory, IReadOnlyList<string> terms)
    {
        string? hotwordsFile = ParakeetHotwords.Prepare(directory, terms);
        if (_model.UsesGpu)
        {
            File.WriteAllText(Path.Combine(directory, CudaOptionsFileName), CudaOptions);
        }

        var recognizer = new OfflineRecognizer(BuildConfig(directory, _model, _inferenceThreads, hotwordsFile, _beamWidth));
        using OfflineStream stream = recognizer.CreateStream();
        stream.AcceptWaveform(16000, new float[16000]);
        recognizer.Decode(stream);
        return recognizer;
    }

    /// <inheritdoc />
    /// <remarks>
    /// sherpa-onnx reads hotwords only when a recognizer is created, so this builds a replacement in the
    /// background (a few seconds) while the current one keeps serving presses, then swaps it in. If the
    /// rebuild fails the current recognizer stays, and the failure is logged.
    /// </remarks>
    public async Task<bool> SetGlossaryAsync(IReadOnlyList<string> terms)
    {
        await _reloadLock.WaitAsync();
        try
        {
            _glossaryTerms = terms;
            if (!_ready || _disposed)
            {
                return true; // not warm yet: warm-up loads with the new terms
            }

            string directory = ResolveModelDirectory(_paths, _model);
            OfflineRecognizer? fresh = await Task.Run(() => LoadRecognizer(directory, terms));

            OfflineRecognizer? old = null;
            try
            {
                await _transcribeLock.WaitAsync();
                try
                {
                    if (!_disposed)
                    {
                        // Its stream belongs to the recognizer about to be disposed.
                        _lastDecode?.Dispose();
                        _lastDecode = null;
                        old = _recognizer;
                        _recognizer = fresh;
                        _activeHotwords = ParakeetHotwords.FormatTerms(terms);
                        fresh = null;
                    }
                }
                finally
                {
                    _transcribeLock.Release();
                }
            }
            finally
            {
                fresh?.Dispose(); // only still set if it was never swapped in
            }

            old?.Dispose();
            Log.Information(
                "Parakeet glossary replaced ({Terms} hotwords)", ParakeetHotwords.FormatTerms(terms).Count);
            return true;
        }
        catch (Exception ex)
        {
            // Shutting down mid-swap disposes the transcribe lock under us; that isn't a failure.
            if (_disposed)
            {
                Log.Debug(ex, "Parakeet glossary swap abandoned at shutdown");
            }
            else
            {
                Log.Error(ex, "Parakeet glossary swap failed; keeping the previous glossary");
            }

            return false;
        }
        finally
        {
            _reloadLock.Release();
        }
    }

    /// <summary>
    /// The sherpa-onnx recognizer configuration for <paramref name="model"/>'s files in
    /// <paramref name="directory"/>. With a <paramref name="hotwordsFile"/> it decodes with modified
    /// beam search, the only decoder sherpa-onnx applies hotwords in; without one, greedy search. Beam
    /// search makes many small decoder calls, so it costs more the longer the clip, and far more on
    /// the GPU, where each call's overhead outweighs its work.
    /// </summary>
    internal static OfflineRecognizerConfig BuildConfig(
        string directory, ParakeetModel model, int threads, string? hotwordsFile = null, int? beamWidth = null)
    {
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = 16000;
        config.FeatConfig.FeatureDim = 128; // NeMo Parakeet's mel-bin count
        config.ModelConfig.Transducer.Encoder = Path.Combine(directory, model.Encoder);
        config.ModelConfig.Transducer.Decoder = Path.Combine(directory, model.Decoder);
        config.ModelConfig.Transducer.Joiner = Path.Combine(directory, model.Joiner);
        config.ModelConfig.Tokens = Path.Combine(directory, ParakeetModel.Tokens);
        config.ModelConfig.ModelType = "nemo_transducer";
        config.ModelConfig.NumThreads = threads;
        config.ModelConfig.Provider = model.UsesGpu
            ? "cuda:" + Path.Combine(directory, CudaOptionsFileName)
            : "cpu";
        config.ModelConfig.Debug = 0;
        config.DecodingMethod = "greedy_search";

        if (hotwordsFile is not null)
        {
            config.DecodingMethod = "modified_beam_search";
            config.MaxActivePaths = beamWidth ?? BeamWidthFor(model);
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

    /// <summary>
    /// Transcribes like <see cref="TranscribeAsync"/>, and also returns how sure the model was of each
    /// word (see <see cref="WordConfidence"/>); <c>null</c> when the model isn't ready. Used by the
    /// benchmark's <c>uncertain</c> command; dictation doesn't pay for it.
    /// </summary>
    internal async Task<(string Text, IReadOnlyList<ScoredWord> Words)?> TranscribeScoredAsync(byte[] wav)
    {
        if (!_ready || _recognizer is null)
        {
            return null;
        }

        IReadOnlyList<ScoredWord> words = [];
        string text = await Task.Run(() => RunTranscription(wav, stream => words = WordConfidence.FromResultJson(SherpaResultJson.Read(stream))));
        return (text, words);
    }

    /// <summary>
    /// How sure the model was of each word of the last transcription, read from its kept decode, which is
    /// then let go: so a second call, or a call after a glossary swap, returns <c>null</c>. Blocks briefly
    /// on the transcription lock, so call it off the UI thread, after the paste (see
    /// <see cref="Suggestions.IUnsureWordRecorder"/>).
    /// </summary>
    public IReadOnlyList<ScoredWord>? TakeLastWords()
    {
        if (_disposed)
        {
            return null;
        }

        try
        {
            _transcribeLock.Wait();
        }
        catch (ObjectDisposedException)
        {
            return null; // shut down meanwhile
        }

        try
        {
            using OfflineStream? stream = _lastDecode;
            _lastDecode = null;
            return stream is null ? null : WordConfidence.FromResultJson(SherpaResultJson.Read(stream));
        }
        finally
        {
            _transcribeLock.Release();
        }
    }

    private async Task<string> RunTranscription(byte[] wav, Action<OfflineStream>? inspect = null)
    {
        await _transcribeLock.WaitAsync();
        try
        {
            var stopwatch = Stopwatch.StartNew();
            float[] samples = ReadSamples(wav);

            OfflineStream stream = _recognizer!.CreateStream();
            string transcript;
            try
            {
                stream.AcceptWaveform(16000, samples);
                _recognizer.Decode(stream);
                inspect?.Invoke(stream);
                transcript = TranscriptText.EnsureTerminalPunctuation(TranscriptText.Clean(
                    ParakeetHotwords.CollapseRepeats(stream.Result.Text, _activeHotwords)));
            }
            catch
            {
                stream.Dispose();
                throw;
            }

            // Kept for TakeLastWords instead of disposed; the previous one goes now.
            _lastDecode?.Dispose();
            _lastDecode = stream;

            // Length and duration only at Information (the text can carry passwords/PII and the file
            // sink is unencrypted — CWE-532); raw text at Debug.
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
    /// Throttled progress reporter: fires on a ≥1% advance or every ~500 ms, so a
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
        // A generous ceiling rather than the 100 s default: the GPU model's encoder weights are 2.4 GB.
        var client = new HttpClient { Timeout = TimeSpan.FromHours(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Wafl");
        return client;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lastDecode?.Dispose();
        _lastDecode = null;
        _recognizer?.Dispose();
        _recognizer = null;
        _transcribeLock.Dispose();
    }
}
