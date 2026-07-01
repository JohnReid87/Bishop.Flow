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

    [Fact]
    public void DescribeBudget_EmptyText_ReportsNoTerms()
    {
        GlossaryFormLogic.DescribeBudget("").Should().Be("No glossary terms.");
    }

    [Fact]
    public void DescribeBudget_SingleTerm_UsesSingularAndReassures()
    {
        GlossaryFormLogic.DescribeBudget("MediatR").Should().Be("1 term — well within budget.");
    }

    [Fact]
    public void DescribeBudget_SmallList_ReportsCountWithinBudget()
    {
        string text = string.Join('\n', new[] { "MediatR", "CQRS", "EF Core" });

        GlossaryFormLogic.DescribeBudget(text).Should().Be("3 terms — well within budget.");
    }

    [Fact]
    public void DescribeBudget_OverCap_NamesKeptTermCount()
    {
        // Far more terms than fit the curation budget; the hint must warn and name how many survive.
        string text = string.Join('\n', Enumerable.Range(0, 500).Select(i => $"LongJargonTerm{i}"));

        string hint = GlossaryFormLogic.DescribeBudget(text);

        int kept = GlossaryPrompt.Curate(GlossaryFormLogic.Parse(text)).Count;
        hint.Should().Be($"500 terms — only the first {kept} will be used.");
    }
}
