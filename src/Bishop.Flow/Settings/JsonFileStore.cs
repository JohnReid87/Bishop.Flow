using System.IO;
using System.Text.Json;
using Serilog;

namespace Bishop.Flow.Settings;

/// <summary>How <see cref="JsonFileStore{T}.Load"/> arrived at the value it returned.</summary>
internal enum JsonFileLoadStatus
{
    /// <summary>The file existed and parsed cleanly; the returned value is the user's own.</summary>
    Loaded,

    /// <summary>No file on disk; defaults were used and written out for next time.</summary>
    Missing,

    /// <summary>The file existed but could not be read or parsed; defaults were used.</summary>
    Corrupt,
}

/// <summary>The outcome of a load: the resolved value plus how it was obtained.</summary>
internal sealed record JsonFileLoadResult<T>(T Value, JsonFileLoadStatus Status);

/// <summary>
/// Reads and writes a single JSON document of type <typeparamref name="T"/> at a fixed path. A
/// missing or unreadable file resolves to a freshly built default (never throws), so startup can
/// always proceed: a missing file is (re)written with defaults so the user has something to edit,
/// while a corrupt file is left in place so it can be repaired. The file is written indented so it
/// stays hand-editable. This is the shared backbone behind <see cref="SettingsStore"/> and
/// <see cref="GlossaryStore"/>.
/// </summary>
internal sealed class JsonFileStore<T> where T : class
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly Func<T> _defaultFactory;

    public JsonFileStore(string filePath, Func<T> defaultFactory)
    {
        _filePath = filePath;
        _defaultFactory = defaultFactory;
    }

    /// <summary>The full path to the backing JSON file.</summary>
    public string FilePath => _filePath;

    /// <summary>
    /// Loads the document, falling back to defaults on a missing or corrupt file. A missing file is
    /// (re)written with defaults so the user has something to edit; a corrupt file is left in place
    /// so the user can repair it. Both fallback paths are logged.
    /// </summary>
    public JsonFileLoadResult<T> Load()
    {
        if (!File.Exists(_filePath))
        {
            Log.Information("{Path} not found; writing defaults", _filePath);
            T defaults = _defaultFactory();
            TrySave(defaults);
            return new JsonFileLoadResult<T>(defaults, JsonFileLoadStatus.Missing);
        }

        try
        {
            string json = File.ReadAllText(_filePath);
            T? value = TryParse(json);
            if (value is null)
            {
                Log.Warning("{Path} was unreadable; falling back to defaults", _filePath);
                return new JsonFileLoadResult<T>(_defaultFactory(), JsonFileLoadStatus.Corrupt);
            }

            return new JsonFileLoadResult<T>(value, JsonFileLoadStatus.Loaded);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to read {Path}; falling back to defaults", _filePath);
            return new JsonFileLoadResult<T>(_defaultFactory(), JsonFileLoadStatus.Corrupt);
        }
    }

    /// <summary>Persists <paramref name="value"/> as indented JSON. Throws on I/O failure.</summary>
    public void Save(T value)
    {
        string json = JsonSerializer.Serialize(value, SerializerOptions);
        File.WriteAllText(_filePath, json);
    }

    /// <summary>
    /// Deserializes a JSON document into <typeparamref name="T"/>, returning <c>null</c> for
    /// malformed JSON (or a bare <c>null</c> literal) so callers can treat it as corrupt.
    /// </summary>
    internal static T? TryParse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, SerializerOptions);
        }
        catch (JsonException)
        // Stryker disable once all : equivalent mutant — emptying the catch body still returns null via
        // the method's default fall-through, so no test can distinguish it from the explicit `return null`.
        {
            return null;
        }
    }

    private void TrySave(T value)
    {
        try
        {
            Save(value);
        }
        catch (Exception ex)
        {
            // Writing defaults is best-effort: if the directory is unwritable we still run on the
            // in-memory defaults, so log and carry on rather than failing startup.
            Log.Warning(ex, "Could not write defaults to {Path}", _filePath);
        }
    }
}
