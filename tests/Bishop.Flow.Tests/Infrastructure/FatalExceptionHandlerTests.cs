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

    private static (FatalExceptionHandler Handler, CapturingSink Sink, List<string> Order, List<(string Title, string Message)> Balloons) Build()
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
            });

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
}
