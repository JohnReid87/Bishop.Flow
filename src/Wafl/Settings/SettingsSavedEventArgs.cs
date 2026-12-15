namespace Wafl.Settings;

/// <summary>
/// Carries the values persisted by a successful settings save so the host can refresh its
/// in-memory copies (and apply the glossary live), so reopening the window reflects what was just
/// saved.
/// </summary>
internal sealed class SettingsSavedEventArgs : EventArgs
{
    public SettingsSavedEventArgs(
        AppSettings settings, Glossary glossary, Replacements replacements, bool requiresRestart = false)
    {
        Settings = settings;
        Glossary = glossary;
        Replacements = replacements;
        RequiresRestart = requiresRestart;
    }

    /// <summary>
    /// Whether the save is about to relaunch the app. The host skips applying anything live (such as a
    /// glossary swap) when it is, since the restart picks the new values up anyway.
    /// </summary>
    public bool RequiresRestart { get; }

    /// <summary>The settings just written through the store.</summary>
    public AppSettings Settings { get; }

    /// <summary>The glossary just written through the store.</summary>
    public Glossary Glossary { get; }

    /// <summary>The replacements just written through the store.</summary>
    public Replacements Replacements { get; }
}
