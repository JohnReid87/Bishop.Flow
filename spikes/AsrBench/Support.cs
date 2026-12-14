using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AsrBench;

internal sealed record Options(
    string Engine, string DataDir, string ModelsDir, string WhisperModelsDir, int Threads, int PerSpeaker, string OutDir)
{
    public static Options Parse(string[] args)
    {
        string Get(string name, string fallback)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        return new Options(
            args.Length > 0 ? args[0] : throw new ArgumentException("engine required"),
            Get("--data", "data/LibriSpeech/test-other"),
            Get("--models", "models"),
            Get("--whisper-models", Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bishop", "Flow", "models")),
            int.Parse(Get("--threads", "8"), CultureInfo.InvariantCulture),
            int.Parse(Get("--per-speaker", "4"), CultureInfo.InvariantCulture),
            Get("--out", "results"));
    }
}

internal sealed record Utterance(string Id, string Reference, float[] Samples);

/// <summary>LibriSpeech loader: picks the first N utterances per speaker, decodes FLAC to 16 kHz mono float.</summary>
internal static class Corpus
{
    public static List<Utterance> Load(string dataDir, int perSpeaker)
    {
        var result = new List<Utterance>();
        foreach (string speakerDir in Directory.GetDirectories(dataDir).Order())
        {
            var picked = new List<(string Id, string Text, string Path)>();
            foreach (string chapterDir in Directory.GetDirectories(speakerDir).Order())
            {
                string transFile = Directory.GetFiles(chapterDir, "*.trans.txt").Single();
                foreach (string line in File.ReadLines(transFile))
                {
                    int space = line.IndexOf(' ');
                    string id = line[..space];
                    picked.Add((id, line[(space + 1)..], Path.Combine(chapterDir, id + ".flac")));
                }
            }

            // Prefer dictation-length clips (2–15 s of speech) — skip very short and very long ones.
            foreach (var (id, text, path) in picked)
            {
                if (result.Count(u => u.Id.StartsWith(Path.GetFileName(speakerDir) + "-", StringComparison.Ordinal)) >= perSpeaker)
                {
                    break;
                }

                float[] samples = Audio.Read16kMono(path);
                double seconds = samples.Length / 16000.0;
                if (seconds is >= 2 and <= 15)
                {
                    result.Add(new Utterance(id, text, samples));
                }
            }
        }

        return result;
    }
}

internal static class Audio
{
    public static float[] Read16kMono(string path)
    {
        using var reader = new MediaFoundationReader(path);
        ISampleProvider provider = reader.ToSampleProvider();
        if (provider.WaveFormat.Channels > 1)
        {
            provider = provider.ToMono();
        }

        if (provider.WaveFormat.SampleRate != 16000)
        {
            provider = new WdlResamplingSampleProvider(provider, 16000);
        }

        var all = new List<float>();
        float[] buffer = new float[16000];
        int read;
        while ((read = provider.Read(buffer, 0, buffer.Length)) > 0)
        {
            all.AddRange(buffer.AsSpan(0, read));
        }

        return [.. all];
    }

    public static byte[] ToWav(float[] samples)
    {
        using var memory = new MemoryStream();
        using (var writer = new WaveFileWriter(memory, new WaveFormat(16000, 16, 1)))
        {
            foreach (float s in samples)
            {
                writer.WriteSample(s);
            }
        }

        return memory.ToArray();
    }
}

/// <summary>The test conditions: clean, fast (sped-up) speech, and noisy speech.</summary>
internal static class Conditions
{
    public static readonly string[] Names = ["clean", "fast", "noisy"];

    public static float[] Apply(string condition, float[] samples, string id) => condition switch
    {
        "clean" => samples,
        "fast" => Speed(samples, 1.3),
        "noisy" => AddNoise(samples, snrDb: 10, seed: id.GetHashCode(StringComparison.Ordinal)),
        _ => throw new ArgumentException(condition),
    };

    /// <summary>Speed perturbation (as in Kaldi/ESPnet augmentation): linear-interpolated resample.</summary>
    private static float[] Speed(float[] x, double factor)
    {
        int n = (int)(x.Length / factor);
        float[] y = new float[n];
        for (int i = 0; i < n; i++)
        {
            double pos = i * factor;
            int i0 = (int)pos;
            int i1 = Math.Min(i0 + 1, x.Length - 1);
            double frac = pos - i0;
            y[i] = (float)(x[i0] * (1 - frac) + x[i1] * frac);
        }

        return y;
    }

    private static float[] AddNoise(float[] x, double snrDb, int seed)
    {
        double power = x.Average(s => (double)s * s);
        double noiseStd = Math.Sqrt(power / Math.Pow(10, snrDb / 10));
        var rng = new Random(seed);
        float[] y = new float[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            // Box–Muller Gaussian noise.
            double g = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
            y[i] = (float)Math.Clamp(x[i] + g * noiseStd, -1, 1);
        }

        return y;
    }

    /// <summary>200 ms of silence either side, matching Bishop.Flow's capture conditioning.</summary>
    public static float[] Pad(float[] x)
    {
        const int pad = 3200;
        float[] y = new float[x.Length + 2 * pad];
        x.CopyTo(y, pad);
        return y;
    }
}

/// <summary>Word error counting with a light Whisper-style English normaliser.</summary>
internal static partial class Wer
{
    public static (int Errors, int Words) Count(string reference, string hypothesis)
    {
        string[] r = Normalize(reference);
        string[] h = Normalize(hypothesis);
        int[,] d = new int[r.Length + 1, h.Length + 1];
        for (int i = 0; i <= r.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= h.Length; j++) d[0, j] = j;
        for (int i = 1; i <= r.Length; i++)
        {
            for (int j = 1; j <= h.Length; j++)
            {
                int sub = d[i - 1, j - 1] + (r[i - 1] == h[j - 1] ? 0 : 1);
                d[i, j] = Math.Min(sub, Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1));
            }
        }

        return (d[r.Length, h.Length], r.Length);
    }

    public static string[] Normalize(string text)
    {
        string t = text.ToLowerInvariant().Replace('’', '\'');
        t = Digits().Replace(t, m => NumberWords(long.Parse(m.Value, CultureInfo.InvariantCulture)));
        t = Hyphen().Replace(t, " ");
        t = NonWord().Replace(t, " ");
        // Strip possessive/quote apostrophes at word edges, keep contractions ("don't").
        return t.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim('\''))
            .Where(w => w.Length > 0 && w is not ("uh" or "um" or "hmm" or "mm"))
            .Select(w => w switch { "mr" => "mister", "mrs" => "missus", "dr" => "doctor", "st" => "saint", _ => w })
            .ToArray();
    }

    private static readonly string[] Ones =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
         "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];

    private static readonly string[] Tens =
        ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    private static string NumberWords(long n)
    {
        if (n < 20) return Ones[n];
        if (n < 100) return Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : "");
        // Year-style reading for 1100–1999 ("eighteen ninety"), as LibriSpeech's book texts read them.
        if (n is >= 1100 and < 2000 && n % 100 != 0) return NumberWords(n / 100) + " " + NumberWords(n % 100);
        if (n < 1000) return Ones[n / 100] + " hundred" + (n % 100 > 0 ? " " + NumberWords(n % 100) : "");
        if (n < 1_000_000) return NumberWords(n / 1000) + " thousand" + (n % 1000 > 0 ? " " + NumberWords(n % 1000) : "");
        return n.ToString(CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"[-–—]")]
    private static partial Regex Hyphen();

    [GeneratedRegex(@"[^\w' ]")]
    private static partial Regex NonWord();
}
