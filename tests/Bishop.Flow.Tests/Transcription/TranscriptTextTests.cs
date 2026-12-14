using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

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
    public void EnsureTerminalPunctuation_AddsAFullStopOnlyAfterALetterOrDigit(string input, string expected)
    {
        TranscriptText.EnsureTerminalPunctuation(input).Should().Be(expected);
    }

    [Fact]
    public void Clean_TrimsAndStripsLeadingPunctuation()
    {
        TranscriptText.Clean("  - Hello there  ").Should().Be("Hello there");
    }
}
