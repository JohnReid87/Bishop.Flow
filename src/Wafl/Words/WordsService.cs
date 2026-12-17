using Serilog;
using Wafl.Sync;
using Wafl.Transcription;

namespace Wafl.Words;

/// <summary>
/// The glossary and replacements the running app uses, and the one place they change: a Settings save,
/// the tray's Use Glossary toggle, or a sync. Each change is applied the same way: replacements from the
/// next dictation (<see cref="Replacer"/> is swapped whole, so a dictation sees the old rules or the new),
/// and the glossary swapped into the running model while it's switched on, confirmed with a balloon.
/// </summary>
/// <remarks>
/// Changes are made on the UI thread: the host's own calls come from there, and a sync's
/// <see cref="IWordsHost.ApplyAsync"/> is marshalled onto it, so a sync can't interleave with a save.
/// The model is read live because it is built after the words are loaded (it starts with them).
/// </remarks>
internal sealed class WordsService : IWordsHost
{
    private readonly Func<bool> _glossaryEnabled;
    private readonly Func<IGlossaryModel?> _model;
    private readonly Action<string> _announce;
    private readonly Func<Action, Task> _onUiThread;

    // Swapped whole, so a reader on another thread (the pipeline, the suggestions' coverage check, a
    // sync reading the words) always sees one consistent set.
    private volatile WordsState _state;

    /// <param name="glossaryEnabled">Whether the glossary is switched on, read live.</param>
    /// <param name="model">The running model, or <c>null</c> before it is built.</param>
    /// <param name="announce">Shows a confirmation, such as a tray balloon.</param>
    /// <param name="onUiThread">Runs an action on the UI thread and completes when it has run.</param>
    public WordsService(
        GlossaryStore glossaryStore,
        ReplacementsStore replacementsStore,
        Func<bool> glossaryEnabled,
        Func<IGlossaryModel?> model,
        Action<string> announce,
        Func<Action, Task> onUiThread)
    {
        GlossaryStore = glossaryStore;
        ReplacementsStore = replacementsStore;
        _glossaryEnabled = glossaryEnabled;
        _model = model;
        _announce = announce;
        _onUiThread = onUiThread;
        // A missing or corrupt file falls back to the defaults, so startup always has usable lists.
        _state = new WordsState(glossaryStore.Load(), replacementsStore.Load());
    }

    /// <summary>
    /// Raised on the UI thread after words a sync brought have been saved and applied, so an open
    /// Settings window can show them.
    /// </summary>
    public event EventHandler<SharedWords>? Synced;

    public GlossaryStore GlossaryStore { get; }

    public ReplacementsStore ReplacementsStore { get; }

    public Glossary Glossary => _state.Glossary;

    public Replacements Replacements => _state.Replacements;

    /// <summary>The compiled replacements, whether or not they're switched on.</summary>
    public TranscriptReplacer Replacer => _state.Replacer;

    /// <summary>The terms the model should load with: the glossary while it's on, else none.</summary>
    public IReadOnlyList<string> ActiveTerms => _glossaryEnabled() ? Glossary.Terms : [];

    /// <summary>
    /// Adopts the words a Settings save has just written. Unless the app is about to restart anyway, the
    /// glossary is swapped into the model when its Use checkbox changed, or its terms did while it's on.
    /// Returns whether the words themselves changed, so the host can sync them.
    /// </summary>
    /// <param name="glossarySwitched">Whether the save turned the glossary on or off.</param>
    /// <param name="applyLive">False when the save restarts the app, which loads the new words anyway.</param>
    public bool Saved(Glossary glossary, Replacements replacements, bool glossarySwitched, bool applyLive)
    {
        WordsState before = _state;
        bool termsChanged = !glossary.Terms.SequenceEqual(before.Glossary.Terms);
        bool wordsChanged = termsChanged || !replacements.Rules.SequenceEqual(before.Replacements.Rules);
        _state = new WordsState(glossary, replacements);

        if (applyLive)
        {
            if (glossarySwitched)
            {
                _ = GlossarySwitchedAsync();
            }
            else if (termsChanged && _glossaryEnabled())
            {
                _ = SwapGlossaryAsync(glossary.Terms, "Glossary updated");
            }
        }

        return wordsChanged;
    }

    /// <summary>Swaps the glossary into or out of the model after it was switched on or off.</summary>
    public Task GlossarySwitchedAsync() =>
        _glossaryEnabled()
            ? SwapGlossaryAsync(Glossary.Terms, $"Glossary on ({Glossary.Terms.Count} terms)")
            : SwapGlossaryAsync([], "Glossary off");

    Task<SharedWords> IWordsHost.CurrentAsync()
    {
        WordsState state = _state;
        return Task.FromResult(new SharedWords([.. state.Glossary.Terms], [.. state.Replacements.Rules]));
    }

    Task IWordsHost.ApplyAsync(SharedWords words) => _onUiThread(() => ApplySynced(words));

    /// <summary>
    /// Saves words a sync brought (from the account, or merged with it) in place of this PC's and applies
    /// them as a Save would. Throws if they can't be saved, which the sync reports.
    /// </summary>
    private void ApplySynced(SharedWords words)
    {
        var glossary = new Glossary { Terms = WordLists.CleanTerms(words.Glossary ?? []) };
        var replacements = new Replacements { Rules = WordLists.CleanRules(words.Replacements ?? []) };
        GlossaryStore.Save(glossary);
        ReplacementsStore.Save(replacements);

        bool termsChanged = !glossary.Terms.SequenceEqual(_state.Glossary.Terms);
        _state = new WordsState(glossary, replacements);
        Synced?.Invoke(this, new SharedWords([.. glossary.Terms], [.. replacements.Rules]));
        Log.Information(
            "Applied synced words ({GlossaryCount} glossary terms, {ReplacementCount} replacements)",
            glossary.Terms.Count, replacements.Rules.Count);

        if (termsChanged && _glossaryEnabled())
        {
            _ = SwapGlossaryAsync(glossary.Terms, "Glossary updated from your account");
        }
    }

    /// <summary>Swaps <paramref name="terms"/> into the running model, then confirms.</summary>
    private async Task SwapGlossaryAsync(IReadOnlyList<string> terms, string confirmation)
    {
        if (_model() is not { } model)
        {
            return;
        }

        try
        {
            bool applied = await model.SetGlossaryAsync(terms);
            _announce(applied ? confirmation : "Couldn't change the glossary — see the log for details");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Applying the glossary failed");
        }
    }

    private sealed class WordsState(Glossary glossary, Replacements replacements)
    {
        public Glossary Glossary { get; } = glossary;

        public Replacements Replacements { get; } = replacements;

        public TranscriptReplacer Replacer { get; } = new(replacements.Rules);
    }
}
