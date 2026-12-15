using Wafl.Clips;
using NAudio.Wave;

namespace Wafl.Bench;

/// <summary>
/// <c>review</c>: plays each unreviewed clip and asks for its correct text, which becomes the clip's
/// reference for scoring accuracy. Enter accepts the model's text as correct; a correction is either the
/// whole text or just the fixes (<see cref="ReviewFixes"/>), which are shown applied before saving.
/// </summary>
internal static class ReviewCommand
{
    public static int Run(ClipLibrary library, bool all)
    {
        var pending = library.List().Where(c => all || c.Clip.Reference is null).ToList();
        if (pending.Count == 0)
        {
            Console.WriteLine(all ? "No clips saved." : "Every clip is reviewed.");
            return 0;
        }

        Console.WriteLine("""
            For each clip: Enter if the text is right. Otherwise type just the fixes, wrong = right,
            separated by semicolons (Roslin = Roslyn; new get = NuGet; an empty right side deletes),
            or the whole correct text. Case, punctuation and filler words don't matter.
            /r replays, /s skips, /d deletes the clip, /q stops.
            """);

        for (int i = 0; i < pending.Count; i++)
        {
            (string id, SavedClip clip) = pending[i];
            Console.WriteLine();
            Console.WriteLine($"[{i + 1}/{pending.Count}] {clip.RecordedAt.ToLocalTime():yyyy-MM-dd HH:mm} · {clip.AudioSeconds:F1} s · {clip.Model}");
            Console.WriteLine($"  Model:     {clip.Transcript ?? "(nothing)"}");
            if (clip.Reference is not null)
            {
                Console.WriteLine($"  Reviewed:  {clip.Reference}");
            }

            byte[] audio = library.ReadAudio(id);
            if (!Review(library, id, clip, audio))
            {
                break;
            }
        }

        return 0;
    }

    // Plays the clip and handles answers until one settles it. Returns false to stop reviewing. Fixes
    // aren't saved straight away: the corrected text is shown, and Enter saves it (more fixes apply on
    // top of it).
    private static bool Review(ClipLibrary library, string id, SavedClip clip, byte[] audio)
    {
        using var player = new ClipPlayer(audio);
        string? pending = null;
        while (true)
        {
            Console.Write(pending is null ? "> " : "  Enter saves it, or type more fixes > ");
            string? answer = Console.ReadLine();
            switch (answer?.Trim())
            {
                case null or "/q":
                    return false;
                case "/r":
                    player.Replay();
                    continue;
                case "/s":
                    return true;
                case "/d":
                    library.Delete(id);
                    Console.WriteLine("  Deleted.");
                    return true;
                case "":
                    // The fixed text, or the model's own (a clip it heard nothing in is accepted as silence).
                    library.SetReference(id, pending ?? clip.Transcript ?? "");
                    return true;
                case { } fixes when ReviewFixes.AreFixes(fixes):
                    (string? text, string? error) = ReviewFixes.Apply(pending ?? clip.Transcript ?? "", fixes);
                    if (error is not null)
                    {
                        Console.WriteLine($"  {error}");
                        continue;
                    }

                    pending = text;
                    Console.WriteLine($"  Becomes:   {pending}");
                    continue;
                default:
                    library.SetReference(id, answer.Trim());
                    return true;
            }
        }
    }

    /// <summary>Plays a WAV in the background from the start, and again on <see cref="Replay"/>.</summary>
    private sealed class ClipPlayer : IDisposable
    {
        private readonly WaveFileReader _reader;
        private readonly WaveOutEvent _output = new();

        public ClipPlayer(byte[] wav)
        {
            _reader = new WaveFileReader(new MemoryStream(wav));
            _output.Init(_reader);
            _output.Play();
        }

        public void Replay()
        {
            _output.Stop();
            _reader.Position = 0;
            _output.Play();
        }

        public void Dispose()
        {
            _output.Dispose();
            _reader.Dispose();
        }
    }
}
