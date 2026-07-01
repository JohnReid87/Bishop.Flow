using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

public class GlossaryPromptTests
{
    [Fact]
    public void Build_Null_ReturnsNull()
    {
        Assert.Null(GlossaryPrompt.Build(null));
    }

    [Fact]
    public void Build_EmptyList_ReturnsNull()
    {
        Assert.Null(GlossaryPrompt.Build([]));
    }

    [Fact]
    public void Build_OnlyBlankTerms_ReturnsNull()
    {
        Assert.Null(GlossaryPrompt.Build(["", "   ", "\t"]));
    }

    [Fact]
    public void Build_Terms_ProducesPrefixedCommaSeparatedPrompt()
    {
        string? prompt = GlossaryPrompt.Build(["MediatR", "CQRS", "EF Core"]);

        Assert.Equal("Glossary: MediatR, CQRS, EF Core.", prompt);
    }

    [Fact]
    public void Build_TrimsAndSkipsBlankTerms()
    {
        string? prompt = GlossaryPrompt.Build(["  MediatR  ", "", "   ", "CQRS"]);

        Assert.Equal("Glossary: MediatR, CQRS.", prompt);
    }

    [Fact]
    public void Build_LongList_StaysWithinTokenBudget()
    {
        // Far more terms than can fit; the builder must curate down rather than overrun the window.
        IEnumerable<string> terms = Enumerable.Range(0, 500).Select(i => $"LongJargonTerm{i}");

        string? prompt = GlossaryPrompt.Build(terms);

        Assert.NotNull(prompt);
        Assert.True(GlossaryPrompt.EstimateTokens(prompt) <= GlossaryPrompt.MaxPromptTokens);
    }

    [Fact]
    public void Build_LongList_KeepsLeadingTermsInOrder()
    {
        IEnumerable<string> terms = Enumerable.Range(0, 500).Select(i => $"LongJargonTerm{i}");

        string? prompt = GlossaryPrompt.Build(terms);

        // Curation is order-based: the first term always survives, the last never does.
        Assert.StartsWith("Glossary: LongJargonTerm0,", prompt);
        Assert.DoesNotContain("LongJargonTerm499", prompt);
    }

    [Fact]
    public void Curate_Null_ReturnsEmpty()
    {
        Assert.Empty(GlossaryPrompt.Curate(null));
    }

    [Fact]
    public void Curate_TermsWithinBudget_KeepsAllTrimmedAndSkipsBlanks()
    {
        IReadOnlyList<string> kept = GlossaryPrompt.Curate(["  MediatR  ", "", "   ", "CQRS"]);

        Assert.Equal(new[] { "MediatR", "CQRS" }, kept);
    }

    [Fact]
    public void Curate_LongList_DropsTailAndAgreesWithBuild()
    {
        IEnumerable<string> terms = Enumerable.Range(0, 500).Select(i => $"LongJargonTerm{i}").ToList();

        IReadOnlyList<string> kept = GlossaryPrompt.Curate(terms);

        // The curated subset is exactly what Build sends — same earliest-kept, latest-dropped cut.
        Assert.True(kept.Count is > 0 and < 500);
        Assert.Equal($"Glossary: {string.Join(", ", kept)}.", GlossaryPrompt.Build(terms));
    }
}
