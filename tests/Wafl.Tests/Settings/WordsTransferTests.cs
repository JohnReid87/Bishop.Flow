using Wafl.Settings;

namespace Wafl.Tests.Settings;

public class WordsTransferTests
{
    [Fact]
    public void Write_ThenRead_RoundTripsBothListsCleaned()
    {
        string json = WordsTransfer.Write(["Roslyn", " roslyn ", "", "NuGet"], [new(" new  get ", "NuGet"), new("half", ""), new("slash", "/", Join: true)]);

        SharedWords words = WordsTransfer.Read(json)!;

        words.Glossary.Should().Equal("Roslyn", "NuGet");
        words.Replacements.Should().Equal(new ReplacementRule("new get", "NuGet"), new ReplacementRule("slash", "/", true));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"Theme\": \"dark\"}")]
    [InlineData("[1, 2]")]
    public void Read_NotAWordsFile_IsNull(string json) => WordsTransfer.Read(json).Should().BeNull();

    [Fact]
    public void Read_AcceptsJustOneList_InAnyCase()
    {
        SharedWords words = WordsTransfer.Read("{\"glossary\": [\"Kestrel\"]}")!;

        words.Glossary.Should().Equal("Kestrel");
        words.Replacements.Should().BeNull();
    }

    [Fact]
    public void Compare_FindsWhatsNew_AndKeepsTheUsersOwnWhereTheyDiffer()
    {
        var imported = new SharedWords(
            ["roslyn", "Velopack", "Serilog"],
            [new("C  sharp", "C#"), new("slash", "/", true), new("new get", "NuGet"), new("dot net", ".NET")]);

        WordsImport import = WordsTransfer.Compare(
            imported,
            "Roslyn\r\nSerilog\r\n",
            [new("c sharp", "C#"), new("slash", "/"), new("new get", "Nuget"), new("", "")]);

        import.NewTerms.Should().Equal("Velopack");
        import.TermCount.Should().Be(3);
        import.NewRules.Should().Equal(new ReplacementRule("dot net", ".NET"));
        import.RuleCount.Should().Be(4);
        import.DifferingRules.Should().Be(2); // slash joins differently; new get writes Nuget
    }

    [Fact]
    public void Compare_AMissingList_HasNothingInIt()
    {
        WordsImport import = WordsTransfer.Compare(new SharedWords(["Polly"], null), "", []);

        import.NewTerms.Should().Equal("Polly");
        import.NewRules.Should().BeEmpty();
        import.RuleCount.Should().Be(0);
    }

    [Theory]
    [InlineData(12, 4, "Glossary: 12 terms, 4 new to you")]
    [InlineData(1, 1, "Glossary: 1 term, all new to you")]
    [InlineData(5, 0, "Glossary: 5 terms, all already in yours")]
    [InlineData(0, 0, "Glossary: 0 terms")]
    public void DescribeGlossary_SaysHowManyAreNew(int total, int added, string expected) =>
        WordsTransfer.DescribeGlossary(Import(terms: total, newTerms: added)).Should().Be(expected);

    [Theory]
    [InlineData(8, 3, 0, "Replacements: 8, 3 new to you")]
    [InlineData(8, 3, 1, "Replacements: 8, 3 new to you; 1 is different in yours, which is kept")]
    [InlineData(2, 0, 2, "Replacements: 2, all already in yours; 2 are different in yours, which are kept")]
    public void DescribeReplacements_SaysWhatsNew_AndWhatsKept(int total, int added, int differing, string expected) =>
        WordsTransfer.DescribeReplacements(Import(rules: total, newRules: added, differing: differing)).Should().Be(expected);

    [Theory]
    [InlineData(0, 0, "Nothing new to add.")]
    [InlineData(1, 0, "Added 1 glossary term. Save to keep them.")]
    [InlineData(0, 3, "Added 3 replacements. Save to keep them.")]
    [InlineData(4, 1, "Added 4 glossary terms and 1 replacement. Save to keep them.")]
    public void DescribeImported_SaysWhatWasAdded(int terms, int rules, string expected) =>
        WordsTransfer.DescribeImported(terms, rules).Should().Be(expected);

    private static WordsImport Import(int terms = 0, int newTerms = 0, int rules = 0, int newRules = 0, int differing = 0) =>
        new([.. Enumerable.Range(0, newTerms).Select(i => $"t{i}")], terms,
            [.. Enumerable.Range(0, newRules).Select(i => new ReplacementRule($"r{i}", "x"))], rules, differing);
}
