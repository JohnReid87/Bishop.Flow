using System.IO;

namespace Wafl.Infrastructure;

/// <summary>
/// Moves the app's data from where it lived as Bishop Flow (<c>%APPDATA%\Bishop\Flow</c> and
/// <c>%LOCALAPPDATA%\Bishop\Flow</c>) to its Wafl folders, once, at startup before anything else
/// touches them. A same-drive move, so the multi-GB models and GPU runtime aren't copied or
/// downloaded again.
/// </summary>
/// <remarks>
/// Runs before logging starts (the logs folder is one of the things moved), so it returns what it
/// did for the caller to log. It never throws: anything it can't move stays where it was, and the app
/// carries on with defaults for it.
/// </remarks>
internal static class LegacyDataMigration
{
    /// <summary>Moves <paramref name="legacy"/>'s roaming and local roots into <paramref name="current"/>'s.</summary>
    public static IReadOnlyList<string> Run(AppPaths legacy, AppPaths current) =>
        [.. MoveRoot(legacy.RoamingRoot, current.RoamingRoot), .. MoveRoot(legacy.LocalRoot, current.LocalRoot)];

    /// <summary>
    /// Moves <paramref name="from"/> to <paramref name="to"/> whole when <paramref name="to"/> doesn't
    /// exist yet. If that's refused (a file still open, often by an old copy that's only just exited)
    /// or <paramref name="to"/> already exists, it merges instead: everything <paramref name="to"/>
    /// lacks is moved across, folder by folder, and anything already there is kept as it is. Removes
    /// <paramref name="from"/>, and its parent, once they're empty.
    /// </summary>
    internal static IReadOnlyList<string> MoveRoot(string from, string to, int attempts = 3, int retryDelayMs = 500)
    {
        var report = new List<string>();
        if (!Directory.Exists(from))
        {
            return report;
        }

        try
        {
            if (!Directory.Exists(to) && TryMoveWhole(from, to, attempts, retryDelayMs, report))
            {
                report.Add($"Moved {from} to {to}");
            }
            else
            {
                Directory.CreateDirectory(to);
                MoveMissingEntries(from, to, report);
                DeleteEmptyFolders(from);
            }

            DeleteIfEmpty(from);
            DeleteIfEmpty(Path.GetDirectoryName(from)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            report.Add($"Couldn't move {from} to {to}: {ex.Message}");
        }

        return report;
    }

    private static bool TryMoveWhole(string from, string to, int attempts, int retryDelayMs, List<string> report)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= attempts)
                {
                    report.Add($"Couldn't move {from} in one go ({ex.Message}); moving what can be moved");
                    return false;
                }

                Thread.Sleep(retryDelayMs);
            }
        }
    }

    private static void MoveMissingEntries(string from, string to, List<string> report)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(from))
        {
            string target = Path.Combine(to, Path.GetFileName(entry));
            if (Directory.Exists(entry) && Directory.Exists(target))
            {
                MoveMissingEntries(entry, target, report);
                continue;
            }

            if (Path.Exists(target))
            {
                report.Add($"Kept {entry}: {target} already exists");
                continue;
            }

            try
            {
                if (Directory.Exists(entry))
                {
                    Directory.Move(entry, target);
                }
                else
                {
                    File.Move(entry, target);
                }

                report.Add($"Moved {entry} to {target}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                report.Add($"Couldn't move {entry} to {target}: {ex.Message}");
            }
        }
    }

    private static void DeleteEmptyFolders(string directory)
    {
        foreach (string child in Directory.EnumerateDirectories(directory))
        {
            DeleteEmptyFolders(child);
            DeleteIfEmpty(child);
        }
    }

    private static void DeleteIfEmpty(string directory)
    {
        if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
        }
    }
}
