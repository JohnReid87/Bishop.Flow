using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

public class DiscordModeFormatterTests
{
    [Fact]
    public void Apply_LowercasesAndDropsOnlyTrailingPeriod()
    {
        string result = DiscordModeFormatter.Apply("I'll meet John at 3.5 today, see you.");

        result.Should().Be("i'll meet john at 3.5 today, see you");
    }

    [Fact]
    public void Apply_KeepsInternalPeriodsBetweenSentences()
    {
        DiscordModeFormatter.Apply("This is one. This is two.").Should().Be("this is one. this is two");
    }

    [Fact]
    public void Apply_KeepsDecimalPoint()
    {
        DiscordModeFormatter.Apply("It is 3.5 metres").Should().Be("it is 3.5 metres");
    }

    [Fact]
    public void Apply_KeepsThousandsSeparator()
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
    public void Apply_KeepsCommas()
    {
        DiscordModeFormatter.Apply("Apples, oranges, and pears").Should().Be("apples, oranges, and pears");
    }

    [Fact]
    public void Apply_KeepsInternalPeriodTouchingOneDigit()
    {
        DiscordModeFormatter.Apply("Call me at 5. ok").Should().Be("call me at 5. ok");
    }

    [Fact]
    public void Apply_KeepsLeadingPeriodBeforeDigit()
    {
        DiscordModeFormatter.Apply(".5 metres").Should().Be(".5 metres");
    }

    [Fact]
    public void Apply_StripsTrailingPeriodAfterDigit()
    {
        DiscordModeFormatter.Apply("It is 3.").Should().Be("it is 3");
    }

    [Fact]
    public void Apply_StripsOnlyASingleTrailingPeriod()
    {
        // Two trailing periods: only the final one drops, leaving the other as internal punctuation.
        DiscordModeFormatter.Apply("wait..").Should().Be("wait.");
    }

    [Fact]
    public void Apply_StripsTrailingPeriodDespiteTrailingWhitespace()
    {
        // The period is the last non-whitespace character, so it still counts as the trailing period.
        DiscordModeFormatter.Apply("see you.  ").Should().Be("see you  ");
    }

    [Fact]
    public void Apply_DoesNotStripTrailingQuestionMark()
    {
        DiscordModeFormatter.Apply("you there?").Should().Be("you there?");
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
