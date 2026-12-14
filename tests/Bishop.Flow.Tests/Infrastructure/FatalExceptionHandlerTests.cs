using Bishop.Flow.Infrastructure;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Bishop.Flow.Tests.Infrastructure;

public class FatalExceptionHandlerTests
{
    // Records every emitted event and, into a shared order list, the fact that a log happened — so a
    // test can assert both the log's contents and where it fell relative to flush and the balloon.
    private sealed class CapturingSink : ILogEventSink
    {
        private readonly List<string> _order;

        public CapturingSink(List<string> order) => _order = order;

        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent)
        {
            Events.Add(logEvent);
            _order.Add("log");
        }
    }

    private static (FatalExceptionHandler Handler, CapturingSink Sink, List<string> Order, List<(string Title, string Message)> Balloons) Build(
        TimeProvider? clock = null)
    {
        var order = new List<string>();
        var sink = new CapturingSink(order);
        var balloons = new List<(string, string)>();

        Logger logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var handler = new FatalExceptionHandler(
            logger,
            () => order.Add("flush"),
            (title, message) =>
            {
                order.Add("balloon");
                balloons.Add((title, message));
            },
            clock);

        return (handler, sink, order, balloons);
    }

    [Fact]
    public void Handle_LogsFlushesThenShowsBalloon_InThatOrder()
    {
        (FatalExceptionHandler handler, _, List<string> order, _) = Build();

        handler.Handle(new InvalidOperationException("boom"), "dispatcher");

        // The log must be durably on disk (flushed) before we notify or exit, so the record survives
        // even if the balloon or the shutdown that follows fails.
        order.Should().Equal("log", "flush", "balloon");
    }

    [Fact]
    public void Handle_LogsTheExceptionAtErrorWithTheSource()
    {
        (FatalExceptionHandler handler, CapturingSink sink, _, _) = Build();
        var exception = new InvalidOperationException("boom");

        handler.Handle(exception, "background");

        LogEvent logged = sink.Events.Should().ContainSingle().Which;
        logged.Level.Should().Be(LogEventLevel.Error);
        logged.Exception.Should().BeSameAs(exception);
        logged.Properties["Source"].ToString().Should().Contain("background");
    }

    [Fact]
    public void Handle_ShowsASingleBalloonTitledBishopFlow()
    {
        (FatalExceptionHandler handler, _, _, List<(string Title, string Message)> balloons) = Build();

        handler.Handle(new InvalidOperationException("boom"), "dispatcher");

        (string title, string message) = balloons.Should().ContainSingle().Which;
        title.Should().Be("Bishop Flow");
        message.Should().Contain("fatal error");
    }

    [Fact]
    public void HandleRecoverable_LogsShowsStillRunningBalloon_AndNeverFlushes()
    {
        (FatalExceptionHandler handler, CapturingSink sink, List<string> order, var balloons) = Build();

        bool keepRunning = handler.HandleRecoverable(new InvalidOperationException("boom"), "dispatcher");

        keepRunning.Should().BeTrue();
        // Flushing is Log.CloseAndFlush in production, which would end logging for the rest of the run.
        order.Should().Equal("log", "balloon");
        sink.Events.Should().ContainSingle().Which.Level.Should().Be(LogEventLevel.Error);
        balloons.Should().ContainSingle().Which.Message.Should().Contain("still running");
    }

    [Fact]
    public void HandleRecoverable_TooManyWithinTheWindow_TreatsTheNextAsFatal()
    {
        var clock = new ManualClock();
        (FatalExceptionHandler handler, _, List<string> order, var balloons) = Build(clock);

        for (int i = 0; i < FatalExceptionHandler.MaxRecoverablePerWindow; i++)
        {
            handler.HandleRecoverable(new InvalidOperationException("boom"), "dispatcher").Should().BeTrue();
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        handler.HandleRecoverable(new InvalidOperationException("boom"), "dispatcher").Should().BeFalse();

        order.Should().EndWith(["log", "flush", "balloon"]);
        balloons[^1].Message.Should().Contain("will close");
    }

    [Fact]
    public void HandleRecoverable_OldErrorsAgeOutOfTheWindow()
    {
        var clock = new ManualClock();
        (FatalExceptionHandler handler, _, _, _) = Build(clock);

        for (int i = 0; i < FatalExceptionHandler.MaxRecoverablePerWindow; i++)
        {
            handler.HandleRecoverable(new InvalidOperationException("boom"), "dispatcher");
        }

        clock.Advance(FatalExceptionHandler.RecoverableWindow + TimeSpan.FromSeconds(1));

        handler.HandleRecoverable(new InvalidOperationException("boom"), "dispatcher").Should().BeTrue();
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
