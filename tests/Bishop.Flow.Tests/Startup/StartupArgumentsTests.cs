using Bishop.Flow.Startup;

namespace Bishop.Flow.Tests.Startup;

public class StartupArgumentsTests
{
    [Fact]
    public void Parse_WithNoArgs_HasNoRelaunchProcessId()
    {
        StartupArguments args = StartupArguments.Parse([]);

        Assert.Null(args.RelaunchAfterProcessId);
    }

    [Fact]
    public void Parse_WithoutRelaunchFlag_HasNoRelaunchProcessId()
    {
        StartupArguments args = StartupArguments.Parse(["--something", "1234"]);

        Assert.Null(args.RelaunchAfterProcessId);
    }

    [Fact]
    public void Parse_WithRelaunchFlagAndPid_ReadsThePid()
    {
        StartupArguments args = StartupArguments.Parse([StartupArguments.RelaunchAfterFlag, "4321"]);

        Assert.Equal(4321, args.RelaunchAfterProcessId);
    }

    [Fact]
    public void Parse_FindsRelaunchFlagAmongOtherArgs()
    {
        StartupArguments args = StartupArguments.Parse(["--first", StartupArguments.RelaunchAfterFlag, "77"]);

        Assert.Equal(77, args.RelaunchAfterProcessId);
    }

    [Fact]
    public void Parse_WithRelaunchFlagButNoValue_HasNoRelaunchProcessId()
    {
        StartupArguments args = StartupArguments.Parse([StartupArguments.RelaunchAfterFlag]);

        Assert.Null(args.RelaunchAfterProcessId);
    }

    [Fact]
    public void Parse_WithNonNumericPid_HasNoRelaunchProcessId()
    {
        StartupArguments args = StartupArguments.Parse([StartupArguments.RelaunchAfterFlag, "not-a-pid"]);

        Assert.Null(args.RelaunchAfterProcessId);
    }

    [Fact]
    public void ForRelaunchAfter_BuildsFlagFollowedByPid()
    {
        Assert.Equal("--relaunch-after 4321", StartupArguments.ForRelaunchAfter(4321));
    }

    [Fact]
    public void ForRelaunchAfter_RoundTripsThroughParse()
    {
        string built = StartupArguments.ForRelaunchAfter(9090);

        StartupArguments parsed = StartupArguments.Parse(built.Split(' '));

        Assert.Equal(9090, parsed.RelaunchAfterProcessId);
    }
}
