namespace Wafl.Status;

/// <summary>
/// What the app is doing, as <see cref="StatusMachine"/> combines it from the services that report it.
/// The tray icon, the recording indicator and the start/stop sounds each follow it.
/// </summary>
/// <remarks>
/// Stays <c>public</c> (unlike its siblings, which are <c>internal</c>): it is a
/// parameter type on public xUnit <c>[Theory]</c> methods in the test project, and
/// a public method cannot expose an internal type (CS0051).
/// </remarks>
public enum AppStatus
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
