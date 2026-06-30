using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests;

public class MoronModeFormatterTests
{
    [Fact]
    public void Apply_LowercasesAndStripsSentencePunctuation()
    {
        string result = MoronModeFormatter.Apply("I'll meet John at 3.5 today, see you.");

        Assert.Equal("i'll meet john at 3.5 today see you", result);
    }

    [Fact]
    public void Apply_KeepsDecimalPointBetweenDigits()
    {
        Assert.Equal("it is 3.5 metres", MoronModeFormatter.Apply("It is 3.5 metres"));
    }

    [Fact]
    public void Apply_KeepsThousandsSeparatorBetweenDigits()
    {
        Assert.Equal("over 1,000 hits", MoronModeFormatter.Apply("Over 1,000 hits"));
    }

    [Fact]
    public void Apply_KeepsQuestionAndExclamationMarks()
    {
        Assert.Equal("really? no way!", MoronModeFormatter.Apply("Really? No way!"));
    }

    [Fact]
    public void Apply_StripsTrailingPeriod()
    {
        Assert.Equal("see you", MoronModeFormatter.Apply("See you."));
    }

    [Fact]
    public void Apply_StripsCommaNotBetweenDigits()
    {
        Assert.Equal("apples oranges and pears", MoronModeFormatter.Apply("Apples, oranges, and pears"));
    }

    [Fact]
    public void Apply_StripsPeriodTouchingOnlyOneDigit()
    {
        // A period with a digit on just one side is sentence punctuation, not a decimal — drop it.
        Assert.Equal("call me at 5 ok", MoronModeFormatter.Apply("Call me at 5. ok"));
    }

    [Fact]
    public void Apply_EmptyString_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, MoronModeFormatter.Apply(string.Empty));
    }

    [Fact]
    public void Apply_AlreadyLowerNoPunctuation_ReturnsUnchanged()
    {
        Assert.Equal("hey there", MoronModeFormatter.Apply("hey there"));
    }
}
