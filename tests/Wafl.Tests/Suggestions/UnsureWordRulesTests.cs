using Wafl.Suggestions;
using Wafl.Transcription;

namespace Wafl.Tests.Suggestions;

public class UnsureWordRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Record_CountsUnsureWords_AndIgnoresSureOnesNotYetCounted()
    {
        var log = new UnsureWords();

        UnsureWordRules.Record(log, [new("The", 0.99), new("UberP.", 0.4), new("inbox", 0.95)], Now);

        log.Words.Keys.Should().Equal("uberp");
        log.Words["uberp"].Should().BeEquivalentTo(new UnsureWord
        {
            Spelling = "UberP", Uses = 1, Unsure = 1, UnsureDictations = 1, LastSeen = Now,
        });
    }

    [Fact]
    public void Record_OnceCounted_CountsSureUsesToo_AndEachDictationOnce()
    {
        var log = new UnsureWords();
        UnsureWordRules.Record(log, [new("UberP", 0.4), new("uberp", 0.5)], Now);

        UnsureWordRules.Record(log, [new("UberP", 0.9)], Now.AddMinutes(1));

        UnsureWord word = log.Words["uberp"];
        (word.Uses, word.Unsure, word.UnsureDictations).Should().Be((3, 2, 1));
        word.Spelling.Should().Be("uberp"); // the last unsure spelling, kept through a sure use
        word.LastSeen.Should().Be(Now.AddMinutes(1));
    }

    [Theory]
    [InlineData(2, 2, 4, true)]   // two dictations, half its uses
    [InlineData(1, 3, 3, false)]  // one dictation: a one-off
    [InlineData(2, 2, 5, false)]  // under half its uses
    public void MeetsCounts_NeedsTwoDictationsAndHalfItsUses(int dictations, int unsure, int uses, bool expected) =>
        UnsureWordRules.MeetsCounts(new UnsureWord { UnsureDictations = dictations, Unsure = unsure, Uses = uses })
            .Should().Be(expected);

    [Fact]
    public void IsSuggested_LeavesOutRealWordsUncheckedWordsDismissalsLettersAndCoveredWords()
    {
        var counts = new UnsureWord { UnsureDictations = 2, Unsure = 2, Uses = 2, RealWord = false };
        var covered = new HashSet<string> { "velopack" };

        UnsureWordRules.IsSuggested("uberp", counts, covered).Should().BeTrue();
        UnsureWordRules.IsSuggested("uberp", counts with { RealWord = true }, covered).Should().BeFalse();
        UnsureWordRules.IsSuggested("uberp", counts with { RealWord = null }, covered).Should().BeFalse();
        UnsureWordRules.IsSuggested("uberp", counts with { Dismissed = true }, covered).Should().BeFalse();
        UnsureWordRules.IsSuggested("f", counts, covered).Should().BeFalse();
        UnsureWordRules.IsSuggested("velopack", counts, covered).Should().BeFalse();
    }

    [Fact]
    public void Covered_IsReplacementsAndGlossaryTermsAsKeys() =>
        UnsureWordRules.Covered(["Waffle", "c sharp"], ["VeloPack."]).Should().BeEquivalentTo(["waffle", "c sharp", "velopack"]);

    [Fact]
    public void Record_PastTheCap_DropsTheLeastRecentlySeenUndecidedWords()
    {
        var log = new UnsureWords();
        log.Words["dismissed"] = new UnsureWord { Dismissed = true, LastSeen = Now.AddYears(-2) };
        log.Words["notified"] = new UnsureWord { Notified = true, LastSeen = Now.AddYears(-2) };
        for (int i = 0; i < UnsureWordRules.MaxWords - 2; i++)
        {
            log.Words[$"w{i}"] = new UnsureWord { LastSeen = Now.AddDays(-1000 + i) };
        }

        UnsureWordRules.Record(log, [new("newword", 0.3)], Now);

        log.Words.Count.Should().Be(UnsureWordRules.MaxWords);
        log.Words.Keys.Should().Contain(["dismissed", "notified", "newword"]).And.NotContain("w0");
    }
}
