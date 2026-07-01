using Bishop.Flow.Settings;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Settings;

public class GlossaryFormLogicTests
{
    [Fact]
    public void Parse_SplitsLinesTrimsAndDropsBlanks()
    {
        List<string> terms = GlossaryFormLogic.Parse("  MediatR \n\nCQRS\r\n   \nEF Core");

        Assert.Equal(new[] { "MediatR", "CQRS", "EF Core" }, terms);
    }

    [Fact]
    public void Parse_RemovesCaseInsensitiveDuplicatesKeepingFirst()
    {
        List<string> terms = GlossaryFormLogic.Parse("MediatR\nmediatr\nCQRS\nMediatR");

        Assert.Equal(new[] { "MediatR", "CQRS" }, terms);
    }

    [Fact]
    public void Parse_EmptyText_ReturnsEmptyList()
    {
        Assert.Empty(GlossaryFormLogic.Parse(""));
    }

    [Fact]
    public void DescribeBudget_EmptyText_ReportsNoTerms()
    {
        Assert.Equal("No glossary terms.", GlossaryFormLogic.DescribeBudget(""));
    }

    [Fact]
    public void DescribeBudget_SingleTerm_UsesSingularAndReassures()
    {
        Assert.Equal("1 term — well within budget.", GlossaryFormLogic.DescribeBudget("MediatR"));
    }

    [Fact]
    public void DescribeBudget_SmallList_ReportsCountWithinBudget()
    {
        string text = string.Join('\n', new[] { "MediatR", "CQRS", "EF Core" });

        Assert.Equal("3 terms — well within budget.", GlossaryFormLogic.DescribeBudget(text));
    }

    [Fact]
    public void DescribeBudget_OverCap_NamesKeptTermCount()
    {
        // Far more terms than fit the curation budget; the hint must warn and name how many survive.
        string text = string.Join('\n', Enumerable.Range(0, 500).Select(i => $"LongJargonTerm{i}"));

        string hint = GlossaryFormLogic.DescribeBudget(text);

        int kept = GlossaryPrompt.Curate(GlossaryFormLogic.Parse(text)).Count;
        Assert.Equal($"500 terms — only the first {kept} will be used.", hint);
    }
}
