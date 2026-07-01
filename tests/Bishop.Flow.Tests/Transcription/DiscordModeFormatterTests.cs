using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

public class DiscordModeFormatterTests
{
    [Fact]
    public void Apply_LowercasesAndStripsSentencePunctuation()
    {
        string result = DiscordModeFormatter.Apply("I'll meet John at 3.5 today, see you.");

        Assert.Equal("i'll meet john at 3.5 today see you", result);
    }

    [Fact]
    public void Apply_KeepsDecimalPointBetweenDigits()
    {
        Assert.Equal("it is 3.5 metres", DiscordModeFormatter.Apply("It is 3.5 metres"));
    }

    [Fact]
    public void Apply_KeepsThousandsSeparatorBetweenDigits()
    {
        Assert.Equal("over 1,000 hits", DiscordModeFormatter.Apply("Over 1,000 hits"));
    }

    [Fact]
    public void Apply_KeepsQuestionAndExclamationMarks()
    {
        Assert.Equal("really? no way!", DiscordModeFormatter.Apply("Really? No way!"));
    }

    [Fact]
    public void Apply_StripsTrailingPeriod()
    {
        Assert.Equal("see you", DiscordModeFormatter.Apply("See you."));
    }

    [Fact]
    public void Apply_StripsCommaNotBetweenDigits()
    {
        Assert.Equal("apples oranges and pears", DiscordModeFormatter.Apply("Apples, oranges, and pears"));
    }

    [Fact]
    public void Apply_StripsPeriodTouchingOnlyOneDigit()
    {
        // A period with a digit on just one side is sentence punctuation, not a decimal — drop it.
        Assert.Equal("call me at 5 ok", DiscordModeFormatter.Apply("Call me at 5. ok"));
    }

    [Fact]
    public void Apply_StripsLeadingPeriodBeforeDigit()
    {
        // A '.' at index 0 has no left neighbour, so the digit that follows can't rescue it.
        Assert.Equal("5 metres", DiscordModeFormatter.Apply(".5 metres"));
    }

    [Fact]
    public void Apply_StripsTrailingPeriodAfterDigit()
    {
        // A '.' as the last character has no right neighbour, so the digit before it can't rescue it.
        Assert.Equal("it is 3", DiscordModeFormatter.Apply("It is 3."));
    }

    [Fact]
    public void Apply_StripsPeriodWithLetterLeftDigitRight()
    {
        // Only the right neighbour is a digit; the left is a letter, so it isn't digit-sandwiched.
        Assert.Equal("a5", DiscordModeFormatter.Apply("a.5"));
    }

    [Fact]
    public void Apply_EmptyString_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, DiscordModeFormatter.Apply(string.Empty));
    }

    [Fact]
    public void Apply_AlreadyLowerNoPunctuation_ReturnsUnchanged()
    {
        Assert.Equal("hey there", DiscordModeFormatter.Apply("hey there"));
    }
}
