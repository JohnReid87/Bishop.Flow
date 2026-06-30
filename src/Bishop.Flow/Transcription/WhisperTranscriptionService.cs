using System.ComponentModel;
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
public sealed class WhisperTranscriptionService : ITranscriptionService, IDisposable
{
    /// <summary>
    /// Whisper inference threads. Whisper scales with physical cores, not logical ones, so half
    /// the logical count is a sane default on hyperthreaded CPUs without starving the rest of the app.
    /// </summary>
    private static readonly int InferenceThreads = Math.Max(1, Environment.ProcessorCount / 2);

    private readonly IStatusReporter _status;
    private readonly AppPaths _paths;
    private readonly WhisperModel _model;
    private readonly string? _initialPrompt;

    // The warm processor is reused across presses; ProcessAsync is not safe to call concurrently,
    // so serialize it in case a second capture finishes while a prior one is still transcribing.
    private readonly SemaphoreSlim _transcribeLock = new(1, 1);

    private WhisperFactory? _factory;
    private WhisperProcessor? _processor;
    // Written on the warm-up/dispose threads and read on the keyboard-hook and capture threads, so
    // both must be volatile or an off-thread reader can see a stale value — a dead PTT (missed _ready)
    // or native inference racing disposal (missed _disposed).
    private volatile bool _ready;
    private volatile bool _disposed;

    /// <summary>Whether the model is loaded and ready to transcribe. PTT stays inert until true.</summary>
    public bool IsReady => _ready;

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
    public WhisperTranscriptionService(
        IStatusReporter status, AppPaths paths, WhisperModel model, string? initialPrompt = null)
    {
        _status = status;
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
        // Whisper.net's CUDA runtime reports the generic Cuda member, not Cuda12 — map both so a
        // GPU load is never mislabelled "unknown".
        RuntimeLibrary.Cuda or RuntimeLibrary.Cuda12 => "GPU (CUDA)",
        RuntimeLibrary.Vulkan => "GPU (Vulkan)",
        RuntimeLibrary.CoreML => "GPU (CoreML)",
        RuntimeLibrary.OpenVino => "OpenVINO",
        RuntimeLibrary.Cpu => "CPU",
        RuntimeLibrary.CpuNoAvx => "CPU (no AVX)",
        _ => "unknown",
    };

    /// <summary>
    /// The NVIDIA CUDA redist DLLs the GPU backend needs beside the exe. Shipped by
    /// <c>install.ps1</c>; named here so the fallback warning tells the user exactly what is missing.
    /// </summary>
    private static readonly string[] CudaRedistDlls = ["cudart64_13.dll", "cublas64_13.dll", "cublasLt64_13.dll"];

    /// <summary>
    /// Decides whether a CPU load on this machine warrants a warning. Whisper falling back to CPU
    /// on a box that actually has an NVIDIA GPU almost always means the CUDA redist DLLs are missing
    /// from the install folder — returns an actionable message naming them. Returns <c>null</c> when
    /// CPU is expected (no GPU) or a GPU backend already loaded.
    /// </summary>
    internal static string? DescribeMissingCudaRedist(RuntimeLibrary? loaded, bool nvidiaGpuPresent)
    {
        if (loaded != RuntimeLibrary.Cpu || !nvidiaGpuPresent)
        {
            return null;
        }

        return $"Whisper is running on CPU but an NVIDIA GPU is present. The CUDA redist DLLs " +
            $"({string.Join(", ", CudaRedistDlls)}) are missing from the install folder beside the exe — " +
            $"re-run install.ps1 to download them for GPU acceleration.";
    }

    /// <summary>
    /// Probes for a usable NVIDIA driver by running <c>nvidia-smi</c>: a clean exit means a
    /// CUDA-capable driver is installed. A missing executable or non-zero exit means no NVIDIA GPU,
    /// so CPU is the expected backend. Only called on the CPU path, so non-NVIDIA machines never
    /// pay for the probe.
    /// </summary>
    private static bool NvidiaGpuPresent()
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });

            if (process is null)
            {
                return false;
            }

            // Bound the wait: a wedged driver can leave nvidia-smi hanging indefinitely. If it
            // overruns, kill it and treat the GPU as absent — the worst case is a missed redist
            // warning, never a stuck startup.
            if (!process.WaitForExit(5000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Already exiting or gone — nothing to clean up.
                }

                return false;
            }

            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            // nvidia-smi not on PATH (no NVIDIA driver installed) — the common, expected case.
            return false;
        }
        catch (Exception ex)
        {
            // Anything else is unexpected (e.g. a programming error). Surface it as a warning rather
            // than silently reporting "no GPU", which would only show up as a missing redist warning.
            Log.Warning(ex, "Unexpected failure probing for an NVIDIA GPU; treating GPU as absent");
            return false;
        }
    }

    /// <summary>
    /// Joins Whisper's per-segment text into a single raw transcript. Segments arrive with
    /// leading spaces, so a plain concatenation followed by a trim yields natural spacing.
    /// A leading run of whitespace, full stops, commas and ellipses is then stripped: Whisper
    /// occasionally prefixes a stray '.' or ',' (or an ellipsis) when the start of speech is
    /// clipped by a slightly-late capture, and nothing else removes it.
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
    /// Drops a leading run of whitespace, full stops, commas and ellipses from a transcript while
    /// leaving an intentional leading letter, digit, currency symbol, quote or bracket untouched.
    /// A transcript that is nothing but such punctuation collapses to an empty string.
    /// </summary>
    private static string StripLeadingSentencePunctuation(string transcript)
    {
        int start = 0;
        while (start < transcript.Length && IsLeadingStrippable(transcript[start]))
        {
            start++;
        }

        return start == 0 ? transcript : transcript[start..];
    }

    private static bool IsLeadingStrippable(char c) =>
        char.IsWhiteSpace(c) || c is '.' or ',' or '…';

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
                ModelDownloadFailed?.Invoke(this, EventArgs.Empty);
                return;
            }
        }

        // Loading the model into memory is CPU-bound; offload it so the UI thread stays free.
        // FromPath triggers the native load, during which Whisper.net selects a backend: it probes
        // the CUDA runtime first and falls back to CPU when no capable GPU is present. A corrupt or
        // truncated model surfaces lazily — FromPath succeeds and the load only fails when the factory
        // is first used (CreateBuilder) — so the whole load-and-build is guarded together. On failure
        // surface it like a download failure rather than leaving the warm-up task faulted and PTT
        // silently inert.
        try
        {
            _factory = await Task.Run(() => WhisperFactory.FromPath(modelPath));

            Log.Information(
                "Whisper inference backend: {Backend}",
                DescribeBackend(RuntimeOptions.LoadedLibrary));

            // A CPU load on a machine with an NVIDIA GPU means the CUDA redist DLLs are missing — warn
            // with the exact fix rather than silently running slow. The nvidia-smi probe only runs on
            // the CPU path, so machines that already loaded a GPU backend pay nothing. It runs on a
            // background thread because this continuation resumes on the UI thread: nvidia-smi can block
            // for seconds (or hang) when the driver is busy, and doing it inline would freeze the tray
            // and the push-to-talk keyboard hook, which share this thread's message pump.
            if (RuntimeOptions.LoadedLibrary == RuntimeLibrary.Cpu)
            {
                string? redistWarning = await Task.Run(
                    () => DescribeMissingCudaRedist(RuntimeLibrary.Cpu, NvidiaGpuPresent()));
                if (redistWarning is not null)
                {
                    Log.Warning("{CudaRedistWarning}", redistWarning);
                }
            }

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
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Whisper model load failed ({Model})", _model.Id);
            _status.Report(TrayIconState.Idle);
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

    /// <summary>
    /// Builds the throttled <see cref="IProgress{T}"/> that drives <see cref="DownloadProgressChanged"/>.
    /// Reports only when the percentage advances by at least 1% or ~500 ms has elapsed since the last
    /// report, so a fast download can't spam the event (and the tray repaint behind it). Percentage is
    /// derived against the model's approximate total, so the caller clamps it for display. Constructed
    /// on the warm-up thread, so <see cref="Progress{T}"/> marshals callbacks to that context.
    /// </summary>
    internal IProgress<long> CreateDownloadProgress()
    {
        int lastPercent = -1;
        long lastReportMs = 0;
        var stopwatch = Stopwatch.StartNew();

        return new Progress<long>(bytesReceived =>
        {
            long total = _model.SizeBytes;
            int percent = total > 0 ? (int)Math.Clamp(bytesReceived * 100 / total, 0, 99) : 0;
            long elapsedMs = stopwatch.ElapsedMilliseconds;

            if (percent > lastPercent || elapsedMs - lastReportMs >= 500)
            {
                lastPercent = percent;
                lastReportMs = elapsedMs;
                DownloadProgressChanged?.Invoke(
                    this, new ModelDownloadProgressEventArgs(_model.Id, bytesReceived, total));
            }
        });
    }

    private static async Task DownloadModelAsync(WhisperModel model, string modelPath, IProgress<long>? progress)
    {
        Log.Information("Downloading Whisper model {Model}", model.Id);

        using Stream modelStream = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(model.GgmlType);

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
}
