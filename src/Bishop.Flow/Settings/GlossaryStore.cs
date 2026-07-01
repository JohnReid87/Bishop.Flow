using System.IO;
using Bishop.Flow.Infrastructure;

namespace Bishop.Flow.Settings;

/// <summary>
/// Reads and writes <c>glossary.json</c> under <see cref="AppPaths.GlossaryDirectory"/>, mirroring
/// <see cref="SettingsStore"/>. A missing file is written out with the .NET-seeded defaults so the
/// user has a starting point to edit; a corrupt file resolves to the seeded defaults (never throws)
/// so startup can always proceed. A thin, type-specific wrapper over <see cref="JsonFileStore{T}"/>,
/// which holds the shared load/save/fallback behaviour.
/// </summary>
internal sealed class GlossaryStore
{
    private const string FileName = "glossary.json";

    private readonly JsonFileStore<Glossary> _store;

    public GlossaryStore(AppPaths paths)
    {
        _store = new JsonFileStore<Glossary>(
            Path.Combine(paths.GlossaryDirectory, FileName),
            static () => new Glossary());
    }

    /// <summary>The full path to <c>glossary.json</c>.</summary>
    public string FilePath => _store.FilePath;

    /// <summary>Loads the glossary, falling back to the seeded defaults on a missing or corrupt file.</summary>
    public Glossary Load() => _store.Load().Value;

    /// <summary>Persists <paramref name="glossary"/> as indented JSON. Throws on I/O failure.</summary>
    public void Save(Glossary glossary) => _store.Save(glossary);
}
