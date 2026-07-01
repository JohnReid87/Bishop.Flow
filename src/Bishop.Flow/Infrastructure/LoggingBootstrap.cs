using System.IO;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Bishop.Flow.Infrastructure;

/// <summary>
/// The installed logger paired with the <see cref="Serilog.Core.LoggingLevelSwitch"/> that controls
/// its minimum level. The switch lets the tray "Verbose logging" toggle drop the level to
/// <see cref="LogEventLevel.Debug"/> (and back to <see cref="LogEventLevel.Information"/>) at runtime
/// without rebuilding the logger.
/// </summary>
internal sealed record LoggingSetup(Logger Logger, LoggingLevelSwitch LevelSwitch);

/// <summary>
/// Configures the global Serilog logger: a day-rolling file under the app's logs
/// directory plus a Debug sink for the IDE output window.
/// </summary>
internal static class LoggingBootstrap
{
    /// <summary>
    /// Builds and installs <see cref="Log.Logger"/> writing under
    /// <see cref="AppPaths.LogsDirectory"/>, and returns it alongside the
    /// <see cref="LoggingLevelSwitch"/> (seeded at <see cref="LogEventLevel.Information"/>) that gates
    /// its minimum level, so the composition root can flip verbose logging on and off at runtime.
    /// </summary>
    public static LoggingSetup Configure(AppPaths paths)
    {
        LoggingLevelSwitch levelSwitch = new(LogEventLevel.Information);
        Logger logger = new LoggerConfiguration()
            .MinimumLevel.ControlledBy(levelSwitch)
            .WriteTo.File(
                Path.Combine(paths.LogsDirectory, "flow-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .WriteTo.Debug()
            .CreateLogger();

        Log.Logger = logger;
        return new LoggingSetup(logger, levelSwitch);
    }
}
