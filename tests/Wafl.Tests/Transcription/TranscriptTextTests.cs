using Wafl.Transcription;

namespace Wafl.Tests.Transcription;

public class TranscriptTextTests
{
    [Theory]
    [InlineData("Hello there", "Hello there.")]
    [InlineData("I have 3", "I have 3.")]
    [InlineData("Is that right?", "Is that right?")]
    [InlineData("Stop!", "Stop!")]
    [InlineData("Done.", "Done.")]
    [InlineData("He said \"yes\"", "He said \"yes\"")] // closing quote: leave alone
    [InlineData("(an aside)", "(an aside)")]
    [InlineData("", "")]
    public void EnsureTerminalPunctuation_FillsOnlyMissingEndings(string input, string expected)
    {
        TranscriptText.EnsureTerminalPunctuation(input).Should().Be(expected);
    }

    [Theory]
    [InlineData("Do we need to restart")]
    [InlineData("Can you check this")]
    [InlineData("How long will it take")]
    [InlineData("Okay, is this working")]
    [InlineData("I think that's fine. Should we continue")]
    [InlineData("I've reviewed 66 clips. How many do we need")]
    [InlineData("Already?  So, CAN WE use .NET 10")]
    [InlineData("Thanks!\nWould this work on 3.5")]
    [InlineData("What's the plan")]
    [InlineData("Where’s the file")]
    [InlineData("Yeah, well, are we ready")]
    [InlineData("Am I missing anything")]
    public void EnsureTerminalPunctuation_RecognisesDirectQuestions(string input)
    {
        TranscriptText.EnsureTerminalPunctuation(input).Should().Be(input + "?");
    }

    [Theory]
    [InlineData("Do we need to restart.")]
    [InlineData("Can you check this!")]
    [InlineData("Is that right,")]
    [InlineData("How many do we need?")]
    public void EnsureTerminalPunctuation_RespectsModelPunctuation(string input)
    {
        TranscriptText.EnsureTerminalPunctuation(input).Should().Be(input);
    }

    [Theory]
    [InlineData("Can we do that? I think so")]
    [InlineData("I wonder whether we should continue")]
    [InlineData("Which works reasonably well")]
    [InlineData("When I look at the results, it seems fine")]
    [InlineData("Yeah, do it")]
    [InlineData("Do that first")]
    [InlineData("How long it takes depends on the model")]
    [InlineData("What island life taught me")]
    public void EnsureTerminalPunctuation_LeavesStatementsAndCommandsAsStatements(string input)
    {
        TranscriptText.EnsureTerminalPunctuation(input).Should().Be(input + ".");
    }

    [Fact]
    public void Clean_TrimsAndStripsLeadingPunctuation()
    {
        TranscriptText.Clean("  - Hello there  ").Should().Be("Hello there");
    }
}
