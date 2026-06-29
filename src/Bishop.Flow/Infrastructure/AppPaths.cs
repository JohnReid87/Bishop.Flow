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
/// Directory-returning members create the directory on first use, so callers can
/// resolve a path and immediately write into it.
/// </remarks>
public sealed class AppPaths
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

    /// <summary>Holds user settings. Created on first use.</summary>
    public string SettingsDirectory => Ensure(Path.Combine(RoamingRoot, "settings"));

    /// <summary>Holds the user glossary. Created on first use.</summary>
    public string GlossaryDirectory => Ensure(Path.Combine(RoamingRoot, "glossary"));

    /// <summary>Holds downloaded models. Created on first use.</summary>
    public string ModelsDirectory => Ensure(Path.Combine(LocalRoot, "models"));

    /// <summary>Holds captured audio clips awaiting transcription. Created on first use.</summary>
    public string CaptureDirectory => Ensure(Path.Combine(LocalRoot, "captures"));

    /// <summary>Holds rolling log files. Created on first use.</summary>
    public string LogsDirectory => Ensure(Path.Combine(LocalRoot, "logs"));

    private static string Ensure(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }
}
