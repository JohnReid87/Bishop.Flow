using System.IO;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

public sealed class ParakeetHotwordsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bf-hotwords-" + Guid.NewGuid().ToString("N"));

    public ParakeetHotwordsTests() => Directory.CreateDirectory(_dir);

    [Fact]
    public void FormatTerms_CollapsesWhitespace_AndDropsBlanksAndDuplicates()
    {
        ParakeetHotwords.FormatTerms(["  EF   Core ", "", "   ", "MediatR", "mediatr"])
            .Should().Equal("EF Core", "MediatR");
    }

    [Theory]
    [InlineData("Polly :9", "Polly")]
    [InlineData("Polly :2.5", "Polly")]
    [InlineData("a:b", "a:b")]          // no space before the colon: not a boost suffix
    [InlineData("Section :A", "Section :A")]
    public void FormatTerms_StripsAPerTermBoostSuffix_SoEveryTermUsesTheFixedScore(string term, string expected)
    {
        ParakeetHotwords.FormatTerms([term]).Should().Equal(expected);
    }

    [Theory]
    [InlineData("I asked Claude Claude Claude Claude to review it.", "I asked Claude to review it.")]
    [InlineData("Claude Claude wrote the tests.", "Claude wrote the tests.")]
    [InlineData("Deploy to Azure, Azure, azure after lunch.", "Deploy to Azure after lunch.")]
    [InlineData("The Risk Risk is low.", "The Risk is low.")]
    [InlineData("Use EF Core EF Core here.", "Use EF Core here.")]           // multi-word term
    [InlineData("Target .NET .NET 10.", "Target .NET 10.")]                  // term starting with punctuation
    public void CollapseRepeats_CollapsesBackToBackGlossaryTerms(string text, string expected)
    {
        ParakeetHotwords.CollapseRepeats(text, ["Claude", "Azure", "Risk", "EF Core", ".NET"]).Should().Be(expected);
    }

    [Theory]
    [InlineData("Claude and Claude again.")]          // not back to back
    [InlineData("Claudette Claude spoke.")]           // a different word that merely contains the term
    [InlineData("Claude Claudes are fine.")]
    [InlineData("the the cat")]                       // repeats of non-glossary words are left alone
    public void CollapseRepeats_LeavesOtherTextAlone(string text)
    {
        ParakeetHotwords.CollapseRepeats(text, ["Claude"]).Should().Be(text);
    }

    [Fact]
    public void CollapseRepeats_NoGlossary_IsANoOp()
    {
        ParakeetHotwords.CollapseRepeats("Claude Claude", []).Should().Be("Claude Claude");
    }

    [Fact]
    public void BuildBpeVocab_TurnsTokenIdsIntoNegatedScores()
    {
        ParakeetHotwords.BuildBpeVocab(["<unk> 0", "▁the 5", "er 10", "malformed", ""])
            .Should().Equal("<unk>	0", "▁the	-5", "er	-10");
    }

    [Fact]
    public void Prepare_WithNoUsableTerms_WritesNothing_AndKeepsGreedyDecoding()
    {
        ParakeetHotwords.Prepare(_dir, ["", "  "]).Should().BeNull();

        Directory.GetFiles(_dir).Should().BeEmpty();
    }

    [Fact]
    public void Prepare_WritesTheHotwordsAndVocab_BesideTheModel()
    {
        File.WriteAllLines(Path.Combine(_dir, "tokens.txt"), ["<unk> 0", "▁a 3"]);

        string? hotwords = ParakeetHotwords.Prepare(_dir, ["MediatR", "EF  Core"]);

        hotwords.Should().Be(Path.Combine(_dir, ParakeetHotwords.HotwordsFileName));
        File.ReadAllLines(hotwords!).Should().Equal("MediatR", "EF Core");
        File.ReadAllLines(Path.Combine(_dir, ParakeetHotwords.BpeVocabFileName))
            .Should().Equal("<unk>	0", "▁a	-3");
    }

    [Fact]
    public void BuildConfig_WithHotwords_SwitchesToBeamSearch()
    {
        var greedy = ParakeetTranscriptionService.BuildConfig(_dir, ParakeetModel.Cpu, 4);
        var biased = ParakeetTranscriptionService.BuildConfig(_dir, ParakeetModel.Cpu, 4, Path.Combine(_dir, "hotwords.txt"));

        greedy.DecodingMethod.Should().Be("greedy_search");
        greedy.HotwordsFile.Should().BeNullOrEmpty();

        biased.DecodingMethod.Should().Be("modified_beam_search");
        biased.HotwordsFile.Should().Be(Path.Combine(_dir, "hotwords.txt"));
        biased.HotwordsScore.Should().Be(ParakeetHotwords.Score);
        biased.ModelConfig.ModelingUnit.Should().Be("bpe");
        biased.ModelConfig.BpeVocab.Should().Be(Path.Combine(_dir, ParakeetHotwords.BpeVocabFileName));
        biased.MaxActivePaths.Should().Be(4);
    }

    [Fact]
    public void BuildConfig_OnTheGpu_NarrowsTheBeamTo2()
    {
        var config = ParakeetTranscriptionService.BuildConfig(_dir, ParakeetModel.Gpu, 4, Path.Combine(_dir, "hotwords.txt"));

        config.MaxActivePaths.Should().Be(2);
    }

    [Fact]
    public void BuildConfig_BeamWidth_SetsTheHypothesesKept()
    {
        var config = ParakeetTranscriptionService.BuildConfig(
            _dir, ParakeetModel.Gpu, 4, Path.Combine(_dir, "hotwords.txt"), beamWidth: 3);

        config.MaxActivePaths.Should().Be(3);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }
}
