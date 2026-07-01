namespace Bishop.Flow.Settings;

/// <summary>
/// Carries the values persisted by a successful settings save so the host can refresh its
/// in-memory copies. The settings themselves only take effect on restart, but the host keeps
/// these current so reopening the window reflects what was just saved.
/// </summary>
internal sealed class SettingsSavedEventArgs : EventArgs
{
    public SettingsSavedEventArgs(AppSettings settings, Glossary glossary)
    {
        Settings = settings;
        Glossary = glossary;
    }

    /// <summary>The settings just written through the store.</summary>
    public AppSettings Settings { get; }

    /// <summary>The glossary just written through the store.</summary>
    public Glossary Glossary { get; }
}
