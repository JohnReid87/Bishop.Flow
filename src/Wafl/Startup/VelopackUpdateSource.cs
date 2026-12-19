using System.Diagnostics.CodeAnalysis;
using System.IO;
using Serilog;
using Velopack;
using Velopack.Sources;

namespace Wafl.Startup;

/// <summary>
/// Updates from the GitHub repository's releases, through Velopack. Setting the
/// <c>WAFL_UPDATE_FOLDER</c> environment variable to a folder of <c>pack.ps1</c> output
/// checks there instead, to try an update without publishing a release.
/// </summary>
/// <remarks>Excluded from coverage: a pass-through to Velopack, which needs a real install to run.</remarks>
[ExcludeFromCodeCoverage]
internal sealed class VelopackUpdateSource : IAppUpdateSource
{
    /// <summary>The repository whose releases carry the installer and updates.</summary>
    internal const string RepositoryUrl = "https://github.com/johnreid-dev/Wafl";

    /// <summary>The environment variable that points update checks at a local folder instead.</summary>
    internal const string LocalFolderVariable = "WAFL_UPDATE_FOLDER";

    private readonly UpdateManager _manager = CreateManager();

    private static UpdateManager CreateManager()
    {
        if (Environment.GetEnvironmentVariable(LocalFolderVariable) is { Length: > 0 } folder)
        {
            if (LocalFolder(folder) is { } local)
            {
                Log.Warning("WAFL_UPDATE_FOLDER is active, checking for updates in {Folder}", local.FullName);
                return new UpdateManager(new SimpleFileSource(local));
            }

            Log.Warning("Ignoring WAFL_UPDATE_FOLDER because it isn't an absolute local folder");
        }

        return new UpdateManager(new GithubSource(RepositoryUrl, null, false));
    }

    internal static DirectoryInfo? LocalFolder(string path)
    {
        // Only drive-qualified paths. Check the drive before touching a mapped share.
        if (!Path.IsPathFullyQualified(path) || path[1] != ':')
        {
            return null;
        }

        try
        {
            var folder = new DirectoryInfo(path);
            if (new DriveInfo(folder.Root.FullName).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
            {
                return null;
            }

            // Reject links and junctions, including those in parent directories.
            var current = folder.Root;
            foreach (string part in folder.FullName[current.FullName.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = new DirectoryInfo(Path.Combine(current.FullName, part));
                if (!current.Exists || current.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    return null;
                }
            }

            return folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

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
