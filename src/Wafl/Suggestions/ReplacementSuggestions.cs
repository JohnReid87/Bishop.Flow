using System.IO;
using System.Text.Json;
using Serilog;
using Wafl.Infrastructure;
using Wafl.Transcription;

namespace Wafl.Suggestions;

/// <summary>What the dictation pipeline hands each finished dictation to, after the paste.</summary>
internal interface IUnsureWordRecorder
{
    /// <summary>Whether suggestions are switched on (read on each dictation).</summary>
    bool IsEnabled { get; }

    /// <summary>
    /// Counts the words <paramref name="readWords"/> returns (the dictation just pasted, scored) on a
    /// background thread. <paramref name="readWords"/> is only called there, so even reading the
    /// model's confidence stays off the dictation path.
    /// </summary>
    Task RecordAsync(Func<IReadOnlyList<ScoredWord>?> readWords);
}

/// <summary>
/// Replacement suggestions: keeps count of the words the speech model is unsure of
/// (<see cref="UnsureWordRules"/>), stored in <c>unsure-words.json</c>, offers the ones that meet the
/// rule on the Words tab, and raises <see cref="SuggestionAdded"/> the first time each is offered so the
/// app can say so once. Everything happens after the paste, off the dictation path.
/// </summary>
internal sealed class ReplacementSuggestions : IUnsureWordRecorder
{
    private const string FileName = "unsure-words.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly Func<bool> _isEnabled;
    private readonly Func<ISet<string>> _covered;
    private readonly Func<IWordDictionary?> _openDictionary;
    private readonly TimeProvider _clock;
    private readonly object _lock = new();

    private UnsureWords? _log;
    private IWordDictionary? _dictionary;
    private bool _dictionaryOpened;

    /// <param name="directory">Where <c>unsure-words.json</c> lives.</param>
    /// <param name="isEnabled">The setting, read on each dictation.</param>
    /// <param name="covered">The words replacements and the glossary already cover, as
    /// <see cref="UnsureWordRules.Key"/>s (see <see cref="UnsureWordRules.Covered"/>).</param>
    /// <param name="openDictionary">Opens the spell checker, on first need; null if unavailable.</param>
    public ReplacementSuggestions(
        string directory, Func<bool> isEnabled, Func<ISet<string>> covered, Func<IWordDictionary?> openDictionary,
        TimeProvider? clock = null)
    {
        _filePath = Path.Combine(directory, FileName);
        _isEnabled = isEnabled;
        _covered = covered;
        _openDictionary = openDictionary;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Raised, off the UI thread, with a word's spelling the first time it's suggested.</summary>
    public event EventHandler<string>? SuggestionAdded;

    /// <inheritdoc />
    public bool IsEnabled => _isEnabled();

    /// <inheritdoc />
    public Task RecordAsync(Func<IReadOnlyList<ScoredWord>?> readWords) => Task.Run(() =>
    {
        try
        {
            if (readWords() is not { Count: > 0 } words)
            {
                return;
            }

            List<string> added = Record(words);
            foreach (string spelling in added)
            {
                SuggestionAdded?.Invoke(this, spelling);
            }
        }
        catch (Exception ex)
        {
            // Best effort: suggestions must never disturb dictation.
            Log.Warning(ex, "Could not record the words the model was unsure of");
        }
    });

    /// <summary>The words offered now, most often unsure first.</summary>
    public IReadOnlyList<ReplacementSuggestion> Current()
    {
        ISet<string> covered = _covered();
        lock (_lock)
        {
            return [.. Load().Words
                .Where(pair => UnsureWordRules.IsSuggested(pair.Key, pair.Value, covered))
                .OrderByDescending(pair => pair.Value.Unsure)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new ReplacementSuggestion(pair.Key, pair.Value.Spelling, pair.Value.Unsure, pair.Value.Uses))];
        }
    }

    /// <summary>Never offers <paramref name="key"/> again.</summary>
    public void Dismiss(string key)
    {
        lock (_lock)
        {
            UnsureWords log = Load();
            if (log.Words.TryGetValue(key, out UnsureWord? word))
            {
                log.Words[key] = word with { Dismissed = true };
                Save(log);
            }
        }
    }

    /// <summary>Forgets every word, dismissals included, and deletes the file.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _log = new UnsureWords();
            if (File.Exists(_filePath))
            {
                File.Delete(_filePath);
            }
        }
    }

    // Counts the words, checks any that newly meet the rule against the dictionary, and returns the
    // spellings suggested for the first time.
    private List<string> Record(IReadOnlyList<ScoredWord> words)
    {
        ISet<string> covered = _covered();
        lock (_lock)
        {
            UnsureWords log = Load();
            UnsureWordRules.Record(log, words, _clock.GetUtcNow());

            var added = new List<string>();
            foreach ((string key, UnsureWord word) in log.Words.ToList())
            {
                if (word.Notified || word.Dismissed || !UnsureWordRules.MeetsCounts(word))
                {
                    continue;
                }

                // Checked once a word first meets the counts, not on every dictation.
                UnsureWord checkedWord = word.RealWord is null ? word with { RealWord = IsRealWord(word.Spelling) } : word;
                if (UnsureWordRules.IsSuggested(key, checkedWord, covered))
                {
                    checkedWord = checkedWord with { Notified = true };
                    added.Add(checkedWord.Spelling);
                }

                log.Words[key] = checkedWord;
            }

            Save(log);
            return added;
        }
    }

    // Without a spell checker every word counts as unknown, so suggestions still work, if noisier.
    private bool IsRealWord(string spelling)
    {
        if (!_dictionaryOpened)
        {
            _dictionaryOpened = true;
            _dictionary = _openDictionary();
        }

        return _dictionary?.IsWord(spelling) ?? false;
    }

    private UnsureWords Load()
    {
        if (_log is not null)
        {
            return _log;
        }

        _log = File.Exists(_filePath)
            ? JsonFileStore<UnsureWords>.TryParse(File.ReadAllText(_filePath)) ?? new UnsureWords()
            : new UnsureWords();
        return _log;
    }

    private void Save(UnsureWords log)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        File.WriteAllText(_filePath, JsonSerializer.Serialize(log, Json));
    }
}
