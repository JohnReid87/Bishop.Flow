using Bishop.Flow.Startup;

namespace Bishop.Flow.Tests.Startup;

public class StartupArgumentsTests
{
    [Fact]
    public void Parse_WithNoArgs_HasNoRelaunchProcessId()
    {
        StartupArguments args = StartupArguments.Parse([]);

        args.RelaunchAfterProcessId.Should().BeNull();
    }

    [Fact]
    public void Parse_WithoutRelaunchFlag_HasNoRelaunchProcessId()
    {
        StartupArguments args = StartupArguments.Parse(["--something", "1234"]);

        args.RelaunchAfterProcessId.Should().BeNull();
    }

    [Fact]
    public void Parse_WithRelaunchFlagAndPid_ReadsThePid()
    {
        StartupArguments args = StartupArguments.Parse([StartupArguments.RelaunchAfterFlag, "4321"]);

        args.RelaunchAfterProcessId.Should().Be(4321);
    }

    [Fact]
    public void Parse_FindsRelaunchFlagAmongOtherArgs()
    {
        StartupArguments args = StartupArguments.Parse(["--first", StartupArguments.RelaunchAfterFlag, "77"]);

        args.RelaunchAfterProcessId.Should().Be(77);
    }

    [Fact]
    public void Parse_WithRelaunchFlagButNoValue_HasNoRelaunchProcessId()
    {
        StartupArguments args = StartupArguments.Parse([StartupArguments.RelaunchAfterFlag]);

        args.RelaunchAfterProcessId.Should().BeNull();
    }

    [Fact]
    public void Parse_WithNonNumericPid_HasNoRelaunchProcessId()
    {
        StartupArguments args = StartupArguments.Parse([StartupArguments.RelaunchAfterFlag, "not-a-pid"]);

        args.RelaunchAfterProcessId.Should().BeNull();
    }

    [Fact]
    public void ForRelaunchAfter_BuildsFlagFollowedByPid()
    {
        StartupArguments.ForRelaunchAfter(4321).Should().Be("--relaunch-after 4321");
    }

    [Fact]
    public void ForRelaunchAfter_RoundTripsThroughParse()
    {
        string built = StartupArguments.ForRelaunchAfter(9090);

        StartupArguments parsed = StartupArguments.Parse(built.Split(' '));

        parsed.RelaunchAfterProcessId.Should().Be(9090);
    }
}
