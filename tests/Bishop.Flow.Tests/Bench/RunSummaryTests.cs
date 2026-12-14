using Bishop.Flow.Bench;

namespace Bishop.Flow.Tests.Bench;

public class RunSummaryTests
{
    [Fact]
    public void From_ReportsSpeedOverAllClips_AndAccuracyOverReviewedOnes()
    {
        ClipResult[] results =
        [
            new("a", AudioSeconds: 2, Milliseconds: 100, "x", Reference: "x y", Errors: 1, Words: 2),
            new("b", AudioSeconds: 3, Milliseconds: 300, "x", Reference: null, Errors: 0, Words: 0),
            new("c", AudioSeconds: 5, Milliseconds: 200, "x", Reference: "a b c d e f g h", Errors: 0, Words: 8),
        ];

        RunSummary summary = RunSummary.From(results);

        summary.Clips.Should().Be(3);
        summary.AudioSeconds.Should().Be(10);
        summary.MedianMs.Should().Be(200);
        summary.MaxMs.Should().Be(300);
        summary.RealTimeFactor.Should().BeApproximately(0.06, 1e-9); // 0.6 s to transcribe 10 s
        summary.Reviewed.Should().Be(2);
        summary.WerPercent.Should().BeApproximately(10.0, 1e-9); // 1 error in 10 reference words
    }

    [Fact]
    public void From_WithNoReviewedClips_HasNoAccuracy()
    {
        RunSummary summary = RunSummary.From([new ClipResult("a", 1, 50, "x", null, 0, 0)]);

        summary.Reviewed.Should().Be(0);
        summary.WerPercent.Should().BeNull();
    }

    [Fact]
    public void From_NoClips_IsAllZero()
    {
        RunSummary.From([]).Should().Be(new RunSummary(0, 0, 0, 0, 0, 0, 0, null));
    }

    [Theory]
    [InlineData(0.5, 3)]
    [InlineData(0.95, 5)]
    [InlineData(0.0, 1)]
    public void Percentile_IsNearestRank(double fraction, double expected)
    {
        RunSummary.Percentile([1, 2, 3, 4, 5], fraction).Should().Be(expected);
    }
}
