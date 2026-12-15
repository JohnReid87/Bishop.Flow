using Wafl.Bench;
using Wafl.Transcription;

namespace Wafl.Tests.Bench;

public class UncertainWordsTests
{
    [Fact]
    public void Suggest_NeedsTheWordUnsureInEnoughClipsAndMostOfItsUses()
    {
        ScoredClip[] clips =
        [
            Clip("a", ("Flocal", 0.5), ("the", 0.99), ("Wafl.", 0.4)),
            Clip("b", ("flocal.", 0.6), ("the", 0.6), ("Wafl", 0.99)),
            Clip("c", ("the", 0.99), ("Wafl", 0.99)),
        ];

        IReadOnlyList<UncertainWord> suggestions = UncertainWords.Suggest(clips, below: 0.7, minClips: 2, minShare: 0.5);

        // "the" was unsure once of three uses, "Wafl" once in one clip: only "flocal" passes.
        UncertainWord flocal = Assert.Single(suggestions);
        flocal.Should().BeEquivalentTo(new UncertainWord("flocal", ["Flocal", "flocal"], 2, 2, 2, 0.55, 0, 0));
    }

    [Fact]
    public void Suggest_CountsHowOftenTheUnsureTimesWereReallyWrong()
    {
        ScoredClip[] clips =
        [
            Clip("a", [true, false], ("Uberp", 0.3), ("inbox", 0.99)),
            Clip("b", [false], ("Uberp", 0.5)),
            Clip("c", null, ("uberp", 0.4)),
        ];

        UncertainWord uberp = Assert.Single(UncertainWords.Suggest(clips, 0.7, 2, 0.5));

        (uberp.Low, uberp.ReviewedLow, uberp.ReviewedLowWrong).Should().Be((3, 2, 1));
    }

    [Fact]
    public void Suggest_OrdersByHowOftenUnsure()
    {
        ScoredClip[] clips =
        [
            Clip("a", ("one", 0.1), ("two", 0.1)),
            Clip("b", ("one", 0.1), ("two", 0.1)),
            Clip("c", ("two", 0.1)),
        ];

        UncertainWords.Suggest(clips, 0.7, 2, 0.5).Select(s => s.Word).Should().Equal("two", "one");
    }

    [Fact]
    public void LeaveOutRealWords_SetsAsideDictionaryWordsAndSingleLetters()
    {
        UncertainWord[] suggestions =
        [
            Suggestion("uberp", "UberP"),
            Suggestion("realizing", "realizing"),
            Suggestion("f", "F"),
            Suggestion("colour", "colur", "colour"),
        ];

        (IReadOnlyList<UncertainWord> kept, IReadOnlyList<UncertainWord> leftOut) =
            UncertainWords.LeaveOutRealWords(suggestions, word => word is "realizing" or "colour");

        kept.Select(s => s.Word).Should().Equal("uberp");
        leftOut.Select(s => s.Word).Should().Equal("realizing", "f", "colour");
    }

    [Fact]
    public void Score_ReportsFlaggedAndWrongPerThreshold_OverReviewedClipsOnly()
    {
        ScoredClip[] clips =
        [
            Clip("a", [true, false, true], ("x", 0.4), ("y", 0.65), ("z", 0.95)),
            Clip("b", null, ("w", 0.1)),
        ];

        IReadOnlyList<ThresholdScore> scores = UncertainWords.Score(clips, [0.5, 0.7]);

        scores.Should().Equal(new ThresholdScore(0.5, 1, 1, 2), new ThresholdScore(0.7, 2, 1, 2));
        scores[1].Precision.Should().Be(0.5);
        scores[1].Recall.Should().Be(0.5);
    }

    [Fact]
    public void ThresholdScore_HasNoSharesWithNothingToDivideBy()
    {
        var score = new ThresholdScore(0.5, 0, 0, 0);

        score.Precision.Should().BeNull();
        score.Recall.Should().BeNull();
    }

    [Fact]
    public void ConfidentMistakes_AreTheWrongWordsAtOrOverTheThreshold()
    {
        ScoredClip[] clips =
        [
            Clip("a", [true, true, false], ("get", 0.92), ("Roslin", 0.54), ("fine", 0.99)),
            Clip("b", [true], ("get", 0.9)),
            Clip("c", null, ("get", 0.95)),
        ];

        var mistake = Assert.Single(UncertainWords.ConfidentMistakes(clips, 0.7));

        mistake.Word.Should().Be("get");
        mistake.Count.Should().Be(2);
        mistake.AverageConfidence.Should().BeApproximately(0.91, 1e-9);
    }

    private static UncertainWord Suggestion(string word, params string[] spellings) =>
        new(word, spellings, 2, 2, 2, 0.5, 0, 0);

    private static ScoredClip Clip(string id, params (string Text, double Confidence)[] words) =>
        Clip(id, null, words);

    private static ScoredClip Clip(string id, bool[]? wrong, params (string Text, double Confidence)[] words) =>
        new(id, [.. words.Select(w => new ScoredWord(w.Text, w.Confidence))], wrong);
}
