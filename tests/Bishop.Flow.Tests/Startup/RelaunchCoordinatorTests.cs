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

        Assert.Empty(process.Waited);
    }

    [Fact]
    public void WaitForPriorInstanceExit_WithRelaunchFlag_WaitsForThatPid()
    {
        var process = new FakeProcessController();
        var coordinator = new RelaunchCoordinator(process);

        coordinator.WaitForPriorInstanceExit([StartupArguments.RelaunchAfterFlag, "1234"]);

        Assert.Equal(1234, Assert.Single(process.Waited));
    }

    [Fact]
    public void RequestRestart_WithUnknownExecutablePath_DoesNotStartAndReturnsFalse()
    {
        var process = new FakeProcessController();
        var coordinator = new RelaunchCoordinator(process);

        bool restarted = coordinator.RequestRestart(executablePath: null, currentProcessId: 42);

        Assert.False(restarted);
        Assert.Empty(process.Started);
    }

    [Fact]
    public void RequestRestart_StartsReplacementWithRelaunchArgs_AndReturnsTrue()
    {
        var process = new FakeProcessController();
        var coordinator = new RelaunchCoordinator(process);

        bool restarted = coordinator.RequestRestart(@"C:\Tools\Bishop.Flow\Bishop.Flow.exe", currentProcessId: 42);

        Assert.True(restarted);
        (string fileName, string arguments) = Assert.Single(process.Started);
        Assert.Equal(@"C:\Tools\Bishop.Flow\Bishop.Flow.exe", fileName);
        Assert.Equal("--relaunch-after 42", arguments);
    }

    [Fact]
    public void RequestRestart_WhenStartThrows_ReturnsFalse()
    {
        var process = new FakeProcessController { ThrowOnStart = true };
        var coordinator = new RelaunchCoordinator(process);

        bool restarted = coordinator.RequestRestart(@"C:\Tools\Bishop.Flow\Bishop.Flow.exe", currentProcessId: 42);

        Assert.False(restarted);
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
