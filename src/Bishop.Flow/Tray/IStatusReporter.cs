namespace Bishop.Flow.Tray;

/// <summary>
/// A narrow seam for reporting the status the tray should reflect, without depending on the
/// concrete <see cref="TrayIconStateMachine"/>. Implemented by the state machine and injected
/// into the capture and transcription services so their warm-up and recording paths can drive
/// the tray indirectly — and be exercised in tests with a stub instead of live tray machinery.
/// </summary>
internal interface IStatusReporter
{
    /// <summary>Reports the status the tray should move to.</summary>
    void Report(TrayIconState state);
}
