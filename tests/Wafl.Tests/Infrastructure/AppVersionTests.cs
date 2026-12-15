using Wafl.Infrastructure;

namespace Wafl.Tests.Infrastructure;

public class AppVersionTests
{
    [Theory]
    [InlineData("0.1.1+3ad0900c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a", "0.1.1")]
    [InlineData("0.1.1-2-g3ad0900+3ad0900c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a", "0.1.1-2-g3ad0900")]
    [InlineData("1.2.0-beta.1", "1.2.0-beta.1")]
    public void Format_DropsTheCommitHash(string informational, string expected)
    {
        AppVersion.Format(informational).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Format_NoVersion_SaysSo(string? informational)
    {
        AppVersion.Format(informational).Should().Be("unknown");
    }

    [Fact]
    public void Current_IsThisBuildsVersion()
    {
        AppVersion.Current.Should().NotBeNullOrWhiteSpace().And.NotContain("+");
    }
}
