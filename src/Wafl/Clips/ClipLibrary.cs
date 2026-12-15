using System.Globalization;
using System.IO;
using System.Text.Json;
using Serilog;

namespace Wafl.Clips;

/// <summary>
/// The folder of saved dictation clips, used to benchmark speech models on real dictation. Each clip
/// is a pair of files named by its timestamp: <c>&lt;id&gt;.wav</c> (the audio exactly as the model
/// received it) and <c>&lt;id&gt;.json</c> (a <see cref="SavedClip"/>). The folder is capped: past
/// <see cref="MaxBytes"/> the oldest unreviewed clips are deleted. Reviewed clips (those with a
/// <see cref="SavedClip.Reference"/>) are never deleted automatically, only by <see cref="DeleteAll"/>.
/// </summary>
internal sealed class ClipLibrary
{
    /// <summary>The default cap: 500 MB, roughly 4 hours of audio.</summary>
    public const long DefaultMaxBytes = 500L * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly object _lock = new();

    public ClipLibrary(string directory, long maxBytes = DefaultMaxBytes)
    {
        DirectoryPath = directory;
        MaxBytes = maxBytes;
    }

    /// <summary>The folder the clips live in. Created on the first save.</summary>
    public string DirectoryPath { get; }

    /// <summary>The size the folder is kept under by deleting the oldest unreviewed clips.</summary>
    public long MaxBytes { get; }

    /// <summary>Saves a clip's audio and details, then trims the folder back under the cap.</summary>
    public void Save(byte[] wav, SavedClip clip)
    {
        lock (_lock)
        {
            Directory.CreateDirectory(DirectoryPath);
            string stem = UniqueStem(clip.RecordedAt);
            File.WriteAllBytes(stem + ".wav", wav);
            File.WriteAllText(stem + ".json", JsonSerializer.Serialize(clip, Json));
            Prune();
        }
    }

    /// <summary>
    /// Every saved clip, oldest first, as its id (the file name without extension) and details. A clip
    /// whose details are missing or unreadable is skipped.
    /// </summary>
    public IReadOnlyList<(string Id, SavedClip Clip)> List()
    {
        lock (_lock)
        {
            if (!Directory.Exists(DirectoryPath))
            {
                return [];
            }

            var clips = new List<(string, SavedClip)>();
            foreach (string wav in Directory.GetFiles(DirectoryPath, "*.wav").Order(StringComparer.Ordinal))
            {
                if (ReadDetails(Path.ChangeExtension(wav, ".json")) is { } clip)
                {
                    clips.Add((Path.GetFileNameWithoutExtension(wav), clip));
                }
            }

            return clips;
        }
    }

    /// <summary>The saved audio of clip <paramref name="id"/>.</summary>
    public byte[] ReadAudio(string id) => File.ReadAllBytes(Path.Combine(DirectoryPath, id + ".wav"));

    /// <summary>Records the corrected text for clip <paramref name="id"/>, marking it reviewed (and no
    /// longer unclear).</summary>
    public void SetReference(string id, string reference) =>
        Update(id, clip => clip with { Reference = reference, Unclear = false });

    /// <summary>Marks clip <paramref name="id"/> as unclear, leaving it out of accuracy scores (see
    /// <see cref="SavedClip.Unclear"/>).</summary>
    public void MarkUnclear(string id) => Update(id, clip => clip with { Unclear = true });

    private void Update(string id, Func<SavedClip, SavedClip> change)
    {
        lock (_lock)
        {
            string json = Path.Combine(DirectoryPath, id + ".json");
            SavedClip clip = ReadDetails(json) ?? throw new FileNotFoundException("No details for that clip", json);
            File.WriteAllText(json, JsonSerializer.Serialize(change(clip), Json));
        }
    }

    /// <summary>Deletes one clip.</summary>
    public void Delete(string id)
    {
        lock (_lock)
        {
            File.Delete(Path.Combine(DirectoryPath, id + ".wav"));
            File.Delete(Path.Combine(DirectoryPath, id + ".json"));
        }
    }

    /// <summary>How many clips are saved and how much space they take, audio and details together.</summary>
    public (int Clips, long Bytes) Measure()
    {
        lock (_lock)
        {
            if (!Directory.Exists(DirectoryPath))
            {
                return (0, 0);
            }

            var files = new DirectoryInfo(DirectoryPath).GetFiles("*.*")
                .Where(f => f.Extension is ".wav" or ".json")
                .ToList();
            return (files.Count(f => f.Extension == ".wav"), files.Sum(f => f.Length));
        }
    }

    /// <summary>Deletes every saved clip, reviewed or not. Returns how many were deleted.</summary>
    public int DeleteAll()
    {
        lock (_lock)
        {
            if (!Directory.Exists(DirectoryPath))
            {
                return 0;
            }

            int deleted = 0;
            foreach (FileInfo file in new DirectoryInfo(DirectoryPath).GetFiles("*.*"))
            {
                if (file.Extension is not (".wav" or ".json"))
                {
                    continue;
                }

                if (file.Extension == ".wav")
                {
                    deleted++;
                }

                file.Delete();
            }

            Log.Information("Deleted {Count} saved clips", deleted);
            return deleted;
        }
    }

    // Deletes the oldest unreviewed clips until the folder is back under the cap. Clips are named by
    // timestamp, so name order is age order. Reviewed clips are skipped: they hold the user's work.
    private void Prune()
    {
        List<FileInfo> wavs = new DirectoryInfo(DirectoryPath).GetFiles("*.wav").OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
        long total = new DirectoryInfo(DirectoryPath).GetFiles("*.*")
            .Where(f => f.Extension is ".wav" or ".json")
            .Sum(f => f.Length);

        foreach (FileInfo wav in wavs)
        {
            if (total <= MaxBytes)
            {
                return;
            }

            string json = Path.ChangeExtension(wav.FullName, ".json");
            if (IsReviewed(json))
            {
                continue;
            }

            total -= wav.Length;
            wav.Delete();
            if (File.Exists(json))
            {
                total -= new FileInfo(json).Length;
                File.Delete(json);
            }
        }
    }

    // A clip whose details can't be read is treated as unreviewed, so a damaged file can't pin space.
    private static bool IsReviewed(string jsonPath) => ReadDetails(jsonPath) is { } clip && (clip.Reference is not null || clip.Unclear);

    private static SavedClip? ReadDetails(string jsonPath)
    {
        try
        {
            return File.Exists(jsonPath)
                ? JsonSerializer.Deserialize<SavedClip>(File.ReadAllText(jsonPath), Json)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The timestamp to the millisecond, with a counter on the rare collision.
    private string UniqueStem(DateTimeOffset recordedAt)
    {
        string id = recordedAt.UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        string stem = Path.Combine(DirectoryPath, id);
        for (int n = 2; File.Exists(stem + ".wav"); n++)
        {
            stem = Path.Combine(DirectoryPath, $"{id}-{n}");
        }

        return stem;
    }
}
