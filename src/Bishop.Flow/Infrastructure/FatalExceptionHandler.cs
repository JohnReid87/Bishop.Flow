using Serilog;

namespace Bishop.Flow.Infrastructure;

/// <summary>
/// Central handler for otherwise-unhandled exceptions. Logs the failure, flushes the Serilog sink so
/// nothing is lost when the process exits, then surfaces a tray balloon so a fatal error is visible
/// instead of a silent vanish for this windowless tray app. Extracted from <c>App</c> so the
/// log → flush → notify sequence is testable without the WPF shell.
/// </summary>
internal sealed class FatalExceptionHandler
{
    private const string BalloonTitle = "Bishop Flow";
    private const string BalloonMessage =
        "A fatal error occurred — Bishop Flow will close. See the log for details.";
    private const string RecoveredBalloonMessage =
        "Something went wrong, but Bishop Flow is still running. See the log for details.";

    /// <summary>
    /// How many recoverable errors are tolerated within <see cref="RecoverableWindow"/> before the next
    /// one is treated as fatal. A handler that throws on every event (a timer, a repeated UI
    /// notification) would otherwise loop forever, logging and showing balloons.
    /// </summary>
    internal const int MaxRecoverablePerWindow = 3;

    /// <summary>The sliding window <see cref="MaxRecoverablePerWindow"/> is counted over.</summary>
    internal static readonly TimeSpan RecoverableWindow = TimeSpan.FromMinutes(1);

    private readonly ILogger _logger;
    private readonly Action _flush;
    private readonly Action<string, string> _showBalloon;
    private readonly TimeProvider _clock;
    private readonly Queue<DateTimeOffset> _recentRecoverable = new();
    private readonly object _lock = new();

    /// <param name="logger">Sink for the failure record.</param>
    /// <param name="flush">Flushes the log sink to disk — normally <see cref="Log.CloseAndFlush"/>.</param>
    /// <param name="showBalloon">Shows a tray balloon; receives the title and message.</param>
    /// <param name="clock">Time source for the recoverable-error limit; the system clock when null.</param>
    public FatalExceptionHandler(
        ILogger logger, Action flush, Action<string, string> showBalloon, TimeProvider? clock = null)
    {
        _logger = logger;
        _flush = flush;
        _showBalloon = showBalloon;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>
    /// Handles an exception the app can survive — a throw from a UI-thread handler, where dictation
    /// itself runs on other threads and is unaffected. Logs it and shows a balloon saying the app is
    /// still running, and returns <c>true</c> so the caller carries on. A daily-driver tool shouldn't
    /// close over one bad click. More than <see cref="MaxRecoverablePerWindow"/> within
    /// <see cref="RecoverableWindow"/> means something is stuck failing, so that one is handled as
    /// fatal (<see cref="Handle"/>) and <c>false</c> is returned: the caller should shut down.
    /// </summary>
    public bool HandleRecoverable(Exception exception, string source)
    {
        lock (_lock)
        {
            DateTimeOffset now = _clock.GetUtcNow();
            while (_recentRecoverable.Count > 0 && now - _recentRecoverable.Peek() > RecoverableWindow)
            {
                _recentRecoverable.Dequeue();
            }

            if (_recentRecoverable.Count >= MaxRecoverablePerWindow)
            {
                Handle(exception, source);
                return false;
            }

            _recentRecoverable.Enqueue(now);
        }

        _logger.Error(exception, "Unhandled {Source} exception — Bishop Flow is carrying on", source);
        _showBalloon(BalloonTitle, RecoveredBalloonMessage);
        return true;
    }

    /// <summary>
    /// Logs <paramref name="exception"/>, flushes the log sink, then shows the fatal-error balloon.
    /// The order matters: the record is on disk before we notify or let the process exit, so the log
    /// survives even if the balloon (or the shutdown that follows) fails.
    /// </summary>
    /// <param name="source">Where the exception surfaced, e.g. <c>"dispatcher"</c> or <c>"background"</c>.</param>
    public void Handle(Exception exception, string source)
    {
        _logger.Error(exception, "Unhandled {Source} exception — Bishop Flow will exit", source);
        _flush();
        _showBalloon(BalloonTitle, BalloonMessage);
    }
}
