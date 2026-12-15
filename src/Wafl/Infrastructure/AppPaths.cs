using System.IO;

namespace Wafl.Infrastructure;

/// <summary>
/// Resolves the on-disk locations Wafl uses. Roaming data
/// (<c>%APPDATA%\Wafl\</c>) holds user-authored content that should follow
/// the user between machines — settings and the glossary. Local data
/// (<c>%LOCALAPPDATA%\Wafl\</c>) holds machine-specific, regenerable content —
/// downloaded models and logs.
/// </summary>
/// <remarks>
/// Directory-returning members are pure — they compute a path without touching the
/// filesystem. Call <see cref="EnsureDirectoriesExist"/> once at startup before writing
/// into any of them.
/// </remarks>
internal sealed class AppPaths
{
    private const string Product = "Wafl";

    /// <summary>Root for roaming, user-authored data (<c>%APPDATA%\Wafl\</c>).</summary>
    public string RoamingRoot { get; }

    /// <summary>Root for local, machine-specific data (<c>%LOCALAPPDATA%\Wafl\</c>).</summary>
    public string LocalRoot { get; }

    public AppPaths(string roamingRoot, string localRoot)
    {
        RoamingRoot = roamingRoot;
        LocalRoot = localRoot;
    }

    /// <summary>Builds an <see cref="AppPaths"/> rooted at the real Windows special folders.</summary>
    public static AppPaths CreateDefault()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(Path.Combine(appData, Product), Path.Combine(localAppData, Product));
    }

    /// <summary>
    /// Where the app kept its data under its old name, Bishop Flow (<c>%APPDATA%\Bishop\Flow\</c>
    /// and <c>%LOCALAPPDATA%\Bishop\Flow\</c>). <see cref="LegacyDataMigration"/> moves it across.
    /// </summary>
    public static AppPaths CreateLegacy()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(Path.Combine(appData, "Bishop", "Flow"), Path.Combine(localAppData, "Bishop", "Flow"));
    }

    /// <summary>Holds user settings.</summary>
    public string SettingsDirectory => Path.Combine(RoamingRoot, "settings");

    /// <summary>Holds the user glossary.</summary>
    public string GlossaryDirectory => Path.Combine(RoamingRoot, "glossary");

    /// <summary>Holds the user's replacements.</summary>
    public string ReplacementsDirectory => Path.Combine(RoamingRoot, "replacements");

    /// <summary>Holds downloaded models.</summary>
    public string ModelsDirectory => Path.Combine(LocalRoot, "models");

    /// <summary>Holds rolling log files.</summary>
    public string LogsDirectory => Path.Combine(LocalRoot, "logs");

    /// <summary>
    /// Holds dictation clips saved for benchmarking (see <see cref="Clips.ClipLibrary"/>). Created on
    /// the first save, not at startup, so it only exists once the user has switched saving on.
    /// </summary>
    public string ClipsDirectory => Path.Combine(LocalRoot, "clips");

    /// <summary>
    /// Holds the words the speech model has been unsure of, for replacement suggestions (see
    /// <see cref="Suggestions.ReplacementSuggestions"/>). Created on the first save.
    /// </summary>
    public string SuggestionsDirectory => Path.Combine(LocalRoot, "suggestions");

    /// <summary>
    /// Holds the downloaded NVIDIA GPU runtime, one folder per build (see
    /// <see cref="Transcription.GpuRuntime"/>). Outside the install folder, so app updates keep it.
    /// </summary>
    public string GpuRuntimeDirectory => Path.Combine(LocalRoot, "gpu-runtime");

    /// <summary>
    /// Creates every directory this instance resolves. Call once at startup before any code
    /// writes into the resolved paths; the directory-returning properties themselves are pure.
    /// </summary>
    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(SettingsDirectory);
        Directory.CreateDirectory(GlossaryDirectory);
        Directory.CreateDirectory(ReplacementsDirectory);
        Directory.CreateDirectory(ModelsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
