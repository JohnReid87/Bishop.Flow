using Bishop.Flow.Injection;

namespace Bishop.Flow.Tests;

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
        Assert.True(ForegroundWindow.IsDiscord(processName));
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
        Assert.False(ForegroundWindow.IsDiscord(processName));
    }
}
