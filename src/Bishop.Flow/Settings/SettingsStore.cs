using System.IO;
using System.Text.Json;
using Bishop.Flow.Infrastructure;
using Serilog;

namespace Bishop.Flow.Settings;

/// <summary>How <see cref="SettingsStore.Load"/> arrived at the settings it returned.</summary>
public enum SettingsLoadStatus
{
    /// <summary>The file existed and parsed cleanly; the returned settings are the user's own.</summary>
    Loaded,

    /// <summary>No file on disk; defaults were used and written out for next time.</summary>
    Missing,

    /// <summary>The file existed but could not be read or parsed; defaults were used.</summary>
    Corrupt,
}

/// <summary>The outcome of a load: the resolved settings plus how they were obtained.</summary>
public sealed record SettingsLoadResult(AppSettings Settings, SettingsLoadStatus Status);

/// <summary>
/// Reads and writes <c>settings.json</c> under <see cref="AppPaths.SettingsDirectory"/>. A missing
/// or unreadable file resolves to defaults (never throws), so startup can always proceed; the
/// caller surfaces the fallback to the user via a tray balloon. The file is written indented so it
/// stays hand-editable.
/// </summary>
public sealed class SettingsStore
{
    private const string FileName = "settings.json";

    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    private readonly string _filePath;

    public SettingsStore(AppPaths paths)
    {
        _filePath = Path.Combine(paths.SettingsDirectory, FileName);
    }

    /// <summary>The full path to <c>settings.json</c>.</summary>
    public string FilePath => _filePath;

    /// <summary>
    /// Loads settings, falling back to defaults on a missing or corrupt file. A missing file is
    /// (re)written with defaults so the user has something to edit; a corrupt file is left in place
    /// so the user can repair it. Both fallback paths are logged.
    /// </summary>
    public SettingsLoadResult Load()
    {
        if (!File.Exists(_filePath))
        {
            Log.Information("settings.json not found at {Path}; writing defaults", _filePath);
            var defaults = new AppSettings();
            TrySave(defaults);
            return new SettingsLoadResult(defaults, SettingsLoadStatus.Missing);
        }

        try
        {
            string json = File.ReadAllText(_filePath);
            AppSettings? settings = TryParse(json);
            if (settings is null)
            {
                Log.Warning("settings.json at {Path} was unreadable; falling back to defaults", _filePath);
                return new SettingsLoadResult(new AppSettings(), SettingsLoadStatus.Corrupt);
            }

            return new SettingsLoadResult(settings, SettingsLoadStatus.Loaded);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to read settings.json at {Path}; falling back to defaults", _filePath);
            return new SettingsLoadResult(new AppSettings(), SettingsLoadStatus.Corrupt);
        }
    }

    /// <summary>Persists <paramref name="settings"/> as indented JSON. Throws on I/O failure.</summary>
    public void Save(AppSettings settings)
    {
        string json = JsonSerializer.Serialize(settings, SerializerOptions);
        File.WriteAllText(_filePath, json);
    }

    /// <summary>
    /// Deserializes a JSON document into <see cref="AppSettings"/>, returning <c>null</c> for
    /// malformed JSON (or a bare <c>null</c> literal) so callers can treat it as corrupt.
    /// </summary>
    internal static AppSettings? TryParse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void TrySave(AppSettings settings)
    {
        try
        {
            Save(settings);
        }
        catch (Exception ex)
        {
            // Writing defaults is best-effort: if the directory is unwritable we still run on the
            // in-memory defaults, so log and carry on rather than failing startup.
            Log.Warning(ex, "Could not write default settings.json to {Path}", _filePath);
        }
    }
}
