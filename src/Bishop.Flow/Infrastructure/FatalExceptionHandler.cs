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

    private readonly ILogger _logger;
    private readonly Action _flush;
    private readonly Action<string, string> _showBalloon;

    /// <param name="logger">Sink for the failure record.</param>
    /// <param name="flush">Flushes the log sink to disk — normally <see cref="Log.CloseAndFlush"/>.</param>
    /// <param name="showBalloon">Shows a tray balloon; receives the title and message.</param>
    public FatalExceptionHandler(ILogger logger, Action flush, Action<string, string> showBalloon)
    {
        _logger = logger;
        _flush = flush;
        _showBalloon = showBalloon;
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
