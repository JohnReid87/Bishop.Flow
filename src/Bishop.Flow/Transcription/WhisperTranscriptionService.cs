using System.Diagnostics;
using System.IO;
using System.Text;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Tray;
using Serilog;
using Whisper.net;
using Whisper.net.Ggml;
using Whisper.net.LibraryLoader;

namespace Bishop.Flow.Transcription;

/// <summary>
/// Turns an in-memory WAV into raw text with a local Whisper model. The model is loaded once at
/// startup and held warm in <see cref="_factory"/>, alongside a reusable <see cref="_processor"/>,
/// so each press transcribes without paying the model-load or builder cost. A first-ever run with no cached model
/// downloads it into <see cref="AppPaths.ModelsDirectory"/> off the UI thread, driving the tray
/// to <see cref="TrayIconState.Downloading"/>; an offline first run raises
/// <see cref="ModelDownloadFailed"/> and leaves nothing on disk so the next launch retries.
/// </summary>
/// <remarks>
/// Constructed and warmed on the WPF UI thread: the download is async I/O and the model load is
/// pushed to a background thread via <see cref="Task.Run{TResult}(Func{TResult})"/>, so the tray
/// stays responsive while a large model is pulled or loaded. Tray transitions therefore resume on
/// the UI thread. The native inference in <see cref="TranscribeAsync"/> is likewise offloaded.
/// </remarks>
internal sealed class WhisperTranscriptionService : ITranscriptionService, IDisposable
{
    private readonly IStatusReporter _status;
    private readonly AppPaths _paths;
    private readonly WhisperModel _model;
    private readonly string? _initialPrompt;

    /// <summary>
    /// The configured inference backend. <see cref="WhisperBackend.Auto"/> keeps the full probe order;
    /// a forced value pins the <see cref="RuntimeOptions.RuntimeLibraryOrder"/> before the native load.
    /// </summary>
    private readonly WhisperBackend _backend;

    /// <summary>
    /// Threads Whisper's CPU inference runs on. Whisper scales with fast physical cores, so this is
    /// resolved from the configured setting (a performance-core-aware auto default, or an explicit
    /// override) rather than a fixed fraction of the logical count. See <see cref="ResolveInferenceThreads"/>.
    /// </summary>
    private readonly int _inferenceThreads;

    /// <summary>
    /// Whether decoding uses beam search (<see cref="BeamSize"/> candidates) rather than greedy. Beam
    /// search costs some latency but recovers ambiguous audio — fast or mumbled speech — markedly better,
    /// because it can back out of an early wrong word instead of committing to it.
    /// </summary>
    private readonly bool _beamSearch;

    /// <summary>Beam width when beam search is on — whisper.cpp's and OpenAI's reference default.</summary>
    internal const int BeamSize = 5;

    // The warm processor is reused across presses; ProcessAsync is not safe to call concurrently,
    // so serialize it in case a second capture finishes while a prior one is still transcribing.
    private readonly SemaphoreSlim _transcribeLock = new(1, 1);

    // Completes with the runtime Whisper.net actually loaded once warm-up finishes, or faults if
    // warm-up fails. Runs continuations asynchronously so a UI-thread awaiter (the settings window)
    // never has its continuation invoked inline on the background warm-up thread.
    private readonly TaskCompletionSource<RuntimeLibrary?> _backendResolved =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private WhisperFactory? _factory;
    private IWhisperProcessor? _processor;
    // Written on the warm-up/dispose threads and read on the keyboard-hook and capture threads, so
    // both must be volatile or an off-thread reader can see a stale value — a dead PTT (missed _ready)
    // or native inference racing disposal (missed _disposed).
    private volatile bool _ready;
    private volatile bool _disposed;

    /// <summary>Whether the model is loaded and ready to transcribe. PTT stays inert until true.</summary>
    public bool IsReady => _ready;

    /// <summary>
    /// Completes with the inference backend Whisper.net loaded once <see cref="WarmUpAsync"/> succeeds,
    /// or faults if warm-up fails. Starts incomplete, so an observer (the settings window) can await it
    /// and update its display in place whether it opens before or after warm-up resolves.
    /// </summary>
    public Task<RuntimeLibrary?> BackendResolved => _backendResolved.Task;

    /// <summary>Raised once the model is loaded and warm.</summary>
    public event EventHandler? ModelReady;

    /// <summary>Raised when a background model download begins, carrying the model's approximate total size.</summary>
    public event EventHandler<ModelDownloadProgressEventArgs>? DownloadStarted;

    /// <summary>
    /// Raised as a background model download advances, throttled to a &gt;=1% advance or ~500 ms so the
    /// tray tooltip can't thrash. Bytes received are clamped against the model's approximate total.
    /// </summary>
    public event EventHandler<ModelDownloadProgressEventArgs>? DownloadProgressChanged;

    /// <summary>Raised when the first-run model download fails (typically: offline).</summary>
    public event EventHandler? ModelDownloadFailed;

    /// <summary>Raised when the on-disk model is present but fails to load (typically: corrupt/truncated file).</summary>
    public event EventHandler? ModelLoadFailed;

    /// <param name="initialPrompt">
    /// Optional Whisper initial prompt (typically the glossary) used to bias decoding toward known
    /// spellings. A <c>null</c> or blank value leaves the prompt unset.
    /// </param>
    /// <param name="inferenceThreads">
    /// The already-resolved CPU inference thread count (see <see cref="ResolveInferenceThreads"/>).
    /// <c>null</c> — used by tests that don't exercise threading — auto-resolves without P-core
    /// detection, landing on the logical processor count.
    /// </param>
    /// <param name="backend">
    /// The configured inference backend; <c>null</c> (the default) uses <see cref="WhisperBackend.Auto"/>,
    /// keeping today's full <c>CUDA → Vulkan → CPU</c> probe order.
    /// </param>
    /// <param name="beamSearch">
    /// Decode with beam search instead of greedy sampling. Off by default here so tests stay on the
    /// cheap path; the app passes the persisted setting, which defaults on.
    /// </param>
    public WhisperTranscriptionService(
        IStatusReporter status, AppPaths paths, WhisperModel model,
        string? initialPrompt = null, int? inferenceThreads = null, WhisperBackend? backend = null,
        bool beamSearch = false)
    {
        _beamSearch = beamSearch;
        _status = status;
        _paths = paths;
        _model = model;
        _initialPrompt = initialPrompt;
        _inferenceThreads = inferenceThreads ?? ResolveInferenceThreads(0, null);
        _backend = backend ?? WhisperBackend.Default;
    }

    /// <summary>
    /// Resolves the CPU inference thread count. A positive <paramref name="configured"/> value is an
    /// explicit user override, used verbatim. Otherwise (the <c>0</c>/auto sentinel) it resolves to
    /// <paramref name="detectedPerformanceCores"/> — the performance-core count on hybrid CPUs —
    /// falling back to <see cref="Environment.ProcessorCount"/> when detection failed (<c>null</c>)
    /// or returned a nonsensical value. Never returns below one.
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

    /// <summary>
    /// Test-only constructor that injects an already-warm processor, so the disposal path can be
    /// exercised without loading a native GGML model — no test warms a real model, so without this
    /// seam <see cref="_processor"/> is always null and its disposal is never reached.
    /// </summary>
    internal WhisperTranscriptionService(
        IStatusReporter status, AppPaths paths, WhisperModel model, IWhisperProcessor processor)
        : this(status, paths, model)
    {
        _processor = processor;
    }

    /// <summary>The on-disk path the cached model lives at for the given model.</summary>
    internal static string ResolveModelPath(AppPaths paths, WhisperModel model) =>
        Path.Combine(paths.ModelsDirectory, model.FileName);

    /// <summary>
    /// Joins Whisper's per-segment text into a single raw transcript. Segments arrive with
    /// leading spaces, so a plain concatenation followed by a trim yields natural spacing.
    /// A leading run of whitespace, full stops, commas, ellipses and dialogue dashes is then
    /// stripped: Whisper occasionally prefixes a stray '.' or ',' (or an ellipsis) when the start of
    /// speech is clipped by a slightly-late capture, or a subtitle-style "- " speaker-turn dash, and
    /// nothing else removes it.
    /// </summary>
    internal static string CombineSegments(IEnumerable<string> segments)
    {
        var builder = new StringBuilder();
        foreach (string segment in segments)
        {
            builder.Append(segment);
        }

        return StripLeadingSentencePunctuation(builder.ToString().Trim());
    }

    /// <summary>
    /// Drops a leading run of whitespace, full stops, commas, ellipses and dialogue dashes from a
    /// transcript while leaving an intentional leading letter, digit, currency symbol, quote or bracket
    /// untouched. A transcript that is nothing but such punctuation collapses to an empty string.
    /// </summary>
    /// <remarks>
    /// The dash case comes from Whisper's subtitle training data, where a line opening with "- " marks
    /// a speaker turn: an unprompted clip often comes back as "- Hello…". A dash is only stripped when
    /// whitespace (or the end of the text) follows it, so a dictated negative number ("-5 degrees")
    /// survives.
    /// </remarks>
    private static string StripLeadingSentencePunctuation(string transcript)
    {
        int start = 0;
        while (start < transcript.Length && IsLeadingStrippable(transcript, start))
        {
            start++;
        }

        // Stryker disable once all : transcript[0..] is value-identical to transcript (equivalent mutant)
        return start == 0 ? transcript : transcript[start..];
    }

    private static bool IsLeadingStrippable(string transcript, int index)
    {
        char c = transcript[index];
        if (char.IsWhiteSpace(c) || c is '.' or ',' or '…')
        {
            return true;
        }

        return IsDash(c) && (index + 1 == transcript.Length || char.IsWhiteSpace(transcript[index + 1]));
    }

    private static bool IsDash(char c) => c is '-' or '–' or '—';

    /// <summary>
    /// Ensures the model is on disk (downloading it on a cache miss) and loads it warm. Safe to
    /// fire-and-forget from startup: failures are logged and surfaced via <see cref="ModelDownloadFailed"/>
    /// or <see cref="ModelLoadFailed"/> rather than thrown. A no-op once already ready.
    /// </summary>
    public async Task WarmUpAsync()
    {
        if (_disposed || _ready)
        {
            return;
        }

        string modelPath = ResolveModelPath(_paths, _model);

        if (!File.Exists(modelPath))
        {
            _status.Report(TrayIconState.Downloading);
            DownloadStarted?.Invoke(this, new ModelDownloadProgressEventArgs(_model.Id, 0, _model.SizeBytes));
            try
            {
                await DownloadModelAsync(_model, modelPath, CreateDownloadProgress());
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Whisper model download failed");
                _status.Report(TrayIconState.Idle);
                _backendResolved.TrySetException(ex);
                ModelDownloadFailed?.Invoke(this, EventArgs.Empty);
                return;
            }
        }

        // Probe backends in the configured backend's order: Auto keeps CUDA → Vulkan → CPU (NVIDIA
        // boxes keep CUDA, GPU-less machines fall through to the Intel/AMD iGPU via Vulkan, CPU stays
        // the guaranteed fallback), while a forced backend pins its own choice ahead of CPU so a broken
        // GPU backend can be sidestepped. RuntimeOptions is process-global and read during the native
        // load, so set it once before FromPath triggers that load.
        RuntimeOptions.RuntimeLibraryOrder = _backend.ResolveLibraryOrder();

        // Loading the model into memory is CPU-bound; offload it so the UI thread stays free.
        // FromPath triggers the native load, during which Whisper.net selects a backend by walking
        // RuntimeLibraryOrder above and using the first that loads. A corrupt or
        // truncated model surfaces lazily — FromPath succeeds and the load only fails when the factory
        // is first used (CreateBuilder) — so the whole load-and-build is guarded together. On failure
        // surface it like a download failure rather than leaving the warm-up task faulted and PTT
        // silently inert.
        try
        {
            _factory = await Task.Run(() => WhisperFactory.FromPath(modelPath));

            // Capture the backend the native load selected — RuntimeOptions.LoadedLibrary is process
            // state, so read it once here and reuse it for the log, the redist warning, and the
            // resolved-backend value the settings window observes.
            RuntimeLibrary? loadedLibrary = RuntimeOptions.LoadedLibrary;

            Log.Information(
                "Whisper inference backend: {Backend} ({Threads} CPU threads, {Decoding} decoding)",
                WhisperBackendDiagnostics.DescribeBackend(loadedLibrary),
                _inferenceThreads,
                _beamSearch ? $"beam search ({BeamSize})" : "greedy");

            // When the user pinned a GPU backend that failed to load and CPU took over, name the
            // requested backend so the log explains the fallback (the settings readout shows what
            // actually loaded). No-op for Auto or a load that landed on the requested backend.
            string? fallbackWarning = WhisperBackendDiagnostics.DescribeForcedBackendFallback(_backend, loadedLibrary);
            if (fallbackWarning is not null)
            {
                Log.Warning("{ForcedBackendWarning}", fallbackWarning);
            }

            // A CPU load on a machine with an NVIDIA GPU means the CUDA redist DLLs are missing — warn
            // with the exact fix rather than silently running slow. The nvidia-smi probe only runs on
            // the CPU path, so machines that already loaded a GPU backend pay nothing. It runs on a
            // background thread because this continuation resumes on the UI thread: nvidia-smi can block
            // for seconds (or hang) when the driver is busy, and doing it inline would freeze the tray
            // and the push-to-talk keyboard hook, which share this thread's message pump.
            if (loadedLibrary == RuntimeLibrary.Cpu)
            {
                string? redistWarning = await Task.Run(
                    () => WhisperBackendDiagnostics.DescribeMissingCudaRedist(
                        RuntimeLibrary.Cpu, WhisperBackendDiagnostics.NvidiaGpuPresent()));
                if (redistWarning is not null)
                {
                    Log.Warning("{CudaRedistWarning}", redistWarning);
                }
            }

            // Build the processor once here and reuse it for every press, rather than paying the
            // builder cost on each transcription.
            WhisperProcessorBuilder builder = _factory.CreateBuilder()
                .WithLanguage("en")
                .WithThreads(_inferenceThreads);

            // Greedy is fastest; beam search trades some latency for noticeably better recovery on
            // fast or mumbled speech. Configurable so the two can be compared on real dictation.
            builder = _beamSearch
                ? builder.WithBeamSearchSamplingStrategy(beam => beam.WithBeamSize(BeamSize))
                : builder.WithGreedySamplingStrategy();

            // The glossary prompt biases decoding toward known spellings (e.g. "CQRS", "MediatR"). Only
            // applied when present, so an empty glossary leaves Whisper's default unprimed behaviour.
            if (!string.IsNullOrWhiteSpace(_initialPrompt))
            {
                builder = builder.WithPrompt(_initialPrompt);
            }

            // Token timestamps stay off (the default) — we only need the text. Wrapped in an adapter
            // so the sealed native processor sits behind the IWhisperProcessor test seam.
            _processor = new WhisperProcessorAdapter(builder.Build());

            // The model is fully loaded and built — publish the backend so an observer awaiting
            // BackendResolved can display it.
            _backendResolved.TrySetResult(loadedLibrary);
        }
        catch (Exception ex)
        {
            // Stryker disable once all : diagnostic Log.Error side-effect with no observable output through the public API (equivalent mutant)
            Log.Error(ex, "Whisper model load failed ({Model})", _model.Id);
            _status.Report(TrayIconState.Idle);
            _backendResolved.TrySetException(ex);
            ModelLoadFailed?.Invoke(this, EventArgs.Empty);
            return;
        }

        _ready = true;
        _status.Report(TrayIconState.Idle);
        Log.Information("Whisper model ready ({Model})", _model.Id);
        ModelReady?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Transcribes an in-memory WAV to raw text, driving the tray to
    /// <see cref="TrayIconState.Processing"/> for the duration. Returns <c>null</c> if the model
    /// is not ready or transcription fails. The native inference runs off the UI thread.
    /// </summary>
    public async Task<string?> TranscribeAsync(byte[] wav)
    {
        if (!_ready || _processor is null)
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
        // Reads the WAV straight from memory — no disk write-then-reopen. The warm processor is
        // serialized so overlapping presses can't drive a single non-reentrant processor at once.
        await _transcribeLock.WaitAsync();
        try
        {
            var stopwatch = Stopwatch.StartNew();
            using var audio = new MemoryStream(wav, writable: false);

            var segments = new List<string>();
            await foreach (SegmentData segment in _processor!.ProcessAsync(audio))
            {
                segments.Add(segment.Text);
            }

            string transcript = CombineSegments(segments);
            // Keep the transcript text out of the Information sink: it lands in an unencrypted
            // on-disk log and can carry passwords/PII (CWE-532). Length/duration stay for
            // troubleshooting; the raw text is available at Debug when explicitly enabled.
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
    /// Builds the throttled <see cref="IProgress{T}"/> that drives <see cref="DownloadProgressChanged"/>.
    /// Reports only when the percentage advances by at least 1% or ~500 ms has elapsed since the last
    /// report, so a fast download can't spam the event (and the tray repaint behind it). Percentage is
    /// derived against the model's approximate total, so the caller clamps it for display. Constructed
    /// on the warm-up thread, so <see cref="Progress{T}"/> marshals callbacks to that context.
    /// </summary>
    internal IProgress<long> CreateDownloadProgress()
    {
        var stopwatch = Stopwatch.StartNew();
        return CreateDownloadProgress(() => stopwatch.ElapsedMilliseconds);
    }

    /// <summary>
    /// The throttle body with an injectable elapsed-milliseconds clock, so the ~500 ms time arm can be
    /// driven deterministically in tests without leaning on wall-clock sleeps. Production calls the
    /// parameterless overload, which supplies a real <see cref="Stopwatch"/>.
    /// </summary>
    internal IProgress<long> CreateDownloadProgress(Func<long> elapsedMs)
    {
        int lastPercent = -1;
        long lastReportMs = 0;

        return new Progress<long>(bytesReceived =>
        {
            long total = _model.SizeBytes;
            int percent = total > 0 ? (int)Math.Clamp(bytesReceived * 100 / total, 0, 99) : 0;
            long elapsed = elapsedMs();

            if (percent > lastPercent || elapsed - lastReportMs >= 500)
            {
                lastPercent = percent;
                lastReportMs = elapsed;
                DownloadProgressChanged?.Invoke(
                    this, new ModelDownloadProgressEventArgs(_model.Id, bytesReceived, total));
            }
        });
    }

    private static async Task DownloadModelAsync(WhisperModel model, string modelPath, IProgress<long>? progress)
    {
        Log.Information("Downloading Whisper model {Model}", model.Id);

        using Stream modelStream = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(model.GgmlType, model.Quantization);

        // Write to a temp file and move on success, so an interrupted or offline download never
        // leaves a partial file that later looks like a valid cached model.
        string tempPath = modelPath + ".download";
        await using (FileStream fileWriter = File.Create(tempPath))
        {
            await CopyWithProgressAsync(modelStream, fileWriter, progress);
        }

        File.Move(tempPath, modelPath, overwrite: true);
        Log.Information("Whisper model downloaded to {Path}", modelPath);
    }

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="destination"/> in chunks, reporting the
    /// running byte count to <paramref name="progress"/> after each write. The Whisper.net downloader
    /// hands back a bare stream with no length, so a counting copy loop is the only way to surface
    /// progress — a plain <c>CopyToAsync</c> would report nothing until it finished.
    /// </summary>
    internal static async Task CopyWithProgressAsync(Stream source, Stream destination, IProgress<long>? progress)
    {
        byte[] buffer = new byte[81920]; // The framework CopyToAsync default; large enough to keep syscall overhead low.
        long totalRead = 0;
        int read;
        while ((read = await source.ReadAsync(buffer)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read));
            totalRead += read;
            progress?.Report(totalRead);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _processor?.Dispose();
        _processor = null;
        _factory?.Dispose();
        _factory = null;
        _transcribeLock.Dispose();
    }

    /// <summary>
    /// Adapts the sealed native <see cref="WhisperProcessor"/> to <see cref="IWhisperProcessor"/> so
    /// the warm processor can be substituted in tests. A thin pass-through: it owns the processor and
    /// forwards transcription and disposal straight to it.
    /// </summary>
    private sealed class WhisperProcessorAdapter(WhisperProcessor processor) : IWhisperProcessor
    {
        public IAsyncEnumerable<SegmentData> ProcessAsync(Stream audio, CancellationToken cancellationToken = default) =>
            processor.ProcessAsync(audio, cancellationToken);

        public void Dispose() => processor.Dispose();
    }
}
