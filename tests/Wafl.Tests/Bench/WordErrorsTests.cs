using Wafl.Bench;

namespace Wafl.Tests.Bench;

public class WordErrorsTests
{
    [Fact]
    public void Count_IdenticalText_HasNoErrors()
    {
        WordErrors.Count("hello world", "hello world").Should().Be((0, 2));
    }

    [Fact]
    public void Count_IgnoresCasePunctuationAndFillerWords()
    {
        WordErrors.Count("Hello, world.", "um hello world").Should().Be((0, 2));
    }

    [Fact]
    public void Count_TreatsDigitsAndNumberWordsAlike()
    {
        WordErrors.Count("meet at three fifteen", "meet at 3 15").Should().Be((0, 4));
        WordErrors.Count("twenty one", "21").Should().Be((0, 2));
    }

    [Theory]
    [InlineData("the cat sat", "the bat sat", 1)] // substitution
    [InlineData("the cat sat", "the cat sat down", 1)] // insertion
    [InlineData("the cat sat", "the sat", 1)] // deletion
    [InlineData("the cat sat", "", 3)]
    public void Count_CountsTheFewestEdits(string reference, string hypothesis, int errors)
    {
        WordErrors.Count(reference, hypothesis).Should().Be((errors, 3));
    }

    [Fact]
    public void Normalize_KeepsContractionsButDropsQuoteApostrophes()
    {
        WordErrors.Normalize("'Don't' re-run it").Should().Equal("don't", "re", "run", "it");
    }

    [Fact]
    public void WrongWords_MarksSubstitutedAndExtraWords()
    {
        // "new get" for "NuGet": "new" substitutes, "get" is extra.
        WordErrors.WrongWords("Push the NuGet package.", ["Push", "the", "new", "get", "package."])
            .Should().Equal(false, false, true, true, false);
    }

    [Fact]
    public void WrongWords_IgnoresCasePunctuationAndFillers()
    {
        WordErrors.WrongWords("so it works", ["So,", "um", "it", "WORKS."])
            .Should().Equal(false, false, false, false);
    }

    [Fact]
    public void WrongWords_AMissedWordMarksNothing()
    {
        WordErrors.WrongWords("the black cat sat", ["the", "cat", "sat"]).Should().Equal(false, false, false);
    }

    [Fact]
    public void WrongWords_AWordThatBecomesSeveralIsWrongIfAnyPieceIs()
    {
        // "re-run" normalises to "re run".
        WordErrors.WrongWords("re run it", ["re-run", "it"]).Should().Equal(false, false);
        WordErrors.WrongWords("rerun it", ["re-run", "it"]).Should().Equal(true, false);
    }
}
