using System.IO;
using System.Text.Json;
using Wafl.Clips;

namespace Wafl.Tests.Clips;

public class ClipLibraryTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 14, 21, 30, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"), "clips");

    [Fact]
    public void Save_WritesTheAudioAndItsDetailsNamedByTimestamp()
    {
        var library = new ClipLibrary(_dir);

        library.Save([1, 2, 3, 4], Clip(Start, transcript: "hello world"));

        string stem = Path.Combine(_dir, "20261214-213000-000");
        File.ReadAllBytes(stem + ".wav").Should().Equal(1, 2, 3, 4);
        SavedClip saved = ReadDetails(stem + ".json");
        saved.Transcript.Should().Be("hello world");
        saved.Model.Should().Be("parakeet-unified-gpu");
        saved.Reference.Should().BeNull();
    }

    [Fact]
    public void Save_SameMillisecondTwice_KeepsBoth()
    {
        var library = new ClipLibrary(_dir);

        library.Save([1], Clip(Start));
        library.Save([2], Clip(Start));

        File.ReadAllBytes(Path.Combine(_dir, "20261214-213000-000.wav")).Should().Equal(1);
        File.ReadAllBytes(Path.Combine(_dir, "20261214-213000-000-2.wav")).Should().Equal(2);
    }

    [Fact]
    public void Measure_CountsClipsAndTheirSize_AndIsEmptyBeforeTheFirstSave()
    {
        var library = new ClipLibrary(_dir);
        library.Measure().Should().Be((0, 0L));

        library.Save(new byte[1000], Clip(Start));
        library.Save(new byte[1000], Clip(Start.AddSeconds(1)));

        (int clips, long bytes) = library.Measure();
        clips.Should().Be(2);
        // Both the audio and the details count towards the size.
        bytes.Should().BeGreaterThan(2000);
    }

    [Fact]
    public void Save_PastTheCap_DeletesTheOldestUnreviewedClipsFirst_AndKeepsReviewedOnes()
    {
        // Room for about two clips: each is 1,000 bytes of audio plus a few hundred bytes of details.
        var library = new ClipLibrary(_dir, maxBytes: 3000);

        library.Save(new byte[1000], Clip(Start, reference: "the oldest, but reviewed"));
        library.Save(new byte[1000], Clip(Start.AddSeconds(1)));
        library.Save(new byte[1000], Clip(Start.AddSeconds(2)));

        string[] remaining = Directory.GetFiles(_dir, "*.wav").Select(Path.GetFileName).Order().ToArray()!;
        remaining.Should().Equal("20261214-213000-000.wav", "20261214-213002-000.wav");
        File.Exists(Path.Combine(_dir, "20261214-213001-000.json")).Should().BeFalse();
    }

    [Fact]
    public void DeleteAll_RemovesEveryClipIncludingReviewedOnes_AndReturnsTheCount()
    {
        var library = new ClipLibrary(_dir);
        library.Save([1], Clip(Start, reference: "reviewed"));
        library.Save([2], Clip(Start.AddSeconds(1)));

        library.DeleteAll().Should().Be(2);

        library.Measure().Should().Be((0, 0L));
    }

    [Fact]
    public void List_ReturnsClipsOldestFirst_AndSkipsOnesWithUnreadableDetails()
    {
        var library = new ClipLibrary(_dir);
        library.Save([1], Clip(Start.AddSeconds(1), transcript: "second"));
        library.Save([2], Clip(Start, transcript: "first"));
        library.Save([3], Clip(Start.AddSeconds(2), transcript: "damaged"));
        File.WriteAllText(Path.Combine(_dir, "20261214-213002-000.json"), "{ not json");

        IReadOnlyList<(string Id, SavedClip Clip)> clips = library.List();

        clips.Select(c => c.Id).Should().Equal("20261214-213000-000", "20261214-213001-000");
        clips.Select(c => c.Clip.Transcript).Should().Equal("first", "second");
        library.ReadAudio("20261214-213000-000").Should().Equal(2);
    }

    [Fact]
    public void SetReference_MarksTheClipReviewed_AndKeepsItsOtherDetails()
    {
        var library = new ClipLibrary(_dir);
        library.Save([1], Clip(Start, transcript: "hello wold"));

        library.SetReference("20261214-213000-000", "hello world");

        SavedClip clip = library.List().Single().Clip;
        clip.Reference.Should().Be("hello world");
        clip.Transcript.Should().Be("hello wold");
    }

    [Fact]
    public void MarkUnclear_ThenSetReference_ClearsIt()
    {
        var library = new ClipLibrary(_dir);
        library.Save([1], Clip(Start, transcript: "mumble"));

        library.MarkUnclear("20261214-213000-000");
        library.List().Single().Clip.Unclear.Should().BeTrue();

        library.SetReference("20261214-213000-000", "mumble");
        library.List().Single().Clip.Should().Match<SavedClip>(c => !c.Unclear && c.Reference == "mumble");
    }

    [Fact]
    public void Save_PastTheCap_KeepsUnclearClips()
    {
        var library = new ClipLibrary(_dir, maxBytes: 3000);
        library.Save(new byte[1000], Clip(Start) with { Unclear = true });
        library.Save(new byte[1000], Clip(Start.AddSeconds(1)));
        library.Save(new byte[1000], Clip(Start.AddSeconds(2)));

        File.Exists(Path.Combine(_dir, "20261214-213000-000.wav")).Should().BeTrue();
        File.Exists(Path.Combine(_dir, "20261214-213001-000.wav")).Should().BeFalse();
    }

    [Fact]
    public void Delete_RemovesJustThatClip()
    {
        var library = new ClipLibrary(_dir);
        library.Save([1], Clip(Start));
        library.Save([2], Clip(Start.AddSeconds(1)));

        library.Delete("20261214-213000-000");

        library.List().Select(c => c.Id).Should().Equal("20261214-213001-000");
    }

    [Fact]
    public void List_BeforeAnySave_IsEmpty()
    {
        new ClipLibrary(_dir).List().Should().BeEmpty();
    }

    [Fact]
    public void DeleteAll_BeforeAnySave_IsANoOp()
    {
        new ClipLibrary(_dir).DeleteAll().Should().Be(0);
    }

    private static SavedClip Clip(DateTimeOffset at, string? transcript = "text", string? reference = null) => new()
    {
        RecordedAt = at,
        Model = "parakeet-unified-gpu",
        Transcript = transcript,
        Reference = reference,
    };

    private static SavedClip ReadDetails(string path) =>
        JsonSerializer.Deserialize<SavedClip>(
            File.ReadAllText(path), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!;

    public void Dispose()
    {
        string root = Path.GetDirectoryName(_dir)!;
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
