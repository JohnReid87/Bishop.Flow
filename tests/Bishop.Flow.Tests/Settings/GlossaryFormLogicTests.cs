using Bishop.Flow.Settings;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Settings;

public class GlossaryFormLogicTests
{
    [Fact]
    public void Parse_SplitsLinesTrimsAndDropsBlanks()
    {
        List<string> terms = GlossaryFormLogic.Parse("  MediatR \n\nCQRS\r\n   \nEF Core");

        terms.Should().Equal(new[] { "MediatR", "CQRS", "EF Core" });
    }

    [Fact]
    public void Parse_RemovesCaseInsensitiveDuplicatesKeepingFirst()
    {
        List<string> terms = GlossaryFormLogic.Parse("MediatR\nmediatr\nCQRS\nMediatR");

        terms.Should().Equal(new[] { "MediatR", "CQRS" });
    }

    [Fact]
    public void Parse_EmptyText_ReturnsEmptyList()
    {
        GlossaryFormLogic.Parse("").Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DescribeHint_GlossaryOff_SaysHowToTurnItOn(bool gpu)
    {
        GlossaryFormLogic.DescribeHint("MediatR", gpu, enabled: false)
            .Should().Contain("off").And.Contain("Use Glossary");
    }

    [Theory]
    [InlineData("", "Add terms")]
    [InlineData("MediatR", "1 term.")]
    [InlineData("MediatR\nCQRS", "2 terms.")]
    public void DescribeHint_Cpu_CountsTermsAndNotesTheSpeedCost(string text, string expected)
    {
        string hint = GlossaryFormLogic.DescribeHint(text, gpu: false, enabled: true);

        hint.Should().StartWith(expected);
        if (text.Length > 0)
        {
            hint.Should().Contain("slightly slower").And.Contain("Use Glossary");
        }
    }

    [Fact]
    public void DescribeHint_Gpu_WarnsThatLongDictationIsMuchSlower()
    {
        GlossaryFormLogic.DescribeHint("MediatR\nCQRS", gpu: true, enabled: true)
            .Should().Be("2 terms. On the GPU a glossary makes long dictation much slower; Use Glossary in the tray menu turns it off.");
    }
}
