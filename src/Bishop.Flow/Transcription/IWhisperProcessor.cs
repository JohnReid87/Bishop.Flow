using System.IO;
using Whisper.net;

namespace Bishop.Flow.Transcription;

/// <summary>
/// Test seam over Whisper.net's sealed <see cref="WhisperProcessor"/>, so the warm processor's
/// lifetime can be exercised without loading a native GGML model. Production wraps the real
/// processor; tests substitute a fake to assert the disposal path (card 129), which no test can
/// otherwise reach because nothing in the suite warms a real model and leaves the field null.
/// </summary>
internal interface IWhisperProcessor : IDisposable
{
    IAsyncEnumerable<SegmentData> ProcessAsync(Stream audio, CancellationToken cancellationToken = default);
}
