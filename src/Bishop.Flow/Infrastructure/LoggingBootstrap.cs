using System.IO;
using Serilog;
using Serilog.Core;

namespace Bishop.Flow.Infrastructure;

/// <summary>
/// Configures the global Serilog logger: a day-rolling file under the app's logs
/// directory plus a Debug sink for the IDE output window.
/// </summary>
public static class LoggingBootstrap
{
    /// <summary>
    /// Builds and installs <see cref="Log.Logger"/> writing under
    /// <see cref="AppPaths.LogsDirectory"/>, and returns it for disposal at shutdown.
    /// </summary>
    public static Logger Configure(AppPaths paths)
    {
        Logger logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(paths.LogsDirectory, "flow-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .WriteTo.Debug()
            .CreateLogger();

        Log.Logger = logger;
        return logger;
    }
}
