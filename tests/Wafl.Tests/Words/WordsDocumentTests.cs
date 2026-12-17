namespace Wafl.Tests.Words;

public class WordsDocumentTests
{
    [Fact]
    public void Write_ThenRead_RoundTripsBothListsCleaned()
    {
        string json = WordsDocument.Write(["Roslyn", " roslyn ", "", "NuGet"], [new(" new  get ", "NuGet"), new("half", ""), new("slash", "/", Join: true)]);

        SharedWords words = WordsDocument.Read(json)!;

        words.Glossary.Should().Equal("Roslyn", "NuGet");
        words.Replacements.Should().Equal(new ReplacementRule("new get", "NuGet"), new ReplacementRule("slash", "/", true));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"Theme\": \"dark\"}")]
    [InlineData("[1, 2]")]
    [InlineData("{\"glossary\": [null]}")]
    [InlineData("{\"replacements\": [{}]}")]
    [InlineData("{\"replacements\": [null]}")]
    [InlineData("{\"replacements\": [{\"replace\": \"a\"}]}")]
    public void Read_NotAWordsDocument_IsNull(string json) => WordsDocument.Read(json).Should().BeNull();

    [Fact]
    public void Read_AcceptsJustOneList_InAnyCase()
    {
        SharedWords words = WordsDocument.Read("{\"glossary\": [\"Kestrel\"]}")!;

        words.Glossary.Should().Equal("Kestrel");
        words.Replacements.Should().BeNull();
    }

    [Fact]
    public void Read_AcceptsEmptyLists()
    {
        SharedWords words = WordsDocument.Read("{\"glossary\": [], \"replacements\": []}")!;

        words.Glossary.Should().BeEmpty();
        words.Replacements.Should().BeEmpty();
    }

    [Fact]
    public void Compare_FindsWhatsNew_AndKeepsTheCurrentWhereTheyDiffer()
    {
        WordsImport import = WordsDocument.Compare(
            Incoming,
            ["Roslyn", "Serilog", ""],
            [new("c sharp", "C#"), new("slash", "/"), new("new get", "Nuget"), new("", "")]);

        import.NewTerms.Should().Equal("Velopack");
        import.TermCount.Should().Be(3);
        import.NewRules.Should().Equal(new ReplacementRule("dot net", ".NET"));
        import.RuleCount.Should().Be(4);
        import.DifferingRules.Should().Be(2); // slash joins differently; new get writes Nuget
        import.ChangedRules.Should().BeEmpty();
    }

    [Fact]
    public void Compare_IncomingWins_ListsTheRulesThatTakeOver()
    {
        WordsImport import = WordsDocument.Compare(
            Incoming,
            ["Roslyn"],
            [new("c sharp", "C#"), new("slash", "/"), new("new get", "Nuget")],
            MergeWinner.Incoming);

        import.DifferingRules.Should().Be(2);
        import.ChangedRules.Should().Equal(new ReplacementRule("slash", "/", true), new ReplacementRule("new get", "NuGet"));
    }

    [Fact]
    public void Compare_AMissingList_HasNothingInIt()
    {
        WordsImport import = WordsDocument.Compare(new SharedWords(["Polly"], null), [], []);

        import.NewTerms.Should().Equal("Polly");
        import.NewRules.Should().BeEmpty();
        import.RuleCount.Should().Be(0);
    }

    [Fact]
    public void Merge_CurrentWins_AddsWhatsNewAfterTheCurrentLists()
    {
        string[] glossary = ["Roslyn", "Serilog"];
        ReplacementRule[] rules = [new("c sharp", "C#"), new("new get", "Nuget")];

        SharedWords merged = WordsDocument.Merge(glossary, rules, WordsDocument.Compare(Incoming, glossary, rules));

        merged.Glossary.Should().Equal("Roslyn", "Serilog", "Velopack");
        merged.Replacements.Should().Equal(
            new ReplacementRule("c sharp", "C#"),
            new ReplacementRule("new get", "Nuget"),
            new ReplacementRule("slash", "/", true),
            new ReplacementRule("dot net", ".NET"));
    }

    [Fact]
    public void Merge_IncomingWins_ReplacesDifferingRulesInPlace()
    {
        string[] glossary = ["Roslyn"];
        ReplacementRule[] rules = [new("New  Get", "Nuget"), new("c sharp", "C#"), new("", "half")];

        SharedWords merged = WordsDocument.Merge(
            glossary, rules, WordsDocument.Compare(Incoming, glossary, rules, MergeWinner.Incoming));

        merged.Glossary.Should().Equal("Roslyn", "Velopack", "Serilog");
        merged.Replacements.Should().Equal(
            new ReplacementRule("new get", "NuGet"),
            new ReplacementRule("c sharp", "C#"),
            new ReplacementRule("slash", "/", true),
            new ReplacementRule("dot net", ".NET"));
    }

    [Fact]
    public void Merge_TheSameWords_ChangesNothing()
    {
        string[] glossary = ["Roslyn"];
        ReplacementRule[] rules = [new("c sharp", "C#")];

        SharedWords merged = WordsDocument.Merge(
            glossary, rules, WordsDocument.Compare(new SharedWords(["roslyn"], [new("C Sharp", "C#")]), glossary, rules));

        merged.Glossary.Should().Equal("Roslyn");
        merged.Replacements.Should().Equal(new ReplacementRule("c sharp", "C#"));
    }

    private static SharedWords Incoming { get; } = new(
        ["roslyn", "Velopack", "Serilog"],
        [new("C  sharp", "C#"), new("slash", "/", true), new("new get", "NuGet"), new("dot net", ".NET")]);
}
