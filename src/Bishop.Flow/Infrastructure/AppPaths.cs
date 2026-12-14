using System.IO;

namespace Bishop.Flow.Infrastructure;

/// <summary>
/// Resolves the on-disk locations Bishop Flow uses. Roaming data
/// (<c>%APPDATA%\Bishop\Flow\</c>) holds user-authored content that should follow
/// the user between machines — settings and the glossary. Local data
/// (<c>%LOCALAPPDATA%\Bishop\Flow\</c>) holds machine-specific, regenerable content —
/// downloaded models and logs.
/// </summary>
/// <remarks>
/// Directory-returning members are pure — they compute a path without touching the
/// filesystem. Call <see cref="EnsureDirectoriesExist"/> once at startup before writing
/// into any of them.
/// </remarks>
internal sealed class AppPaths
{
    private const string Vendor = "Bishop";
    private const string Product = "Flow";

    /// <summary>Root for roaming, user-authored data (<c>%APPDATA%\Bishop\Flow\</c>).</summary>
    public string RoamingRoot { get; }

    /// <summary>Root for local, machine-specific data (<c>%LOCALAPPDATA%\Bishop\Flow\</c>).</summary>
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
        return new AppPaths(
            Path.Combine(appData, Vendor, Product),
            Path.Combine(localAppData, Vendor, Product));
    }

    /// <summary>Holds user settings.</summary>
    public string SettingsDirectory => Path.Combine(RoamingRoot, "settings");

    /// <summary>Holds the user glossary.</summary>
    public string GlossaryDirectory => Path.Combine(RoamingRoot, "glossary");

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
        Directory.CreateDirectory(ModelsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
