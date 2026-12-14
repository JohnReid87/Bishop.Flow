namespace Bishop.Flow.Startup;

/// <summary>Where updates come from: Velopack and GitHub releases in production (see <see cref="VelopackUpdateSource"/>).</summary>
internal interface IAppUpdateSource
{
    /// <summary>Whether this copy was installed by the installer and so can update itself.</summary>
    bool IsInstalled { get; }

    /// <summary>The running version, e.g. "1.2.0"; null when not installed.</summary>
    string? CurrentVersion { get; }

    /// <summary>
    /// Checks for a newer version and downloads it, ready to apply. Returns its version, or null when
    /// this is the newest.
    /// </summary>
    Task<string?> DownloadLatestAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Hands over to the updater, which waits for this process to exit, applies the downloaded update
    /// and starts the new version. The caller must then exit promptly.
    /// </summary>
    void ApplyOnExitAndRestart();
}
