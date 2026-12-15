using Wafl.Clips;

namespace Wafl.Bench;

/// <summary><c>clips</c>: a count of saved and reviewed clips, by model.</summary>
internal static class ClipsCommand
{
    public static int Run(ClipLibrary library)
    {
        IReadOnlyList<(string Id, SavedClip Clip)> clips = library.List();
        Console.WriteLine($"Clips folder: {library.DirectoryPath}");
        if (clips.Count == 0)
        {
            Console.WriteLine("No clips saved yet. Switch on Settings > General > Advanced > Save my dictation clips for benchmarking.");
            return 0;
        }

        Console.WriteLine(
            $"{clips.Count} clips, {clips.Sum(c => c.Clip.AudioSeconds) / 60:F1} minutes of audio, " +
            $"{clips.Count(c => c.Clip.Reference is not null || c.Clip.Unclear)} reviewed " +
            $"({clips.Count(c => c.Clip.Unclear)} unclear, left out of scores).");
        foreach (var group in clips.GroupBy(c => (c.Clip.Model, c.Clip.GlossaryEnabled)))
        {
            Console.WriteLine(
                $"  {group.Key.Model}{(group.Key.GlossaryEnabled ? " + glossary" : "")}: {group.Count()} clips, " +
                $"median {RunSummary.Percentile(group.Select(c => c.Clip.TranscribeMilliseconds).Order().ToArray(), 0.5):F0} ms when dictated");
        }

        return 0;
    }
}
