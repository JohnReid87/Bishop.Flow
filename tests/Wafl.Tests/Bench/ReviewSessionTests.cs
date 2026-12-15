using System.IO;
using Wafl.Bench;
using Wafl.Clips;

namespace Wafl.Tests.Bench;

public class ReviewSessionTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 14, 21, 30, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"), "clips");

    [Theory]
    [InlineData(null, "Unreviewed")]
    [InlineData("push the nuget package", "Corrected")]
    [InlineData("Push, the new get package!", "Confirmed")]
    public void StatusOf_ComparesTheReferenceAsAccuracyIsScored(string? reference, string expected)
    {
        SavedClip clip = Clip(Start, "Push the new get package.", reference);

        ReviewSession.StatusOf(clip).Should().Be(Enum.Parse<ReviewStatus>(expected));
    }

    [Theory]
    [InlineData("heard", null, "heard")]
    [InlineData("heard", "said", "said")]
    [InlineData(null, null, "")]
    public void StartingText_IsTheCorrectionElseTheModelsText(string? transcript, string? reference, string expected) =>
        ReviewSession.StartingText(Clip(Start, transcript, reference)).Should().Be(expected);

    [Fact]
    public void Items_AreEveryClipOldestFirst_WithProgress()
    {
        ReviewSession session = Session(
            Clip(Start.AddSeconds(1), "second", reference: "second"),
            Clip(Start, "first"),
            Clip(Start.AddSeconds(2), "third", reference: "3rd"));

        session.Items.Select(i => i.Clip.Transcript).Should().Equal("first", "second", "third");
        session.ReviewedCount.Should().Be(2);
        session.Progress.Should().Be("2 of 3 reviewed (1 corrected)");
    }

    [Fact]
    public void NextUnreviewed_LooksAfterTheGivenClip_AndWrapsRound()
    {
        ReviewSession session = Session(
            Clip(Start, "a"),
            Clip(Start.AddSeconds(1), "b", reference: "b"),
            Clip(Start.AddSeconds(2), "c"));
        ReviewItem a = session.Items[0], c = session.Items[2];

        session.NextUnreviewed().Should().BeSameAs(a);
        session.NextUnreviewed(a).Should().BeSameAs(c);
        session.NextUnreviewed(c).Should().BeSameAs(a);
    }

    [Fact]
    public void NextUnreviewed_IsNullWhenEverythingIsReviewed()
    {
        ReviewSession session = Session(Clip(Start, "a", reference: "a"));

        session.NextUnreviewed().Should().BeNull();
    }

    [Fact]
    public void Save_StoresTheTrimmedReference_AndUpdatesTheItem()
    {
        ReviewSession session = Session(Clip(Start, "Push the new get package."));
        ReviewItem item = session.Items[0];
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        session.Save(item, "  Push the NuGet package.  ");

        item.Clip.Reference.Should().Be("Push the NuGet package.");
        item.Status.Should().Be(ReviewStatus.Corrected);
        item.Preview.Should().Be("Push the NuGet package.");
        changed.Should().ContainSingle();
        new ClipLibrary(_dir).List().Single().Clip.Reference.Should().Be("Push the NuGet package.");
    }

    [Fact]
    public void Delete_RemovesTheClipAndItsFiles()
    {
        ReviewSession session = Session(Clip(Start, "a"), Clip(Start.AddSeconds(1), "b"));

        session.Delete(session.Items[0]);

        session.Items.Select(i => i.Clip.Transcript).Should().Equal("b");
        new ClipLibrary(_dir).List().Should().ContainSingle();
    }

    [Fact]
    public void Item_LabelsAndPreviews()
    {
        ReviewSession session = Session(Clip(Start, transcript: "") with { AudioSeconds = 3.24 });
        ReviewItem item = session.Items[0];

        item.Label.Should().Be($"{Start.ToLocalTime():d MMM HH:mm} · 3.2 s");
        item.Preview.Should().Be("(nothing heard)");
    }

    private ReviewSession Session(params SavedClip[] clips)
    {
        var library = new ClipLibrary(_dir);
        foreach (SavedClip clip in clips)
        {
            library.Save([1, 2, 3], clip);
        }

        return new ReviewSession(library);
    }

    private static SavedClip Clip(DateTimeOffset at, string? transcript, string? reference = null) => new()
    {
        RecordedAt = at,
        Model = "parakeet-unified-gpu",
        Transcript = transcript,
        Reference = reference,
    };

    public void Dispose()
    {
        string root = Path.GetDirectoryName(_dir)!;
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
