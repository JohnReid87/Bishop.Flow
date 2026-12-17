using Wafl.Settings;

namespace Wafl.Tests.Settings;

public class WordsTransferTests
{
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
            [.. Enumerable.Range(0, newRules).Select(i => new ReplacementRule($"r{i}", "x"))], rules, differing, []);
}
