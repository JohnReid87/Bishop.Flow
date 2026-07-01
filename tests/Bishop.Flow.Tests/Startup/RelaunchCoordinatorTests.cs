using Bishop.Flow.Startup;

namespace Bishop.Flow.Tests.Startup;

public class RelaunchCoordinatorTests
{
    [Fact]
    public void WaitForPriorInstanceExit_WithoutRelaunchFlag_DoesNotWait()
    {
        var process = new FakeProcessController();
        var coordinator = new RelaunchCoordinator(process);

        coordinator.WaitForPriorInstanceExit([]);

        process.Waited.Should().BeEmpty();
    }

    [Fact]
    public void WaitForPriorInstanceExit_WithRelaunchFlag_WaitsForThatPid()
    {
        var process = new FakeProcessController();
        var coordinator = new RelaunchCoordinator(process);

        coordinator.WaitForPriorInstanceExit([StartupArguments.RelaunchAfterFlag, "1234"]);

        Assert.Single(process.Waited).Should().Be(1234);
    }

    [Fact]
    public void RequestRestart_WithUnknownExecutablePath_DoesNotStartAndReturnsFalse()
    {
        var process = new FakeProcessController();
        var coordinator = new RelaunchCoordinator(process);

        bool restarted = coordinator.RequestRestart(executablePath: null, currentProcessId: 42);

        restarted.Should().BeFalse();
        process.Started.Should().BeEmpty();
    }

    [Fact]
    public void RequestRestart_StartsReplacementWithRelaunchArgs_AndReturnsTrue()
    {
        var process = new FakeProcessController();
        var coordinator = new RelaunchCoordinator(process);

        bool restarted = coordinator.RequestRestart(@"C:\Tools\Bishop.Flow\Bishop.Flow.exe", currentProcessId: 42);

        restarted.Should().BeTrue();
        (string fileName, string arguments) = Assert.Single(process.Started);
        fileName.Should().Be(@"C:\Tools\Bishop.Flow\Bishop.Flow.exe");
        arguments.Should().Be("--relaunch-after 42");
    }

    [Fact]
    public void RequestRestart_WhenStartThrows_ReturnsFalse()
    {
        var process = new FakeProcessController { ThrowOnStart = true };
        var coordinator = new RelaunchCoordinator(process);

        bool restarted = coordinator.RequestRestart(@"C:\Tools\Bishop.Flow\Bishop.Flow.exe", currentProcessId: 42);

        restarted.Should().BeFalse();
    }

    private sealed class FakeProcessController : IProcessController
    {
        public List<int> Waited { get; } = [];
        public List<(string FileName, string Arguments)> Started { get; } = [];
        public bool ThrowOnStart { get; set; }

        public void WaitForExit(int processId, TimeSpan timeout) => Waited.Add(processId);

        public void Start(string fileName, string arguments)
        {
            if (ThrowOnStart)
            {
                throw new InvalidOperationException("relaunch failed");
            }

            Started.Add((fileName, arguments));
        }
    }
}
