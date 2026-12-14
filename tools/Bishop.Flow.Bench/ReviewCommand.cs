using Bishop.Flow.Clips;
using NAudio.Wave;

namespace Bishop.Flow.Bench;

/// <summary>
/// <c>review</c>: plays each unreviewed clip and asks for its correct text, which becomes the clip's
/// reference for scoring accuracy. Enter accepts the model's text as correct.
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
            For each clip: Enter if the text is right, or type the correct text.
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

    // Plays the clip and handles answers until one settles it. Returns false to stop reviewing.
    private static bool Review(ClipLibrary library, string id, SavedClip clip, byte[] audio)
    {
        using var player = new ClipPlayer(audio);
        while (true)
        {
            Console.Write("> ");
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
                    // Accepting the model's text; a clip it heard nothing in is accepted as silence.
                    library.SetReference(id, clip.Transcript ?? "");
                    return true;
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
