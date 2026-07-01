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

    // The following three tests sit a single term on the include/exclude boundary. With the seed
    // length ("Glossary: " + ".") = 11 chars, MaxPromptTokens = 200, and EstimateTokens(x) =
    // (x + 2) / 3, a lone term of length L is kept iff EstimateTokens(11 + L) <= 200, i.e. L <= 589.
    // Landing exactly on that edge pins down the seed-length term, the first-term separator handling,
    // and the > vs >= budget comparison — none of which the oversized 500-term tests can isolate.

    [Fact]
    public void Curate_SingleTerm_JustOverBudget_ReturnsEmpty()
    {
        // EstimateTokens(11 + 590) = 201 > 200, so the term is dropped — but only because the seed
        // length is *added* to the budget. Mutating that add to a subtract lets the term slip in.
        Assert.Empty(GlossaryPrompt.Curate([new string('a', 590)]));
    }

    [Fact]
    public void Curate_SingleTerm_JustUnderBudget_ReturnsSingle()
    {
        // EstimateTokens(11 + 588) = 200, so the lone term fits — provided no separator is charged to
        // the first term. Always adding the separator would push it to 201 and drop it.
        Assert.Single(GlossaryPrompt.Curate([new string('a', 588)]));
    }

    [Fact]
    public void Curate_SingleTerm_AtExactTokenBudget_ReturnsSingle()
    {
        // EstimateTokens(11 + 587) = 200, landing exactly on MaxPromptTokens. The term is kept under
        // the strict `> MaxPromptTokens` check; relaxing it to `>=` would drop the boundary term.
        Assert.Single(GlossaryPrompt.Curate([new string('a', 587)]));
    }

    [Fact]
    public void Curate_SecondTermTippedOverBySeparator_DropsIt()
    {
        // Two 294-char terms. The first fits; the second's marginal cost is 294 + 2 (the ", "
        // separator), landing EstimateTokens(11 + 294 + 296) = 201 > 200, so it is dropped. Without
        // the separator charged to non-first terms (dropped or subtracted) the estimate falls to 200
        // and the second term slips in — this is the only case that exercises the separator arm.
        IReadOnlyList<string> kept = GlossaryPrompt.Curate([new string('a', 294), new string('b', 294)]);

        Assert.Single(kept);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 2)]
    [InlineData(7, 3)]
    public void EstimateTokens_ReturnsCeilingOfLengthOverThree(int length, int expectedTokens)
    {
        // Independently-computed expectations for (length + 2) / 3, so the assertion pins the actual
        // arithmetic rather than comparing EstimateTokens against its own (possibly mutated) output.
        Assert.Equal(expectedTokens, GlossaryPrompt.EstimateTokens(new string('a', length)));
    }
}
