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
    /// exist yet; otherwise moves each entry <paramref name="to"/> lacks and leaves the rest. Removes
    /// <paramref name="from"/>, and its parent, once they're empty.
    /// </summary>
    internal static IReadOnlyList<string> MoveRoot(string from, string to)
    {
        var report = new List<string>();
        if (!Directory.Exists(from))
        {
            return report;
        }

        try
        {
            if (!Directory.Exists(to))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                Directory.Move(from, to);
                report.Add($"Moved {from} to {to}");
            }
            else
            {
                MoveMissingEntries(from, to, report);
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

    private static void MoveMissingEntries(string from, string to, List<string> report)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(from))
        {
            string target = Path.Combine(to, Path.GetFileName(entry));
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

    private static void DeleteIfEmpty(string directory)
    {
        if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
        }
    }
}
