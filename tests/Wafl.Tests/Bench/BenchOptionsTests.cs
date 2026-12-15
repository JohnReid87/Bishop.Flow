using Wafl.Bench;

namespace Wafl.Tests.Bench;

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
    public void Parse_ReadsTheUncertainOptions_WithDefaultsOtherwise()
    {
        BenchOptions.Parse(["uncertain", "--below", "60%", "--min-clips", "3"])
            .Should().Be(new BenchOptions { Command = "uncertain", Below = 60, MinClips = 3 });

        BenchOptions defaults = BenchOptions.Parse(["uncertain"]);
        defaults.Below.Should().Be(70);
        defaults.MinClips.Should().Be(2);
    }

    [Fact]
    public void Parse_ReadsTheConsoleFlag()
    {
        BenchOptions.Parse(["review", "--console", "--all"])
            .Should().Be(new BenchOptions { Command = "review", Console = true, All = true });
    }

    [Fact]
    public void Parse_ReadsTheCompareAndSecondPassOptions()
    {
        BenchOptions.Parse(["compare", "--engine", "qwen3", "--gpu"])
            .Should().Be(new BenchOptions { Command = "compare", Engine = "qwen3", Gpu = true });
        BenchOptions.Parse(["review", "--disagreements"])
            .Should().Be(new BenchOptions { Command = "review", Disagreements = true });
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
    [InlineData("uncertain", "--below", "0")]
    [InlineData("uncertain", "--below", "101")]
    [InlineData("uncertain", "--min-clips", "-1")]
    public void Parse_Mistakes_AreReported(params string[] args)
    {
        Action act = () => BenchOptions.Parse(args);

        act.Should().Throw<BenchUsageException>();
    }
}
