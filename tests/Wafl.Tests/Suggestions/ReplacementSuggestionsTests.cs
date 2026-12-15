using System.IO;
using Wafl.Suggestions;
using Wafl.Transcription;

namespace Wafl.Tests.Suggestions;

public class ReplacementSuggestionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"), "suggestions");
    private readonly FakeDictionary _dictionary = new();
    private readonly HashSet<string> _covered = [];

    [Fact]
    public async Task RecordAsync_SuggestsAWordUnsureInTwoDictations_AndSaysSoOnce()
    {
        ReplacementSuggestions suggestions = Create();
        var added = new List<string>();
        suggestions.SuggestionAdded += (_, spelling) => added.Add(spelling);

        await suggestions.RecordAsync(() => [new("UberP", 0.4)]);
        suggestions.Current().Should().BeEmpty();
        await suggestions.RecordAsync(() => [new("UberP.", 0.5)]);
        await suggestions.RecordAsync(() => [new("UberP", 0.3)]);

        added.Should().Equal("UberP");
        suggestions.Current().Should().Equal(new ReplacementSuggestion("uberp", "UberP", 3, 3));
        _dictionary.Checked.Should().Equal("UberP"); // once, when it first met the counts
    }

    [Fact]
    public async Task RecordAsync_NeverSuggestsARealWord()
    {
        _dictionary.Words.Add("realizing");
        ReplacementSuggestions suggestions = Create();

        await suggestions.RecordAsync(() => [new("realizing", 0.5)]);
        await suggestions.RecordAsync(() => [new("realizing", 0.5)]);

        suggestions.Current().Should().BeEmpty();
    }

    [Fact]
    public async Task RecordAsync_WithoutASpellChecker_TreatsWordsAsUnknown()
    {
        var suggestions = new ReplacementSuggestions(_dir, () => true, () => _covered, () => null);

        await suggestions.RecordAsync(() => [new("UberP", 0.4)]);
        await suggestions.RecordAsync(() => [new("UberP", 0.4)]);

        suggestions.Current().Should().ContainSingle();
    }

    [Fact]
    public async Task Current_LeavesOutWordsAReplacementOrTheGlossaryNowCovers()
    {
        ReplacementSuggestions suggestions = Create();
        await suggestions.RecordAsync(() => [new("UberP", 0.4)]);
        await suggestions.RecordAsync(() => [new("UberP", 0.4)]);

        _covered.Add("uberp");

        suggestions.Current().Should().BeEmpty();
    }

    [Fact]
    public async Task Dismiss_IsKept_AcrossRestarts()
    {
        ReplacementSuggestions suggestions = Create();
        await suggestions.RecordAsync(() => [new("UberP", 0.4)]);
        await suggestions.RecordAsync(() => [new("UberP", 0.4)]);

        suggestions.Dismiss("uberp");

        Create().Current().Should().BeEmpty();
    }

    [Fact]
    public async Task Counts_AreKept_AcrossRestarts()
    {
        await Create().RecordAsync(() => [new("UberP", 0.4)]);
        ReplacementSuggestions later = Create();

        await later.RecordAsync(() => [new("UberP", 0.4)]);

        later.Current().Should().ContainSingle();
    }

    [Fact]
    public async Task Clear_ForgetsEverything()
    {
        ReplacementSuggestions suggestions = Create();
        await suggestions.RecordAsync(() => [new("UberP", 0.4)]);
        await suggestions.RecordAsync(() => [new("UberP", 0.4)]);

        suggestions.Clear();

        suggestions.Current().Should().BeEmpty();
        File.Exists(Path.Combine(_dir, "unsure-words.json")).Should().BeFalse();
        Create().Current().Should().BeEmpty();
    }

    [Fact]
    public void Clear_BeforeAnythingIsSaved_IsHarmless()
    {
        Action clear = () => Create().Clear();

        clear.Should().NotThrow();
    }

    [Fact]
    public async Task RecordAsync_NothingToReadOrAFailure_ChangesNothing()
    {
        ReplacementSuggestions suggestions = Create();

        await suggestions.RecordAsync(() => null);
        await suggestions.RecordAsync(() => []);
        Func<Task> failing = () => suggestions.RecordAsync(() => throw new InvalidOperationException("native failure"));

        await failing.Should().NotThrowAsync();
        File.Exists(Path.Combine(_dir, "unsure-words.json")).Should().BeFalse();
    }

    [Fact]
    public void IsEnabled_ReadsTheSettingLive()
    {
        bool enabled = false;
        var suggestions = new ReplacementSuggestions(_dir, () => enabled, () => _covered, () => _dictionary);

        suggestions.IsEnabled.Should().BeFalse();
        enabled = true;
        suggestions.IsEnabled.Should().BeTrue();
    }

    [Fact]
    public void ReplacementSuggestion_DescribesItsCounts()
    {
        new ReplacementSuggestion("uberp", "UberP", 3, 4).Detail.Should().Be("Unsure 3 of 4 times");
        new ReplacementSuggestion("uberp", "UberP", 1, 1).Detail.Should().Be("Unsure 1 of 1 time");
    }

    private ReplacementSuggestions Create() => new(_dir, () => true, () => _covered, () => _dictionary);

    public void Dispose()
    {
        string root = Path.GetDirectoryName(_dir)!;
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class FakeDictionary : IWordDictionary
    {
        public HashSet<string> Words { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> Checked { get; } = [];

        public bool IsWord(string word)
        {
            Checked.Add(word);
            return Words.Contains(word);
        }
    }
}
