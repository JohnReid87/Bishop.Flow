using System.IO;
using Bishop.Flow.Infrastructure;

namespace Bishop.Flow.Settings;

/// <summary>
/// Reads and writes <c>settings.json</c> under <see cref="AppPaths.SettingsDirectory"/>. A missing
/// or unreadable file resolves to defaults (never throws), so startup can always proceed; the
/// caller surfaces the fallback to the user via a tray balloon. A thin, type-specific wrapper over
/// <see cref="JsonFileStore{T}"/>, which holds the shared load/save/fallback behaviour.
/// </summary>
internal sealed class SettingsStore
{
    private const string FileName = "settings.json";

    private readonly JsonFileStore<AppSettings> _store;

    public SettingsStore(AppPaths paths)
    {
        _store = new JsonFileStore<AppSettings>(
            Path.Combine(paths.SettingsDirectory, FileName),
            static () => new AppSettings());
    }

    /// <summary>The full path to <c>settings.json</c>.</summary>
    public string FilePath => _store.FilePath;

    /// <summary>Loads settings, falling back to defaults on a missing or corrupt file.</summary>
    public JsonFileLoadResult<AppSettings> Load() => _store.Load();

    /// <summary>Persists <paramref name="settings"/> as indented JSON. Throws on I/O failure.</summary>
    public void Save(AppSettings settings) => _store.Save(settings);
}
