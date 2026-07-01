using Bishop.Flow.Injection;

namespace Bishop.Flow.Tests.Injection;

public class ForegroundWindowTests
{
    [Theory]
    [InlineData("Discord")]
    [InlineData("DiscordCanary")]
    [InlineData("DiscordPTB")]
    [InlineData("discord")]
    [InlineData("DISCORD")]
    public void IsDiscord_MatchesDiscordClients_CaseInsensitive(string processName)
    {
        ForegroundWindow.IsDiscord(processName).Should().BeTrue();
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("slack")]
    [InlineData("Code")]
    [InlineData("notdiscord")]
    [InlineData("")]
    [InlineData(null)]
    public void IsDiscord_RejectsEverythingElse(string? processName)
    {
        ForegroundWindow.IsDiscord(processName).Should().BeFalse();
    }

    [Fact]
    public void ProcessName_ResolvesOwningProcessName()
    {
        string name = ForegroundWindow.ProcessName(
            getForegroundWindow: () => new IntPtr(123),
            processIdForWindow: _ => 4242,
            processNameById: _ => "Discord");

        name.Should().Be("Discord");
    }

    [Fact]
    public void ProcessName_NoForegroundWindow_ReturnsEmpty()
    {
        string name = ForegroundWindow.ProcessName(
            getForegroundWindow: () => IntPtr.Zero,
            processIdForWindow: _ => throw new Xunit.Sdk.XunitException("process id should not be queried"),
            processNameById: _ => throw new Xunit.Sdk.XunitException("process name should not be queried"));

        name.Should().Be(string.Empty);
    }

    [Fact]
    public void ProcessName_UnknownProcessId_ReturnsEmpty()
    {
        string name = ForegroundWindow.ProcessName(
            getForegroundWindow: () => new IntPtr(123),
            processIdForWindow: _ => 0,
            processNameById: _ => throw new Xunit.Sdk.XunitException("process name should not be queried"));

        name.Should().Be(string.Empty);
    }

    [Theory]
    [InlineData(typeof(ArgumentException))]
    [InlineData(typeof(InvalidOperationException))]
    public void ProcessName_ProcessExited_ReturnsEmpty(Type exceptionType)
    {
        string name = ForegroundWindow.ProcessName(
            getForegroundWindow: () => new IntPtr(123),
            processIdForWindow: _ => 4242,
            processNameById: _ => throw (Exception)Activator.CreateInstance(exceptionType)!);

        name.Should().Be(string.Empty);
    }

    [Fact]
    public void ProcessName_RealForegroundWindow_ReturnsNonNull()
    {
        // Smoke-tests the production P/Invoke path: whatever owns the foreground window during the
        // test run, the result is never null (empty when it can't be resolved).
        ForegroundWindow.ProcessName().Should().NotBeNull();
    }
}
