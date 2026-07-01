using System.IO;
using Bishop.Flow.Infrastructure;
using Serilog;
using Serilog.Core;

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
        using Logger logger = LoggingBootstrap.Configure(_paths);

        logger.Should().NotBeNull();
        Log.Logger.Should().BeSameAs(logger);
    }

    [Fact]
    public void Configure_WritesLogFileUnderLogsDirectory()
    {
        using (Logger logger = LoggingBootstrap.Configure(_paths))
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
        using (Logger logger = LoggingBootstrap.Configure(_paths))
        {
            logger.Information("probe entry");
        }

        // Read the single day-rolling file back and pin the meaningful parts of the
        // output template — timestamp shape, level token, and rendered message — so an
        // empty or altered template is caught rather than merely a non-empty file.
        string logFile = Assert.Single(Directory.GetFiles(_paths.LogsDirectory, "flow-*.log"));
        string content = File.ReadAllText(logFile);
        content.Should().MatchRegex(
            @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} .*\[INF\] probe entry");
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
