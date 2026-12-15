using System.Text.Json;
using Wafl.Clips;

namespace Wafl.Bench;

/// <summary>One engine's text for one clip, and how long it took.</summary>
internal sealed record OtherTranscript(string Text, double Milliseconds);

/// <summary>
/// One engine's version of a clip, as the review window shows it: its text split into words, which of
/// them differ from the clip's current text, and whether it differs at all (it may only leave words
/// out, which marks none of its own).
/// </summary>
internal sealed record SecondOpinion(string Engine, IReadOnlyList<string> Words, bool[] Wrong, bool Differs)
{
    public string Text => string.Join(' ', Words);
}

/// <summary>
/// The other engines' transcripts of the saved clips (see <see cref="CompareCommand"/>), kept as one
/// JSON file per engine, <c>&lt;engine&gt;.json</c>, mapping clip id to its text. They're a second
/// opinion for review: where they all agree with the reference it's very likely right, and where one
/// differs, its version is shown beside the reference so the choice is made between versions, not by
/// proof-reading one model's plausible text.
/// </summary>
internal sealed class SecondOpinions
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _folder;
    private readonly Dictionary<string, Dictionary<string, OtherTranscript>> _byEngine = [];

    // Clips looked at again with the other engines' versions beside them, kept so a second pass can
    // pick up where it left off.
    private readonly HashSet<string> _checked;

    public SecondOpinions(string folder)
    {
        _folder = folder;
        foreach (OtherEngine engine in OtherEngine.All)
        {
            string path = PathOf(engine);
            _byEngine[engine.Id] = File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<string, OtherTranscript>>(File.ReadAllText(path), Json) ?? []
                : [];
        }

        string checkedPath = Path.Combine(_folder, "checked.json");
        _checked = File.Exists(checkedPath)
            ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(checkedPath), Json) ?? []
            : [];
    }

    /// <summary>Whether clip <paramref name="id"/> has been looked at with the other versions beside it.</summary>
    public bool IsChecked(string id) => _checked.Contains(id);

    /// <summary>Records clip <paramref name="id"/> as checked against the other versions.</summary>
    public void MarkChecked(string id)
    {
        if (_checked.Add(id))
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, "checked.json"), JsonSerializer.Serialize(_checked.Order(StringComparer.Ordinal), Json));
        }
    }

    /// <summary>Whether any engine's version of clip <paramref name="id"/> differs from <paramref name="text"/>.</summary>
    public bool Disagrees(string id, string text) => For(id, text).Any(opinion => opinion.Differs);

    /// <summary>Whether any engine has transcribed any clip.</summary>
    public bool Any => _byEngine.Values.Any(clips => clips.Count > 0);

    /// <summary><paramref name="engine"/>'s transcripts, by clip id.</summary>
    public IReadOnlyDictionary<string, OtherTranscript> Of(OtherEngine engine) => _byEngine[engine.Id];

    /// <summary>Records <paramref name="engine"/>'s text for clip <paramref name="id"/>; call
    /// <see cref="Save"/> to write it.</summary>
    public void Set(OtherEngine engine, string id, OtherTranscript transcript) => _byEngine[engine.Id][id] = transcript;

    /// <summary>Writes <paramref name="engine"/>'s transcripts.</summary>
    public void Save(OtherEngine engine)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(PathOf(engine), JsonSerializer.Serialize(_byEngine[engine.Id], Json));
    }

    /// <summary>
    /// Each engine's version of clip <paramref name="id"/> against <paramref name="text"/> (the reference,
    /// or the app's text before review), in <see cref="OtherEngine.All"/> order; engines that haven't
    /// transcribed it are left out.
    /// </summary>
    public IReadOnlyList<SecondOpinion> For(string id, string text)
    {
        var opinions = new List<SecondOpinion>();
        foreach (OtherEngine engine in OtherEngine.All)
        {
            if (_byEngine[engine.Id].TryGetValue(id, out OtherTranscript? other))
            {
                opinions.Add(Compare(engine.Name, text, other.Text));
            }
        }

        return opinions;
    }

    /// <summary>How <paramref name="other"/> differs from <paramref name="text"/>, word by word, as
    /// accuracy is scored (case, punctuation and fillers aside).</summary>
    public static SecondOpinion Compare(string engine, string text, string other)
    {
        string[] words = other.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return new SecondOpinion(engine, words, WordErrors.WrongWords(text, words), WordErrors.Count(text, other).Errors > 0);
    }

    private string PathOf(OtherEngine engine) => Path.Combine(_folder, engine.Id + ".json");
}

/// <summary>Review helpers shared by the bench's commands.</summary>
internal static class ClipReview
{
    /// <summary>The reference to score against: none for an unreviewed or unclear clip.</summary>
    public static string? ScoredReference(this SavedClip clip) => clip.Unclear ? null : clip.Reference;
}
