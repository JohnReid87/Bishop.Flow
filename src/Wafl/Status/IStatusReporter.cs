namespace Wafl.Status;

/// <summary>
/// A narrow seam for reporting what the app is doing, without depending on the concrete
/// <see cref="StatusMachine"/>. Implemented by the state machine and injected into the capture and
/// transcription services, so their warm-up and recording paths report status without knowing who
/// shows it — and can be exercised in tests with a stub.
/// </summary>
internal interface IStatusReporter
{
    /// <summary>Reports the status this reporter now holds.</summary>
    void Report(AppStatus state);
}
