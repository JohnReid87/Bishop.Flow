using System.IO;
using System.Text;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Tray;
using Serilog;
using Whisper.net;
using Whisper.net.Ggml;

namespace Bishop.Flow.Transcription;

/// <summary>
/// Turns a captured WAV into raw text with a local Whisper model. The model is loaded once at
/// startup and held warm in <see cref="_factory"/>, so the first press after launch transcribes
/// without paying the multi-hundred-megabyte load cost. A first-ever run with no cached model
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
    /// <summary>The model to load. <c>small.en</c> balances accuracy against load time and size.</summary>
    internal const GgmlType ModelType = GgmlType.SmallEn;

    /// <summary>Cache file name for <see cref="ModelType"/> under the models directory.</summary>
    internal const string ModelFileName = "ggml-small.en.bin";

    private readonly TrayIconStateMachine _trayState;
    private readonly AppPaths _paths;

    private WhisperFactory? _factory;
    private bool _ready;
    private bool _disposed;

    /// <summary>Whether the model is loaded and ready to transcribe. PTT stays inert until true.</summary>
    public bool IsReady => _ready;

    /// <summary>Raised once the model is loaded and warm.</summary>
    public event EventHandler? ModelReady;

    /// <summary>Raised when the first-run model download fails (typically: offline).</summary>
    public event EventHandler? ModelDownloadFailed;

    public WhisperTranscriptionService(TrayIconStateMachine trayState, AppPaths paths)
    {
        _trayState = trayState;
        _paths = paths;
    }

    /// <summary>The on-disk path the cached model lives at.</summary>
    internal static string ResolveModelPath(AppPaths paths) =>
        Path.Combine(paths.ModelsDirectory, ModelFileName);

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

        string modelPath = ResolveModelPath(_paths);

        if (!File.Exists(modelPath))
        {
            _trayState.TransitionTo(TrayIconState.Downloading);
            try
            {
                await DownloadModelAsync(modelPath);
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
        _factory = await Task.Run(() => WhisperFactory.FromPath(modelPath));
        _ready = true;
        _trayState.TransitionTo(TrayIconState.Idle);
        Log.Information("Whisper model ready ({Model})", ModelType);
        ModelReady?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Transcribes a captured WAV to raw text, driving the tray to
    /// <see cref="TrayIconState.Processing"/> for the duration. Returns <c>null</c> if the model
    /// is not ready or transcription fails. The native inference runs off the UI thread.
    /// </summary>
    public async Task<string?> TranscribeAsync(string wavPath)
    {
        if (!_ready || _factory is null)
        {
            return null;
        }

        _trayState.TransitionTo(TrayIconState.Processing);
        try
        {
            string transcript = await Task.Run(() => RunTranscription(wavPath));
            Log.Information("Transcript: {Transcript}", transcript);
            return transcript;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Transcription failed for {Path}", wavPath);
            return null;
        }
        finally
        {
            _trayState.TransitionTo(TrayIconState.Idle);
        }
    }

    private async Task<string> RunTranscription(string wavPath)
    {
        await using WhisperProcessor processor = _factory!.CreateBuilder().WithLanguage("en").Build();
        await using FileStream audio = File.OpenRead(wavPath);

        var segments = new List<string>();
        await foreach (SegmentData segment in processor.ProcessAsync(audio))
        {
            segments.Add(segment.Text);
        }

        return CombineSegments(segments);
    }

    private static async Task DownloadModelAsync(string modelPath)
    {
        Log.Information("Downloading Whisper model {Model}", ModelType);

        using Stream modelStream = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(ModelType);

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
        _factory?.Dispose();
        _factory = null;
    }
}
