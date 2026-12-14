using Bishop.Flow.Bench;

namespace Bishop.Flow.Tests.Bench;

public class BenchOptionsTests
{
    [Fact]
    public void Parse_ReadsTheCommandOptionsAndFlags()
    {
        BenchOptions options = BenchOptions.Parse(
            ["RUN", "--model", "parakeet-unified", "--glossary", "--threads", "8", "--beam", "2", "--label", "baseline", "--clips", @"C:\clips"]);

        options.Should().Be(new BenchOptions
        {
            Command = "run",
            Model = "parakeet-unified",
            Glossary = true,
            Threads = 8,
            Beam = 2,
            Label = "baseline",
            ClipsFolder = @"C:\clips",
        });
    }

    [Fact]
    public void Parse_NoArguments_HasNoCommand()
    {
        BenchOptions.Parse([]).Command.Should().BeEmpty();
    }

    [Theory]
    [InlineData("run", "--bogus")]
    [InlineData("run", "--model")]
    [InlineData("run", "--threads", "many")]
    public void Parse_Mistakes_AreReported(params string[] args)
    {
        Action act = () => BenchOptions.Parse(args);

        act.Should().Throw<BenchUsageException>();
    }
}
