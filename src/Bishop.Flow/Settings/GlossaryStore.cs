using System.IO;
using System.Text.Json;
using Bishop.Flow.Infrastructure;
using Serilog;

namespace Bishop.Flow.Settings;

/// <summary>
/// Reads and writes <c>glossary.json</c> under <see cref="AppPaths.GlossaryDirectory"/>, mirroring
/// <see cref="SettingsStore"/>. A missing file is written out with the .NET-seeded defaults so the
/// user has a starting point to edit; a corrupt file resolves to the seeded defaults (never throws)
/// so startup can always proceed. The file is written indented so it stays hand-editable.
/// </summary>
public sealed class GlossaryStore
{
    private const string FileName = "glossary.json";

    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    private readonly string _filePath;

    public GlossaryStore(AppPaths paths)
    {
        _filePath = Path.Combine(paths.GlossaryDirectory, FileName);
    }

    /// <summary>The full path to <c>glossary.json</c>.</summary>
    public string FilePath => _filePath;

    /// <summary>
    /// Loads the glossary, falling back to the seeded defaults on a missing or corrupt file. A
    /// missing file is (re)written with the defaults so the user has something to edit; a corrupt
    /// file is left in place so the user can repair it. Both fallback paths are logged.
    /// </summary>
    public Glossary Load()
    {
        if (!File.Exists(_filePath))
        {
            Log.Information("glossary.json not found at {Path}; writing seeded defaults", _filePath);
            var defaults = new Glossary();
            TrySave(defaults);
            return defaults;
        }

        try
        {
            string json = File.ReadAllText(_filePath);
            Glossary? glossary = TryParse(json);
            if (glossary is null)
            {
                Log.Warning("glossary.json at {Path} was unreadable; falling back to seeded defaults", _filePath);
                return new Glossary();
            }

            return glossary;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to read glossary.json at {Path}; falling back to seeded defaults", _filePath);
            return new Glossary();
        }
    }

    /// <summary>Persists <paramref name="glossary"/> as indented JSON. Throws on I/O failure.</summary>
    public void Save(Glossary glossary)
    {
        string json = JsonSerializer.Serialize(glossary, SerializerOptions);
        File.WriteAllText(_filePath, json);
    }

    /// <summary>
    /// Deserializes a JSON document into <see cref="Glossary"/>, returning <c>null</c> for malformed
    /// JSON (or a bare <c>null</c> literal) so callers can treat it as corrupt.
    /// </summary>
    internal static Glossary? TryParse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Glossary>(json, SerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void TrySave(Glossary glossary)
    {
        try
        {
            Save(glossary);
        }
        catch (Exception ex)
        {
            // Writing defaults is best-effort: if the directory is unwritable we still run on the
            // in-memory defaults, so log and carry on rather than failing startup.
            Log.Warning(ex, "Could not write default glossary.json to {Path}", _filePath);
        }
    }
}
