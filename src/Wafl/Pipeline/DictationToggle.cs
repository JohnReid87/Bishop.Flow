using Wafl.Audio;

namespace Wafl.Pipeline;

/// <summary>
/// Tracks the interval between two presses on the hook thread. A second press or Esc can
/// arrive before the worker opens the mic, even with several quick presses queued. Once
/// the worker catches up, capture tells us if starting failed or recording ended by itself.
/// </summary>
internal sealed class DictationToggle(IAudioCaptureService capture)
{
    private bool _requested;
    private int _pendingStarts;

    public bool IsActive() =>
        _requested && (Volatile.Read(ref _pendingStarts) > 0 || capture.IsRecording);

    public void RequestStart()
    {
        _requested = true;
        Interlocked.Increment(ref _pendingStarts);
    }

    // Only this method runs on the capture worker.
    public void StartHandled() => Interlocked.Decrement(ref _pendingStarts);

    public void End() => _requested = false;
}
