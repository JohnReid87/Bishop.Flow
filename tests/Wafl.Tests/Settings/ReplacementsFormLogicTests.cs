using Wafl.Settings;

namespace Wafl.Tests.Settings;

public class ReplacementsFormLogicTests
{
    [Fact]
    public void Parse_TrimsCollapsesSpacesAndDropsIncompleteRows()
    {
        List<ReplacementRule> rules = ReplacementsFormLogic.Parse(
        [
            new("  c   sharp ", " C# "),
            new("half", ""),
            new("", "half"),
            new("", ""),
        ]);

        rules.Should().Equal(new ReplacementRule("c sharp", "C#"));
    }

    [Fact]
    public void Parse_KeepsTheFirstOfRowsWithTheSameReplace()
    {
        List<ReplacementRule> rules = ReplacementsFormLogic.Parse(
            [new("waffle", "Wafl"), new("Waffle", "Waffle Co")]);

        rules.Should().Equal(new ReplacementRule("waffle", "Wafl"));
    }

    [Fact]
    public void DescribeHint_WhenOff_SaysSo()
    {
        ReplacementsFormLogic.DescribeHint([new("waffle", "Wafl")], enabled: false)
            .Should().Be("Replacements are off.");
    }

    [Fact]
    public void DescribeHint_NoRules_SaysHowToAddOne()
    {
        ReplacementsFormLogic.DescribeHint([], enabled: true)
            .Should().Be("Add a word as Wafl writes it, and what to write instead.");
    }

    [Theory]
    [InlineData(1, "1 replacement. They cost no time.")]
    [InlineData(2, "2 replacements. They cost no time.")]
    public void DescribeHint_CountsTheRules(int count, string expected)
    {
        ReplacementRule[] rows = [.. Enumerable.Range(0, count).Select(i => new ReplacementRule($"w{i}", "x"))];

        ReplacementsFormLogic.DescribeHint(rows, enabled: true).Should().Be(expected);
    }

    [Fact]
    public void DescribeHint_FlagsRowsMissingASide_ButNotBlankOnes()
    {
        ReplacementsFormLogic.DescribeHint([new("waffle", "Wafl"), new("half", ""), new("", "")], enabled: true)
            .Should().Be("1 replacement. They cost no time. 1 row is missing a side and is ignored.");
        ReplacementsFormLogic.DescribeHint([new("a", ""), new("", "b")], enabled: true)
            .Should().Be("Add a word as Wafl writes it, and what to write instead. 2 rows are missing a side and are ignored.");
    }

    [Theory]
    [InlineData("/", true)]
    [InlineData(" . ", true)]
    [InlineData("@", true)]
    [InlineData("_", true)]
    [InlineData("\\", true)]
    [InlineData("-", true)]
    [InlineData("://", false)] // a colon isn't a joining symbol
    [InlineData("C#", false)]
    [InlineData("&", false)]
    [InlineData("", false)]
    public void JoinsByDefault_OnlyForJoiningSymbols(string with, bool expected) =>
        ReplacementsFormLogic.JoinsByDefault(with).Should().Be(expected);

    [Fact]
    public void Row_JoinFollowsWith_UntilChosen()
    {
        var row = new ReplacementRow { Replace = "slash", With = "/" };
        row.Join.Should().BeTrue();
        row.With = "slash";
        row.Join.Should().BeFalse();

        row.With = "-";
        row.Join = false; // the user unticks it, for a dash with spaces
        row.With = "/";
        row.Join.Should().BeFalse();
    }

    [Fact]
    public void Row_LoadedFromASavedRule_KeepsItsJoin()
    {
        new ReplacementRow { Replace = "slash", With = "/", Join = false }.Join.Should().BeFalse();
    }

    [Fact]
    public void Parse_CarriesJoinThrough()
    {
        ReplacementsFormLogic.Parse([new("slash", "/", Join: true), new("c sharp", "C#")])
            .Should().Equal(new ReplacementRule("slash", "/", true), new ReplacementRule("c sharp", "C#", false));
    }

    [Theory]
    [InlineData(0, false, "Suggestions are off.")]
    [InlineData(3, false, "Suggestions are off.")]
    [InlineData(0, true, "Nothing to suggest yet.")]
    [InlineData(1, true, "1 suggestion.")]
    [InlineData(2, true, "2 suggestions.")]
    public void DescribeSuggestions_SaysWhetherThereAreAny(int count, bool enabled, string expected) =>
        ReplacementsFormLogic.DescribeSuggestions(count, enabled).Should().Be(expected);
}
