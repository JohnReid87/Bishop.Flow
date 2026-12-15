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
        session.Progress.Should().Be("2 of 3 reviewed (1 corrected, 0 unclear)");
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
    public void StatusOf_UnclearWinsOverAnyReference() =>
        ReviewSession.StatusOf(Clip(Start, "a", reference: "a") with { Unclear = true }).Should().Be(ReviewStatus.Unclear);

    [Fact]
    public void MarkUnclear_StoresIt_AndCountsAsDone()
    {
        ReviewSession session = Session(Clip(Start, "mumble"), Clip(Start.AddSeconds(1), "b"));

        session.MarkUnclear(session.Items[0]);

        session.Items[0].Status.Should().Be(ReviewStatus.Unclear);
        session.Items[0].Pending.Should().BeFalse();
        session.NextUnreviewed().Should().BeSameAs(session.Items[1]);
        session.Progress.Should().Be("1 of 2 reviewed (0 corrected, 1 unclear)");
        new ClipLibrary(_dir).List()[0].Clip.Unclear.Should().BeTrue();
    }

    [Fact]
    public void Save_AfterUnclear_ClearsIt()
    {
        ReviewSession session = Session(Clip(Start, "mumble"));
        session.MarkUnclear(session.Items[0]);

        session.Save(session.Items[0], "mumble");

        session.Items[0].Status.Should().Be(ReviewStatus.Confirmed);
        new ClipLibrary(_dir).List()[0].Clip.Unclear.Should().BeFalse();
    }

    [Fact]
    public void DisagreementsOnly_ListsClipsAnEngineDisagreesOn_AndWorksThroughTheUnchecked()
    {
        var library = Library(
            Clip(Start, "Push the NuGet package.", reference: "Push the NuGet package."),
            Clip(Start.AddSeconds(1), "Hello there.", reference: "Hello there."),
            Clip(Start.AddSeconds(2), "Mumble.") with { Unclear = true });
        IReadOnlyList<(string Id, SavedClip Clip)> clips = library.List();
        var opinions = new SecondOpinions(Path.Combine(Path.GetDirectoryName(_dir)!, "compare"));
        OtherEngine cohere = OtherEngine.All[0];
        opinions.Set(cohere, clips[0].Id, new OtherTranscript("Push the new get package.", 1));
        opinions.Set(cohere, clips[1].Id, new OtherTranscript("Hello there", 1));
        opinions.Set(cohere, clips[2].Id, new OtherTranscript("Something else.", 1));

        var session = new ReviewSession(library, opinions, disagreementsOnly: true);

        session.Items.Select(i => i.Id).Should().Equal(clips[0].Id); // agreeing and unclear clips left out
        session.Progress.Should().Be("0 of 1 disagreements checked (0 corrected, 0 unclear)");
        session.OpinionsOf(session.Items[0]).Single().Differs.Should().BeTrue();

        session.Save(session.Items[0], "Push the NuGet package.");

        opinions.IsChecked(clips[0].Id).Should().BeTrue();
        session.NextUnreviewed().Should().BeNull();
        // A later pass keeps the checked clip listed, as done.
        new ReviewSession(library, opinions, disagreementsOnly: true).Items.Single().Pending.Should().BeFalse();
    }

    [Fact]
    public void DisagreementsOnly_PutsTheMostDisputedFirst_ThenOldest()
    {
        var library = Library(
            Clip(Start, "one", reference: "one"),
            Clip(Start.AddSeconds(1), "two", reference: "two"),
            Clip(Start.AddSeconds(2), "three", reference: "three"));
        IReadOnlyList<(string Id, SavedClip Clip)> clips = library.List();
        var opinions = new SecondOpinions(Path.Combine(Path.GetDirectoryName(_dir)!, "compare"));
        foreach (OtherEngine engine in OtherEngine.All)
        {
            opinions.Set(engine, clips[0].Id, new OtherTranscript("won", 1));
            opinions.Set(engine, clips[2].Id, new OtherTranscript("tree", 1));
        }

        opinions.Set(OtherEngine.All[0], clips[1].Id, new OtherTranscript("too", 1));
        opinions.Set(OtherEngine.All[1], clips[2].Id, new OtherTranscript("three", 1)); // one engine agrees

        var session = new ReviewSession(library, opinions, disagreementsOnly: true);

        session.Items.Select(i => i.Id).Should().Equal(clips[0].Id, clips[2].Id, clips[1].Id);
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

    private ReviewSession Session(params SavedClip[] clips) => new(Library(clips));

    private ClipLibrary Library(params SavedClip[] clips)
    {
        var library = new ClipLibrary(_dir);
        foreach (SavedClip clip in clips)
        {
            library.Save([1, 2, 3], clip);
        }

        return library;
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
