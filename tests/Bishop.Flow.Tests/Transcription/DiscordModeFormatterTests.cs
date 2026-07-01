using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

public class DiscordModeFormatterTests
{
    [Fact]
    public void Apply_LowercasesAndStripsSentencePunctuation()
    {
        string result = DiscordModeFormatter.Apply("I'll meet John at 3.5 today, see you.");

        result.Should().Be("i'll meet john at 3.5 today see you");
    }

    [Fact]
    public void Apply_KeepsDecimalPointBetweenDigits()
    {
        DiscordModeFormatter.Apply("It is 3.5 metres").Should().Be("it is 3.5 metres");
    }

    [Fact]
    public void Apply_KeepsThousandsSeparatorBetweenDigits()
    {
        DiscordModeFormatter.Apply("Over 1,000 hits").Should().Be("over 1,000 hits");
    }

    [Fact]
    public void Apply_KeepsQuestionAndExclamationMarks()
    {
        DiscordModeFormatter.Apply("Really? No way!").Should().Be("really? no way!");
    }

    [Fact]
    public void Apply_StripsTrailingPeriod()
    {
        DiscordModeFormatter.Apply("See you.").Should().Be("see you");
    }

    [Fact]
    public void Apply_StripsCommaNotBetweenDigits()
    {
        DiscordModeFormatter.Apply("Apples, oranges, and pears").Should().Be("apples oranges and pears");
    }

    [Fact]
    public void Apply_StripsPeriodTouchingOnlyOneDigit()
    {
        // A period with a digit on just one side is sentence punctuation, not a decimal — drop it.
        DiscordModeFormatter.Apply("Call me at 5. ok").Should().Be("call me at 5 ok");
    }

    [Fact]
    public void Apply_StripsLeadingPeriodBeforeDigit()
    {
        // A '.' at index 0 has no left neighbour, so the digit that follows can't rescue it.
        DiscordModeFormatter.Apply(".5 metres").Should().Be("5 metres");
    }

    [Fact]
    public void Apply_StripsTrailingPeriodAfterDigit()
    {
        // A '.' as the last character has no right neighbour, so the digit before it can't rescue it.
        DiscordModeFormatter.Apply("It is 3.").Should().Be("it is 3");
    }

    [Fact]
    public void Apply_StripsPeriodWithLetterLeftDigitRight()
    {
        // Only the right neighbour is a digit; the left is a letter, so it isn't digit-sandwiched.
        DiscordModeFormatter.Apply("a.5").Should().Be("a5");
    }

    [Fact]
    public void Apply_EmptyString_ReturnsEmpty()
    {
        DiscordModeFormatter.Apply(string.Empty).Should().Be(string.Empty);
    }

    [Fact]
    public void Apply_AlreadyLowerNoPunctuation_ReturnsUnchanged()
    {
        DiscordModeFormatter.Apply("hey there").Should().Be("hey there");
    }
}
