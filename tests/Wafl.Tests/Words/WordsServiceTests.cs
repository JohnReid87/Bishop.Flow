using System.IO;
using Wafl.Infrastructure;
using Wafl.Sync;
using Wafl.Transcription;

namespace Wafl.Tests.Words;

public class WordsServiceTests : IDisposable
{
    private readonly string _root;
    private readonly GlossaryStore _glossaryStore;
    private readonly ReplacementsStore _replacementsStore;
    private readonly FakeGlossaryModel _model = new();
    private readonly List<string> _announced = [];
    private bool _glossaryEnabled = true;
    private bool _modelBuilt = true;
    private int _uiCalls;

    public WordsServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(Path.Combine(_root, "roaming"), Path.Combine(_root, "local"));
        paths.EnsureDirectoriesExist();
        _glossaryStore = new GlossaryStore(paths);
        _replacementsStore = new ReplacementsStore(paths);
        _glossaryStore.Save(new Glossary { Terms = ["Roslyn"] });
        _replacementsStore.Save(new Replacements { Rules = [new("waffle", "Wafl")] });
    }

    private WordsService Create() => new(
        _glossaryStore,
        _replacementsStore,
        () => _glossaryEnabled,
        () => _modelBuilt ? _model : null,
        _announced.Add,
        action =>
        {
            _uiCalls++;
            action();
            return Task.CompletedTask;
        });

    [Fact]
    public void Construction_LoadsTheSavedWordsAndCompilesTheReplacements()
    {
        WordsService words = Create();

        words.Glossary.Terms.Should().Equal("Roslyn");
        words.Replacements.Rules.Should().Equal(new ReplacementRule("waffle", "Wafl"));
        words.Replacer.Apply("the waffle app").Should().Be("the Wafl app");
    }

    [Fact]
    public void ActiveTerms_FollowTheGlossarySwitch()
    {
        WordsService words = Create();

        words.ActiveTerms.Should().Equal("Roslyn");
        _glossaryEnabled = false;
        words.ActiveTerms.Should().BeEmpty();
    }

    [Fact]
    public void Saved_NothingChanged_ReturnsFalseAndLeavesTheModelAlone()
    {
        WordsService words = Create();

        bool changed = words.Saved(
            new Glossary { Terms = ["Roslyn"] }, new Replacements { Rules = [new("waffle", "Wafl")] },
            glossarySwitched: false, applyLive: true);

        changed.Should().BeFalse();
        _model.Swaps.Should().BeEmpty();
        _announced.Should().BeEmpty();
    }

    [Fact]
    public void Saved_NewReplacements_ReturnsTrueAndApplyFromTheNextDictation()
    {
        WordsService words = Create();

        bool changed = words.Saved(
            new Glossary { Terms = ["Roslyn"] }, new Replacements { Rules = [new("new get", "NuGet")] },
            glossarySwitched: false, applyLive: true);

        changed.Should().BeTrue();
        words.Replacer.Apply("add the new get package").Should().Be("add the NuGet package");
        _model.Swaps.Should().BeEmpty();
    }

    [Fact]
    public void Saved_NewTermsWhileOn_SwapsThemIntoTheModel()
    {
        WordsService words = Create();

        bool changed = words.Saved(
            new Glossary { Terms = ["Roslyn", "Kestrel"] }, words.Replacements,
            glossarySwitched: false, applyLive: true);

        changed.Should().BeTrue();
        _model.Swaps.Should().ContainSingle().Which.Should().Equal("Roslyn", "Kestrel");
        _announced.Should().Equal("Glossary updated");
    }

    [Fact]
    public void Saved_NewTermsWhileOff_AreKeptButNotSwappedIn()
    {
        _glossaryEnabled = false;
        WordsService words = Create();

        words.Saved(new Glossary { Terms = ["Kestrel"] }, words.Replacements, glossarySwitched: false, applyLive: true);

        words.Glossary.Terms.Should().Equal("Kestrel");
        _model.Swaps.Should().BeEmpty();
    }

    [Fact]
    public void Saved_SwitchedOff_SwapsTheGlossaryOut()
    {
        WordsService words = Create();
        _glossaryEnabled = false;

        words.Saved(words.Glossary, words.Replacements, glossarySwitched: true, applyLive: true);

        _model.Swaps.Should().ContainSingle().Which.Should().BeEmpty();
        _announced.Should().Equal("Glossary off");
    }

    [Fact]
    public void Saved_BeforeARestart_AppliesNothingLive()
    {
        WordsService words = Create();

        bool changed = words.Saved(
            new Glossary { Terms = ["Kestrel"] }, words.Replacements, glossarySwitched: true, applyLive: false);

        changed.Should().BeTrue();
        words.Glossary.Terms.Should().Equal("Kestrel");
        _model.Swaps.Should().BeEmpty();
    }

    [Fact]
    public async Task GlossarySwitchedAsync_On_SwapsTheTermsInAndSaysHowMany()
    {
        WordsService words = Create();

        await words.GlossarySwitchedAsync();

        _model.Swaps.Should().ContainSingle().Which.Should().Equal("Roslyn");
        _announced.Should().Equal("Glossary on (1 terms)");
    }

    [Fact]
    public async Task GlossarySwitchedAsync_SwapFails_SaysSo()
    {
        WordsService words = Create();
        _model.Succeeds = false;

        await words.GlossarySwitchedAsync();

        _announced.Should().Equal("Couldn't change the glossary — see the log for details");
    }

    [Fact]
    public async Task GlossarySwitchedAsync_BeforeTheModelIsBuilt_DoesNothing()
    {
        _modelBuilt = false;
        WordsService words = Create();

        await words.GlossarySwitchedAsync();

        _announced.Should().BeEmpty();
    }

    [Fact]
    public async Task CurrentAsync_ReturnsACopyOfTheWordsInUse()
    {
        IWordsHost words = Create();

        SharedWords current = await words.CurrentAsync();

        current.Glossary.Should().Equal("Roslyn");
        current.Replacements.Should().Equal(new ReplacementRule("waffle", "Wafl"));
    }

    [Fact]
    public async Task ApplyAsync_SavesCleanedWordsOnTheUiThreadAndAppliesThem()
    {
        WordsService words = Create();
        SharedWords? shown = null;
        words.Synced += (_, synced) => shown = synced;

        await ((IWordsHost)words).ApplyAsync(new SharedWords(
            [" Kestrel ", "kestrel", "Roslyn"], [new("new get", "NuGet")]));

        _uiCalls.Should().Be(1);
        _glossaryStore.Load().Terms.Should().Equal("Kestrel", "Roslyn");
        _replacementsStore.Load().Rules.Should().Equal(new ReplacementRule("new get", "NuGet"));
        words.Replacer.Apply("the new get feed").Should().Be("the NuGet feed");
        shown!.Glossary.Should().Equal("Kestrel", "Roslyn");
        _model.Swaps.Should().ContainSingle().Which.Should().Equal("Kestrel", "Roslyn");
        _announced.Should().Equal("Glossary updated from your account");
    }

    [Fact]
    public async Task ApplyAsync_SameTerms_LeavesTheModelAlone()
    {
        WordsService words = Create();

        await ((IWordsHost)words).ApplyAsync(new SharedWords(["Roslyn"], []));

        words.Replacements.Rules.Should().BeEmpty();
        _model.Swaps.Should().BeEmpty();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class FakeGlossaryModel : IGlossaryModel
    {
        public List<IReadOnlyList<string>> Swaps { get; } = [];

        public bool Succeeds { get; set; } = true;

        public Task<bool> SetGlossaryAsync(IReadOnlyList<string> terms)
        {
            Swaps.Add([.. terms]);
            return Task.FromResult(Succeeds);
        }
    }
}
