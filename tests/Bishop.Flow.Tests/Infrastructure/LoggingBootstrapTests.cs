using System.IO;
using Bishop.Flow.Infrastructure;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Bishop.Flow.Tests.Infrastructure;

public class LoggingBootstrapTests : IDisposable
{
    private readonly string _root;
    private readonly AppPaths _paths;

    public LoggingBootstrapTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "bishop-flow-tests", Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(Path.Combine(_root, "roaming"), Path.Combine(_root, "local"));
    }

    [Fact]
    public void Configure_ReturnsLogger_AndInstallsItAsGlobal()
    {
        using Logger logger = LoggingBootstrap.Configure(_paths).Logger;

        logger.Should().NotBeNull();
        Log.Logger.Should().BeSameAs(logger);
    }

    [Fact]
    public void Configure_ReturnsLevelSwitch_SeededAtInformation()
    {
        LoggingSetup setup = LoggingBootstrap.Configure(_paths);
        using Logger logger = setup.Logger;

        // The switch defaults to Information so verbose logging starts off; the tray toggle flips it to
        // Debug at runtime.
        setup.LevelSwitch.Should().NotBeNull();
        setup.LevelSwitch.MinimumLevel.Should().Be(LogEventLevel.Information);
    }

    [Fact]
    public void Configure_FlippingSwitchToDebug_LetsDebugEntriesReachTheFile()
    {
        LoggingSetup setup = LoggingBootstrap.Configure(_paths);
        using (Logger logger = setup.Logger)
        {
            // Seeded at Information: a Debug event is suppressed.
            logger.Debug("suppressed-debug-entry");

            // Flip the switch as the tray "Verbose logging" toggle does — no logger rebuild — and the
            // next Debug event now passes the minimum level.
            setup.LevelSwitch.MinimumLevel = LogEventLevel.Debug;
            logger.Debug("verbose-debug-entry");
        }

        string logFile = Assert.Single(Directory.GetFiles(_paths.LogsDirectory, "flow-*.log"));
        string content = File.ReadAllText(logFile);
        content.Should().NotContain("suppressed-debug-entry");
        content.Should().Contain("verbose-debug-entry");
    }

    [Fact]
    public void Configure_WritesLogFileUnderLogsDirectory()
    {
        using (Logger logger = LoggingBootstrap.Configure(_paths).Logger)
        {
            logger.Information("probe entry");
        }

        // The File sink flushes and creates the directory on first write; once the
        // logger is disposed the day-rolling file should exist under LogsDirectory.
        Directory.Exists(_paths.LogsDirectory).Should().BeTrue();
        string[] logs = Directory.GetFiles(_paths.LogsDirectory, "flow-*.log");
        logs.Should().NotBeEmpty();
    }

    [Fact]
    public void Configure_WritesEntriesUsingTheOutputTemplate()
    {
        using (Logger logger = LoggingBootstrap.Configure(_paths).Logger)
        {
            logger.Information("probe entry");
        }

        // Read the single day-rolling file back and pin the meaningful parts of the
        // output template — timestamp shape, level token, and rendered message — so an
        // empty or altered template is caught rather than merely a non-empty file.
        string logFile = Assert.Single(Directory.GetFiles(_paths.LogsDirectory, "flow-*.log"));
        string content = File.ReadAllText(logFile);
        // (?m): the global logger is shared, so a parallel test's entry can land first — match the
        // probe on any line rather than only the file's first.
        content.Should().MatchRegex(
            @"(?m)^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} .*\[INF\] probe entry");
    }

    public void Dispose()
    {
        Log.CloseAndFlush();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
