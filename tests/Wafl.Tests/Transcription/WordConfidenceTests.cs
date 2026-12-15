using Wafl.Transcription;

namespace Wafl.Tests.Transcription;

public class WordConfidenceTests
{
    [Fact]
    public void Group_JoinsPiecesIntoWords_ScoredByTheLeastCertainPiece()
    {
        IReadOnlyList<ScoredWord> words = WordConfidence.Group(
            [" P", "ush", " the", " R", "os", "l", "in"],
            [-0.01, -0.02, -0.01, -0.001, -0.6, -0.4, -0.003]);

        words.Select(w => w.Text).Should().Equal("Push", "the", "Roslin");
        words[0].Confidence.Should().BeApproximately(Math.Exp(-0.02), 1e-9);
        words[2].Confidence.Should().BeApproximately(Math.Exp(-0.6), 1e-9);
    }

    [Fact]
    public void Group_IgnoresPunctuationPieces_AndDropsPunctuationOnlyWords()
    {
        IReadOnlyList<ScoredWord> words = WordConfidence.Group(
            [" Done", ".", " ?"],
            [-0.01, -2.0, -3.0]);

        ScoredWord done = Assert.Single(words);
        done.Text.Should().Be("Done.");
        done.Confidence.Should().BeApproximately(Math.Exp(-0.01), 1e-9);
    }

    [Fact]
    public void Group_MismatchedListsGiveNothing()
    {
        WordConfidence.Group([" a", " b"], [-0.1]).Should().BeEmpty();
    }

    [Fact]
    public void FromResultJson_ReadsSherpaOnnxsTokensAndLogProbs()
    {
        // Trimmed from a real Parakeet result.
        const string json = """
            {"lang": "", "text": "Push the new get", "timestamps": [0.72, 0.72, 0.80, 0.96, 1.12],
             "tokens":[" P", "ush", " the", " new", " get"],
             "ys_log_probs": [-0.001762, -0.000611, -0.011731, -0.009040, -0.083033], "words": []}
            """;

        IReadOnlyList<ScoredWord> words = WordConfidence.FromResultJson(json);

        words.Select(w => w.Text).Should().Equal("Push", "the", "new", "get");
        words[3].Confidence.Should().BeApproximately(0.92, 0.01);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"tokens": [" a"]}""")]
    public void FromResultJson_WithoutTokensOrLogProbs_GivesNothing(string json)
    {
        WordConfidence.FromResultJson(json).Should().BeEmpty();
    }
}
