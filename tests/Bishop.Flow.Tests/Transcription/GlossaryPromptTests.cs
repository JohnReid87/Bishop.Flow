using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

public class GlossaryPromptTests
{
    [Fact]
    public void Build_Null_ReturnsNull()
    {
        GlossaryPrompt.Build(null).Should().BeNull();
    }

    [Fact]
    public void Build_EmptyList_ReturnsNull()
    {
        GlossaryPrompt.Build([]).Should().BeNull();
    }

    [Fact]
    public void Build_OnlyBlankTerms_ReturnsNull()
    {
        GlossaryPrompt.Build(["", "   ", "\t"]).Should().BeNull();
    }

    [Fact]
    public void Build_Terms_ProducesPrefixedCommaSeparatedPrompt()
    {
        string? prompt = GlossaryPrompt.Build(["MediatR", "CQRS", "EF Core"]);

        prompt.Should().Be("Glossary: MediatR, CQRS, EF Core.");
    }

    [Fact]
    public void Build_TrimsAndSkipsBlankTerms()
    {
        string? prompt = GlossaryPrompt.Build(["  MediatR  ", "", "   ", "CQRS"]);

        prompt.Should().Be("Glossary: MediatR, CQRS.");
    }

    [Fact]
    public void Build_LongList_KeepsLeadingTermsInOrder()
    {
        IEnumerable<string> terms = Enumerable.Range(0, 500).Select(i => $"LongJargonTerm{i}");

        string? prompt = GlossaryPrompt.Build(terms);

        // Curation is order-based: the first term always survives, the last never does.
        prompt.Should().StartWith("Glossary: LongJargonTerm0,");
        prompt.Should().NotContain("LongJargonTerm499");
    }

    [Fact]
    public void Curate_Null_ReturnsEmpty()
    {
        GlossaryPrompt.Curate(null).Should().BeEmpty();
    }

    [Fact]
    public void Curate_TermsWithinBudget_KeepsAllTrimmedAndSkipsBlanks()
    {
        IReadOnlyList<string> kept = GlossaryPrompt.Curate(["  MediatR  ", "", "   ", "CQRS"]);

        kept.Should().Equal(new[] { "MediatR", "CQRS" });
    }

    [Fact]
    public void Curate_LongList_DropsTailAndAgreesWithBuild()
    {
        IEnumerable<string> terms = Enumerable.Range(0, 500).Select(i => $"LongJargonTerm{i}").ToList();

        IReadOnlyList<string> kept = GlossaryPrompt.Curate(terms);

        // The curated subset is exactly what Build sends — same earliest-kept, latest-dropped cut.
        (kept.Count is > 0 and < 500).Should().BeTrue();
        GlossaryPrompt.Build(terms).Should().Be($"Glossary: {string.Join(", ", kept)}.");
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
        GlossaryPrompt.Curate([new string('a', 590)]).Should().BeEmpty();
    }

    [Fact]
    public void Curate_SingleTerm_JustUnderBudget_ReturnsSingle()
    {
        // EstimateTokens(11 + 588) = 200, so the lone term fits — provided no separator is charged to
        // the first term. Always adding the separator would push it to 201 and drop it.
        GlossaryPrompt.Curate([new string('a', 588)]).Should().ContainSingle();
    }

    [Fact]
    public void Curate_SingleTerm_AtExactTokenBudget_ReturnsSingle()
    {
        // EstimateTokens(11 + 587) = 200, landing exactly on MaxPromptTokens. The term is kept under
        // the strict `> MaxPromptTokens` check; relaxing it to `>=` would drop the boundary term.
        GlossaryPrompt.Curate([new string('a', 587)]).Should().ContainSingle();
    }

    [Fact]
    public void Curate_SecondTermTippedOverBySeparator_DropsIt()
    {
        // Two 294-char terms. The first fits; the second's marginal cost is 294 + 2 (the ", "
        // separator), landing EstimateTokens(11 + 294 + 296) = 201 > 200, so it is dropped. Without
        // the separator charged to non-first terms (dropped or subtracted) the estimate falls to 200
        // and the second term slips in — this is the only case that exercises the separator arm.
        IReadOnlyList<string> kept = GlossaryPrompt.Curate([new string('a', 294), new string('b', 294)]);

        kept.Should().ContainSingle();
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 2)]
    [InlineData(7, 3)]
    public void EstimateTokens_ReturnsCeilingOfLengthOverThree(int length, int expectedTokens)
    {
        // Independently-computed expectations for (length + 2) / 3, so the assertion pins the actual
        // arithmetic rather than comparing EstimateTokens against its own (possibly mutated) output.
        GlossaryPrompt.EstimateTokens(new string('a', length)).Should().Be(expectedTokens);
    }
}
