using System.IO;
using NAudio.Wave;
using Serilog;

namespace Bishop.Flow.Clips;

/// <summary>
/// Saves finished dictations to a <see cref="ClipLibrary"/> while the "save my clips" setting is on.
/// The setting and the glossary state are read live, so switching either takes effect on the next
/// dictation. The save runs on the thread pool, off the dictation path.
/// </summary>
internal sealed class ClipRecorder : IClipRecorder
{
    private readonly ClipLibrary _library;
    private readonly Func<bool> _isEnabled;
    private readonly string _modelId;
    private readonly Task<string> _backend;
    private readonly Func<bool> _isGlossaryEnabled;
    private readonly TimeProvider _clock;

    public ClipRecorder(
        ClipLibrary library,
        Func<bool> isEnabled,
        string modelId,
        Task<string> backend,
        Func<bool> isGlossaryEnabled,
        TimeProvider? clock = null)
    {
        _library = library;
        _isEnabled = isEnabled;
        _modelId = modelId;
        _backend = backend;
        _isGlossaryEnabled = isGlossaryEnabled;
        _clock = clock ?? TimeProvider.System;
    }

    public Task RecordAsync(byte[] wav, string? transcript, TimeSpan transcribeTime)
    {
        if (!_isEnabled())
        {
            return Task.CompletedTask;
        }

        // Read the live state now, at the moment of the dictation, not when the save gets to run.
        DateTimeOffset recordedAt = _clock.GetUtcNow();
        bool glossaryEnabled = _isGlossaryEnabled();
        string? backend = _backend.IsCompletedSuccessfully ? _backend.Result : null;

        return Task.Run(() =>
        {
            try
            {
                _library.Save(wav, new SavedClip
                {
                    RecordedAt = recordedAt,
                    Model = _modelId,
                    Backend = backend,
                    GlossaryEnabled = glossaryEnabled,
                    AudioSeconds = AudioSecondsOf(wav),
                    TranscribeMilliseconds = transcribeTime.TotalMilliseconds,
                    Transcript = transcript,
                });
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not save the dictation clip");
            }
        });
    }

    /// <summary>The audio length of a WAV, read from its header.</summary>
    internal static double AudioSecondsOf(byte[] wav)
    {
        using var reader = new WaveFileReader(new MemoryStream(wav));
        return reader.TotalTime.TotalSeconds;
    }
}
