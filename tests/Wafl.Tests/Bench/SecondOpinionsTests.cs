using System.IO;
using Wafl.Bench;
using Wafl.Clips;

namespace Wafl.Tests.Bench;

public class SecondOpinionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"), "compare");

    [Fact]
    public void Compare_MarksTheWordsThatDiffer_AsAccuracyIsScored()
    {
        SecondOpinion opinion = SecondOpinions.Compare("Cohere", "Push the NuGet package.", "push the new get package");

        opinion.Words.Should().Equal("push", "the", "new", "get", "package");
        opinion.Wrong.Should().Equal(false, false, true, true, false);
        opinion.Differs.Should().BeTrue();
        opinion.Text.Should().Be("push the new get package");
    }

    [Fact]
    public void Compare_SameWordsOtherCaseAndPunctuation_Agrees() =>
        SecondOpinions.Compare("Cohere", "Hello, there.", "hello there").Differs.Should().BeFalse();

    [Fact]
    public void Compare_LeavingWordsOut_DiffersWithNoWordOfItsOwnMarked()
    {
        SecondOpinion opinion = SecondOpinions.Compare("Cohere", "Hello there again.", "Hello there.");

        opinion.Differs.Should().BeTrue();
        opinion.Wrong.Should().OnlyContain(wrong => !wrong);
    }

    [Fact]
    public void Transcripts_AndChecks_AreKeptOnDisk()
    {
        var opinions = new SecondOpinions(_dir);
        OtherEngine qwen = OtherEngine.Find("QWEN3")!;
        opinions.Any.Should().BeFalse();

        opinions.Set(qwen, "clip1", new OtherTranscript("Hello.", 812));
        opinions.Save(qwen);
        opinions.MarkChecked("clip1");

        var reopened = new SecondOpinions(_dir);
        reopened.Any.Should().BeTrue();
        reopened.Of(qwen)["clip1"].Should().Be(new OtherTranscript("Hello.", 812));
        reopened.IsChecked("clip1").Should().BeTrue();
        reopened.For("clip1", "Hello there.").Single().Engine.Should().Be("Qwen3-ASR");
        reopened.Disagrees("clip1", "Hello there.").Should().BeTrue();
        reopened.Disagrees("clip1", "hello").Should().BeFalse();
        reopened.For("other clip", "Hello.").Should().BeEmpty();
    }

    [Fact]
    public void Find_UnknownEngine_IsNull() => OtherEngine.Find("whisper").Should().BeNull();

    [Theory]
    [InlineData("said", false, "said")]
    [InlineData("said", true, null)]
    [InlineData(null, false, null)]
    public void ScoredReference_LeavesOutUnreviewedAndUnclearClips(string? reference, bool unclear, string? expected) =>
        new SavedClip { RecordedAt = DateTimeOffset.UnixEpoch, Model = "m", Reference = reference, Unclear = unclear }
            .ScoredReference().Should().Be(expected);

    public void Dispose()
    {
        string root = Path.GetDirectoryName(_dir)!;
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
