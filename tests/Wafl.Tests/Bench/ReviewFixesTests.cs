using Wafl.Bench;

namespace Wafl.Tests.Bench;

public class ReviewFixesTests
{
    [Theory]
    [InlineData("Roslin = Roslyn", true)]
    [InlineData("The whole corrected sentence.", false)]
    public void AreFixes_WhenTheAnswerHasAnEqualsSign(string answer, bool expected) =>
        ReviewFixes.AreFixes(answer).Should().Be(expected);

    [Fact]
    public void Apply_ReplacesWholeWordsIgnoringCase_InOrder()
    {
        ReviewFixes.Apply("Push the new get package after the Roslin analyzer passes.", "roslin = Roslyn; new get = NuGet")
            .Should().Be(("Push the NuGet package after the Roslyn analyzer passes.", (string?)null));
    }

    [Fact]
    public void Apply_ReplacesEveryOccurrence_ButNotInsideOtherWords()
    {
        ReviewFixes.Apply("Waffle, waffles and Waffle.", "waffle = Wafl")
            .Should().Be(("Wafl, waffles and Wafl.", (string?)null));
    }

    [Fact]
    public void Apply_MatchesAPhraseAcrossExtraSpaces()
    {
        ReviewFixes.Apply("It's C  sharp code.", "c sharp = C#").Should().Be(("It's C# code.", (string?)null));
    }

    [Fact]
    public void Apply_AnEmptyRightSideDeletes_AndTidiesTheSpacing()
    {
        ReviewFixes.Apply("So I think it it works .", "it it = it; so =")
            .Should().Be(("I think it works.", (string?)null));
    }

    [Fact]
    public void Apply_KeepsADollarSignLiteral()
    {
        ReviewFixes.Apply("It costs five.", "five = $5").Should().Be(("It costs $5.", (string?)null));
    }

    [Theory]
    [InlineData("Roslin = Roslyn; banana = apple", "\"banana\" isn't in the text.")]
    [InlineData(" = Roslyn", "\"= Roslyn\" has nothing to replace.")]
    [InlineData("Roslin = Roslyn; oops", "\"oops\" isn't a fix: write it as wrong = right.")]
    public void Apply_ReportsAFixThatCantBeApplied(string answer, string error)
    {
        ReviewFixes.Apply("the Roslin analyzer", answer).Should().Be(((string?)null, error));
    }
}
