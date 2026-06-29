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
public sealed class WhisperTranscriptionService : IDisposable
{
    /// <summary>
    /// Whisper inference threads. Whisper scales with physical cores, not logical ones, so half
    /// the logical count is a sane default on hyperthreaded CPUs without starving the rest of the app.
    /// </summary>
    private static readonly int InferenceThreads = Math.Max(1, Environment.ProcessorCount / 2);

    private readonly TrayIconStateMachine _trayState;
    private readonly AppPaths _paths;
    private readonly WhisperModel _model;
    private readonly string? _initialPrompt;

    // The warm processor is reused across presses; ProcessAsync is not safe to call concurrently,
    // so serialize it in case a second capture finishes while a prior one is still transcribing.
    private readonly SemaphoreSlim _transcribeLock = new(1, 1);

    private WhisperFactory? _factory;
    private WhisperProcessor? _processor;
    private bool _ready;
    private bool _disposed;

    /// <summary>Whether the model is loaded and ready to transcribe. PTT stays inert until true.</summary>
    public bool IsReady => _ready;

    /// <summary>Raised once the model is loaded and warm.</summary>
    public event EventHandler? ModelReady;

    /// <summary>Raised when the first-run model download fails (typically: offline).</summary>
    public event EventHandler? ModelDownloadFailed;

    /// <param name="initialPrompt">
    /// Optional Whisper initial prompt (typically the glossary) used to bias decoding toward known
    /// spellings. A <c>null</c> or blank value leaves the prompt unset.
    /// </param>
    public WhisperTranscriptionService(
        TrayIconStateMachine trayState, AppPaths paths, WhisperModel model, string? initialPrompt = null)
    {
        _trayState = trayState;
        _paths = paths;
        _model = model;
        _initialPrompt = initialPrompt;
    }

    /// <summary>The on-disk path the cached model lives at for the given model.</summary>
    internal static string ResolveModelPath(AppPaths paths, WhisperModel model) =>
        Path.Combine(paths.ModelsDirectory, model.FileName);

    /// <summary>
    /// Maps the runtime Whisper.net actually loaded onto a human-readable backend name for the
    /// startup log. A <c>null</c> library means the loader has not reported one yet.
    /// </summary>
    internal static string DescribeBackend(RuntimeLibrary? library) => library switch
    {
        RuntimeLibrary.Cuda12 => "GPU (CUDA)",
        RuntimeLibrary.Vulkan => "GPU (Vulkan)",
        RuntimeLibrary.CoreML => "GPU (CoreML)",
        RuntimeLibrary.OpenVino => "OpenVINO",
        RuntimeLibrary.Cpu => "CPU",
        RuntimeLibrary.CpuNoAvx => "CPU (no AVX)",
        _ => "unknown",
    };

    /// <summary>
    /// Joins Whisper's per-segment text into a single raw transcript. Segments arrive with
    /// leading spaces, so a plain concatenation followed by a trim yields natural spacing.
    /// </summary>
    internal static string CombineSegments(IEnumerable<string> segments)
    {
        var builder = new StringBuilder();
        foreach (string segment in segments)
        {
            builder.Append(segment);
        }

        return builder.ToString().Trim();
    }

    /// <summary>
    /// Ensures the model is on disk (downloading it on a cache miss) and loads it warm. Safe to
    /// fire-and-forget from startup: failures are logged and surfaced via <see cref="ModelDownloadFailed"/>
    /// rather than thrown. A no-op once already ready.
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
            _trayState.TransitionTo(TrayIconState.Downloading);
            try
            {
                await DownloadModelAsync(_model, modelPath);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Whisper model download failed");
                _trayState.TransitionTo(TrayIconState.Idle);
                ModelDownloadFailed?.Invoke(this, EventArgs.Empty);
                return;
            }
        }

        // Loading the model into memory is CPU-bound; offload it so the UI thread stays free.
        // FromPath triggers the native load, during which Whisper.net selects a backend: it probes
        // the CUDA runtime first and falls back to CPU when no capable GPU is present.
        _factory = await Task.Run(() => WhisperFactory.FromPath(modelPath));

        Log.Information(
            "Whisper inference backend: {Backend}",
            DescribeBackend(RuntimeOptions.LoadedLibrary));

        // Build the processor once here and reuse it for every press, rather than paying the
        // builder cost on each transcription.
        WhisperProcessorBuilder builder = _factory.CreateBuilder()
            .WithLanguage("en")
            .WithGreedySamplingStrategy() // Greedy beats beam search on latency at no cost for short clips.
            .WithThreads(InferenceThreads);

        // The glossary prompt biases decoding toward known spellings (e.g. "CQRS", "MediatR"). Only
        // applied when present, so an empty glossary leaves Whisper's default unprimed behaviour.
        if (!string.IsNullOrWhiteSpace(_initialPrompt))
        {
            builder = builder.WithPrompt(_initialPrompt);
        }

        _processor = builder.Build(); // Token timestamps stay off (the default) — we only need the text.

        _ready = true;
        _trayState.TransitionTo(TrayIconState.Idle);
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

        _trayState.TransitionTo(TrayIconState.Processing);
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
            _trayState.TransitionTo(TrayIconState.Idle);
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
            Log.Information(
                "Transcribed in {Milliseconds:F0} ms: {Transcript}",
                stopwatch.Elapsed.TotalMilliseconds,
                transcript);
            return transcript;
        }
        finally
        {
            _transcribeLock.Release();
        }
    }

    private static async Task DownloadModelAsync(WhisperModel model, string modelPath)
    {
        Log.Information("Downloading Whisper model {Model}", model.Id);

        using Stream modelStream = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(model.GgmlType);

        // Write to a temp file and move on success, so an interrupted or offline download never
        // leaves a partial file that later looks like a valid cached model.
        string tempPath = modelPath + ".download";
        await using (FileStream fileWriter = File.Create(tempPath))
        {
            await modelStream.CopyToAsync(fileWriter);
        }

        File.Move(tempPath, modelPath, overwrite: true);
        Log.Information("Whisper model downloaded to {Path}", modelPath);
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
}
