using System.IO;
using Wafl.Infrastructure;

namespace Wafl.Settings;

/// <summary>
/// Reads and writes <c>replacements.json</c> under <see cref="AppPaths.ReplacementsDirectory"/>, like
/// <see cref="GlossaryStore"/>: a missing file is written out with the default rules, and a corrupt one
/// resolves to them (never throws) so startup can always proceed.
/// </summary>
internal sealed class ReplacementsStore
{
    private const string FileName = "replacements.json";

    private readonly JsonFileStore<Replacements> _store;

    public ReplacementsStore(AppPaths paths)
    {
        _store = new JsonFileStore<Replacements>(
            Path.Combine(paths.ReplacementsDirectory, FileName),
            static () => new Replacements());
    }

    /// <summary>The full path to <c>replacements.json</c>.</summary>
    public string FilePath => _store.FilePath;

    /// <summary>Loads the replacements, falling back to the defaults on a missing or corrupt file.</summary>
    public Replacements Load() => _store.Load().Value;

    /// <summary>Persists <paramref name="replacements"/> as indented JSON. Throws on I/O failure.</summary>
    public void Save(Replacements replacements) => _store.Save(replacements);
}
