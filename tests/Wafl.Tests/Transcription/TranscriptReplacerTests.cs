using Wafl.Settings;
using Wafl.Transcription;

namespace Wafl.Tests.Transcription;

public class TranscriptReplacerTests
{
    private static TranscriptReplacer Replacer(params (string Replace, string With)[] rules) =>
        new(rules.Select(r => new ReplacementRule(r.Replace, r.With)));

    [Theory]
    [InlineData("Is the move to waffle done?", "Is the move to Wafl done?")]
    [InlineData("Waffle is the name.", "Wafl is the name.")] // any case
    [InlineData("WAFFLE", "Wafl")]
    [InlineData("I like waffles.", "I like waffles.")] // whole words only
    [InlineData("rewaffle", "rewaffle")]
    [InlineData("waffle2", "waffle2")] // a digit counts as part of the word
    [InlineData("(waffle)", "(Wafl)")] // punctuation is a boundary
    public void Apply_ReplacesWholeWordsIgnoringCase(string transcript, string expected)
    {
        Replacer(("waffle", "Wafl")).Apply(transcript).Should().Be(expected);
    }

    [Theory]
    [InlineData("I write C sharp.", "I write C#.")]
    [InlineData("I write c  sharp", "I write C#")] // any run of spaces
    [InlineData("I write C\tsharp", "I write C#")]
    public void Apply_MatchesPhrasesAcrossWhitespace(string transcript, string expected)
    {
        Replacer(("C sharp", "C#")).Apply(transcript).Should().Be(expected);
    }

    [Fact]
    public void Apply_PrefersTheLongestPhrase()
    {
        TranscriptReplacer replacer = Replacer(("ef", "EF"), ("ef core", "EF Core"));

        replacer.Apply("use ef core, not ef").Should().Be("use EF Core, not EF");
    }

    [Fact]
    public void Apply_NeverRematchesAReplacementsOutput()
    {
        TranscriptReplacer replacer = Replacer(("a", "b"), ("b", "c"));

        replacer.Apply("a b").Should().Be("b c");
    }

    [Fact]
    public void Apply_TreatsRegexCharactersLiterally()
    {
        Replacer(("a.b", "X")).Apply("a.b axb").Should().Be("X axb");
    }

    [Fact]
    public void Constructor_SkipsRulesWithAnEmptySide_AndKeepsTheFirstOfDuplicates()
    {
        TranscriptReplacer replacer = new(
        [
            new("waffle", "Wafl"),
            new("Waffle", "Waffle Co"),
            new("  ", "nothing"),
            new("blank", " "),
            new(null!, "from a hand-edited file"),
        ]);

        replacer.Count.Should().Be(1);
        replacer.Apply("waffle blank").Should().Be("Wafl blank");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Apply_NullOrEmpty_IsReturnedAsIs(string? transcript)
    {
        Replacer(("waffle", "Wafl")).Apply(transcript).Should().Be(transcript);
    }

    [Theory]
    [InlineData("GPU slash CPU.", "GPU/CPU.", false)]
    [InlineData("And slash or.", "And/or.", false)]
    [InlineData("Slash home slash John.", "/home/John.", true)]
    [InlineData("Use it, slash, then.", "Use it,/, then.", false)] // only the spaces beside it
    [InlineData("GPU  slash   CPU.", "GPU/CPU.", false)]
    public void Apply_JoiningRule_RemovesTheSpacesEitherSide(string transcript, string expected, bool joinsPrevious)
    {
        var replacer = new TranscriptReplacer([new ReplacementRule("slash", "/", Join: true)]);

        replacer.Apply(transcript, out bool joins).Should().Be(expected);
        joins.Should().Be(joinsPrevious);
    }

    [Fact]
    public void Apply_JoiningRuleNextToAnotherRule_StillJoins()
    {
        var replacer = new TranscriptReplacer(
        [
            new ReplacementRule("slash", "/", Join: true),
            new ReplacementRule("c sharp", "C#"),
            new ReplacementRule("dot", ".", Join: true),
        ]);

        replacer.Apply("C sharp slash wafl dot dev slash slash x.").Should().Be("C#/wafl.dev//x.");
    }

    [Fact]
    public void Apply_RuleWithoutJoin_KeepsTheSpaces()
    {
        var replacer = new TranscriptReplacer([new ReplacementRule("slash", "/")]);

        replacer.Apply("GPU slash CPU.", out bool joins).Should().Be("GPU / CPU.");
        joins.Should().BeFalse();
    }

    [Fact]
    public void None_LeavesEverythingUnchanged()
    {
        TranscriptReplacer.None.Count.Should().Be(0);
        TranscriptReplacer.None.Apply("waffle").Should().Be("waffle");
    }
}
