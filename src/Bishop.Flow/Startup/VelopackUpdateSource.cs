using System.Diagnostics.CodeAnalysis;
using Velopack;
using Velopack.Sources;

namespace Bishop.Flow.Startup;

/// <summary>
/// Updates from the GitHub repository's releases, through Velopack. Setting the
/// <c>BISHOP_FLOW_UPDATE_FOLDER</c> environment variable to a folder of <c>pack.ps1</c> output
/// checks there instead, to try an update without publishing a release.
/// </summary>
/// <remarks>Excluded from coverage: a pass-through to Velopack, which needs a real install to run.</remarks>
[ExcludeFromCodeCoverage]
internal sealed class VelopackUpdateSource : IAppUpdateSource
{
    /// <summary>The repository whose releases carry the installer and updates.</summary>
    internal const string RepositoryUrl = "https://github.com/JohnReid87/Bishop.Flow";

    /// <summary>The environment variable that points update checks at a local folder instead.</summary>
    internal const string LocalFolderVariable = "BISHOP_FLOW_UPDATE_FOLDER";

    private readonly UpdateManager _manager = new(
        Environment.GetEnvironmentVariable(LocalFolderVariable) is { Length: > 0 } folder
            ? new SimpleFileSource(new System.IO.DirectoryInfo(folder))
            : new GithubSource(RepositoryUrl, null, false));

    public bool IsInstalled => _manager.IsInstalled;

    public string? CurrentVersion => _manager.CurrentVersion?.ToString();

    public async Task<string?> DownloadLatestAsync(CancellationToken cancellationToken)
    {
        UpdateInfo? update = await _manager.CheckForUpdatesAsync();
        if (update is null)
        {
            return null;
        }

        await _manager.DownloadUpdatesAsync(update, null, cancellationToken);
        return update.TargetFullRelease.Version.ToString();
    }

    public void ApplyOnExitAndRestart() =>
        _manager.WaitExitThenApplyUpdates(_manager.UpdatePendingRestart, silent: true, restart: true);
}
