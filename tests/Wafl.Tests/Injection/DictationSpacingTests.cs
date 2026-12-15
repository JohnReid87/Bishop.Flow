using Wafl.Injection;

namespace Wafl.Tests.Injection;

public class DictationSpacingTests
{
    private static readonly IntPtr Window = new(0x100);
    private static readonly IntPtr OtherWindow = new(0x200);

    private readonly ManualClock _clock = new();

    private DictationSpacing NewSpacing() => new(_clock);

    [Fact]
    public void FirstDictation_IsUnchanged()
    {
        NewSpacing().Apply("Hello.", Window).Should().Be("Hello.");
    }

    [Fact]
    public void SecondDictation_SameWindowWithinWindow_GetsLeadingSpace()
    {
        var spacing = NewSpacing();
        spacing.Apply("First.", Window);
        _clock.Advance(TimeSpan.FromSeconds(5));

        spacing.Apply("Second.", Window).Should().Be(" Second.");
    }

    [Fact]
    public void SecondDictation_JoiningThePrevious_GetsNoLeadingSpace()
    {
        var spacing = NewSpacing();
        spacing.Apply("The path is C:", Window);
        _clock.Advance(TimeSpan.FromSeconds(5));

        spacing.Apply("/home.", Window, joinsPrevious: true).Should().Be("/home.");
    }

    [Fact]
    public void SecondDictation_DifferentWindow_IsUnchanged()
    {
        var spacing = NewSpacing();
        spacing.Apply("First.", Window);

        spacing.Apply("Second.", OtherWindow).Should().Be("Second.");
    }

    [Fact]
    public void SecondDictation_AfterContinuationWindow_IsUnchanged()
    {
        var spacing = NewSpacing();
        spacing.Apply("First.", Window);
        _clock.Advance(DictationSpacing.ContinuationWindow + TimeSpan.FromSeconds(1));

        spacing.Apply("Second.", Window).Should().Be("Second.");
    }

    [Fact]
    public void SecondDictation_AtExactlyTheContinuationWindow_GetsLeadingSpace()
    {
        var spacing = NewSpacing();
        spacing.Apply("First.", Window);
        _clock.Advance(DictationSpacing.ContinuationWindow);

        spacing.Apply("Second.", Window).Should().Be(" Second.");
    }

    [Fact]
    public void SecondDictation_AfterReset_IsUnchanged()
    {
        var spacing = NewSpacing();
        spacing.Apply("First.", Window);

        spacing.Reset();

        spacing.Apply("Second.", Window).Should().Be("Second.");
    }

    [Fact]
    public void Reset_OnlyAffectsTheNextDictation()
    {
        var spacing = NewSpacing();
        spacing.Apply("First.", Window);
        spacing.Reset();
        spacing.Apply("Second.", Window);

        spacing.Apply("Third.", Window).Should().Be(" Third.");
    }

    [Fact]
    public void NoForegroundWindow_IsNeverSpaced()
    {
        var spacing = NewSpacing();
        spacing.Apply("First.", IntPtr.Zero);

        spacing.Apply("Second.", IntPtr.Zero).Should().Be("Second.");
    }

    [Theory]
    [InlineData(".")]
    [InlineData(",")]
    [InlineData(";")]
    [InlineData(":")]
    [InlineData("!")]
    [InlineData("?")]
    [InlineData(")")]
    [InlineData("]")]
    [InlineData("}")]
    [InlineData("…")]
    public void SecondDictation_StartingWithAttachingPunctuation_IsUnchanged(string start)
    {
        var spacing = NewSpacing();
        spacing.Apply("First", Window);

        spacing.Apply(start + " and more.", Window).Should().Be(start + " and more.");
    }

    [Fact]
    public void SecondDictation_StartingWithWhitespace_IsUnchanged()
    {
        var spacing = NewSpacing();
        spacing.Apply("First.", Window);

        spacing.Apply(" Second.", Window).Should().Be(" Second.");
    }

    [Fact]
    public void PreviousDictation_EndingInWhitespace_IsNotSpacedAgain()
    {
        var spacing = NewSpacing();
        spacing.Apply("First. ", Window);

        spacing.Apply("Second.", Window).Should().Be("Second.");
    }

    [Fact]
    public void EmptyText_IsReturnedAndDoesNotRecord()
    {
        var spacing = NewSpacing();

        spacing.Apply(string.Empty, Window).Should().BeEmpty();
        spacing.Apply("First.", Window).Should().Be("First.");
    }

    [Fact]
    public void ThirdDictation_ChainsFromTheSecond()
    {
        var spacing = NewSpacing();
        spacing.Apply("One.", Window);
        _clock.Advance(TimeSpan.FromSeconds(50));
        spacing.Apply("Two.", Window);
        _clock.Advance(TimeSpan.FromSeconds(50));

        // 100 s after the first, but only 50 s after the second, so it still continues.
        spacing.Apply("Three.", Window).Should().Be(" Three.");
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
