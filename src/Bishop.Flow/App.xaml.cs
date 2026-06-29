using System.Windows;
using System.Windows.Threading;
using Bishop.Flow.Audio;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Input;
using Bishop.Flow.Tray;
using Serilog;
using Serilog.Core;

namespace Bishop.Flow;

/// <summary>
/// Application entry point. Runs windowless in the tray: bootstraps logging and paths,
/// enforces a single instance, and stands up the tray icon and its state machine.
/// </summary>
public partial class App : Application
{
    private const string InstanceName = "Bishop.Flow";

    private SingleInstanceGuard? _instanceGuard;
    private Logger? _logger;
    private TrayIconController? _tray;
    private PushToTalkHook? _pttHook;
    private AudioCaptureService? _audioCapture;

    /// <summary>The tray state machine. Later cards drive transitions through this.</summary>
    public TrayIconStateMachine TrayState { get; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceGuard = new SingleInstanceGuard(InstanceName);
        if (!_instanceGuard.IsFirstInstance)
        {
            // A copy is already running — wake it so it can surface itself, then leave.
            _instanceGuard.SignalFirstInstance();
            _instanceGuard.Dispose();
            _instanceGuard = null;
            Shutdown();
            return;
        }

        AppPaths paths = AppPaths.CreateDefault();
        _logger = LoggingBootstrap.Configure(paths);
        Log.Information("Bishop Flow starting");

        _instanceGuard.SecondInstanceAttempted += OnSecondInstanceAttempted;

        _tray = new TrayIconController(TrayState);
        _tray.SettingsRequested += OnSettingsRequested;
        _tray.QuitRequested += (_, _) => Shutdown();

        // Constructed on the UI thread so NAudio marshals its capture callbacks back here.
        _audioCapture = new AudioCaptureService(TrayState, paths);
        _audioCapture.CaptureCompleted += (_, path) => Log.Information("Capture ready: {Path}", path);
        _audioCapture.MicrophoneUnavailable += OnMicrophoneUnavailable;

        // Installed on the UI thread so its low-level callbacks ride the WPF message pump.
        _pttHook = new PushToTalkHook();
        _pttHook.PttPressed += (_, _) => _audioCapture.Start();
        _pttHook.PttReleased += (_, _) => _audioCapture.Stop();
        _pttHook.Install();
    }

    private void OnMicrophoneUnavailable(object? sender, EventArgs e) =>
        _tray?.ShowBalloon("Bishop Flow", "No microphone found — cannot capture audio");

    private void OnSecondInstanceAttempted(object? sender, EventArgs e) =>
        Dispatcher.Invoke(() =>
        {
            Log.Information("Second instance attempted; showing balloon");
            _tray?.ShowBalloon("Bishop Flow", "Bishop Flow is already running");
        });

    private void OnSettingsRequested(object? sender, EventArgs e)
    {
        // Settings UI arrives in a later card; this is the menu placeholder.
        Log.Information("Settings requested (not yet implemented)");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("Bishop Flow exiting");
        _pttHook?.Dispose();
        _audioCapture?.Dispose();
        _tray?.Dispose();
        _instanceGuard?.Dispose();
        _logger?.Dispose();
        base.OnExit(e);
    }
}
