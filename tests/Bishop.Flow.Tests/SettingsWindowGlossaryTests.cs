using Bishop.Flow.Settings;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests;

public class SettingsWindowGlossaryTests
{
    [Fact]
    public void ParseGlossary_SplitsLinesTrimsAndDropsBlanks()
    {
        List<string> terms = SettingsWindow.ParseGlossary("  MediatR \n\nCQRS\r\n   \nEF Core");

        Assert.Equal(new[] { "MediatR", "CQRS", "EF Core" }, terms);
    }

    [Fact]
    public void ParseGlossary_RemovesCaseInsensitiveDuplicatesKeepingFirst()
    {
        List<string> terms = SettingsWindow.ParseGlossary("MediatR\nmediatr\nCQRS\nMediatR");

        Assert.Equal(new[] { "MediatR", "CQRS" }, terms);
    }

    [Fact]
    public void ParseGlossary_EmptyText_ReturnsEmptyList()
    {
        Assert.Empty(SettingsWindow.ParseGlossary(""));
    }

    [Fact]
    public void DescribeGlossaryBudget_EmptyText_ReportsNoTerms()
    {
        Assert.Equal("No glossary terms.", SettingsWindow.DescribeGlossaryBudget(""));
    }

    [Fact]
    public void DescribeGlossaryBudget_SingleTerm_UsesSingularAndReassures()
    {
        Assert.Equal("1 term — well within budget.", SettingsWindow.DescribeGlossaryBudget("MediatR"));
    }

    [Fact]
    public void DescribeGlossaryBudget_SmallList_ReportsCountWithinBudget()
    {
        string text = string.Join('\n', new[] { "MediatR", "CQRS", "EF Core" });

        Assert.Equal("3 terms — well within budget.", SettingsWindow.DescribeGlossaryBudget(text));
    }

    [Fact]
    public void DescribeGlossaryBudget_OverCap_NamesKeptTermCount()
    {
        // Far more terms than fit the curation budget; the hint must warn and name how many survive.
        string text = string.Join('\n', Enumerable.Range(0, 500).Select(i => $"LongJargonTerm{i}"));

        string hint = SettingsWindow.DescribeGlossaryBudget(text);

        int kept = GlossaryPrompt.Curate(SettingsWindow.ParseGlossary(text)).Count;
        Assert.Equal($"500 terms — only the first {kept} will be used.", hint);
    }
}
