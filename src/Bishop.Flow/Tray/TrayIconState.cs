namespace Bishop.Flow.Tray;

/// <summary>
/// The visual states the tray icon can show. Transitions are driven by later
/// cards; this card only stands up the state machine and its idle default.
/// </summary>
public enum TrayIconState
{
    /// <summary>Nothing in progress (grey).</summary>
    Idle,

    /// <summary>Audio is being captured (signal green).</summary>
    Recording,

    /// <summary>Captured audio is being transcribed (signal green arc).</summary>
    Processing,

    /// <summary>A model or asset is downloading (blue).</summary>
    Downloading,
}
