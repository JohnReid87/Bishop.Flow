using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using SherpaOnnx;

namespace Wafl.Bench;

/// <summary>
/// A speech engine other than the app's, run over the saved clips for a second opinion on them (see
/// <see cref="CompareCommand"/>). All run through sherpa-onnx, the same library as the app, so the bench
/// needs nothing more; they came out of the Dec 2026 engine spike (the <c>archive/asr-models</c> work).
/// </summary>
/// <param name="Id">Its name on the command line and in the saved transcripts.</param>
/// <param name="Name">Its name in the review window and reports.</param>
/// <param name="Archive">The sherpa-onnx release archive holding its model.</param>
internal sealed record OtherEngine(string Id, string Name, string Archive)
{
    /// <summary>The engines compared, chosen to be unlike the app's Parakeet Unified and each other.</summary>
    public static IReadOnlyList<OtherEngine> All { get; } =
    [
        new("cohere", "Cohere Transcribe", "sherpa-onnx-cohere-transcribe-14-lang-int8-2026-04-01"),
        new("qwen3", "Qwen3-ASR", "sherpa-onnx-qwen3-asr-0.6B-int8-2026-03-25"),
        new("parakeet-v2", "Parakeet TDT v2", "sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8"),
    ];

    /// <summary>The engine with <paramref name="id"/>, or null.</summary>
    public static OtherEngine? Find(string id) =>
        All.FirstOrDefault(engine => string.Equals(engine.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Downloads an <see cref="OtherEngine"/>'s model and loads it. Network and native code, so
/// it's exercised by running <c>bench.ps1 compare</c>, not by tests.</summary>
[ExcludeFromCodeCoverage]
internal static class OtherEngineModels
{
    private const string ReleaseUrl = "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    /// <summary>The folder holding <paramref name="engine"/>'s model under <paramref name="modelsRoot"/>,
    /// downloading and unpacking it first if it isn't there.</summary>
    public static async Task<string> EnsureAsync(OtherEngine engine, string modelsRoot)
    {
        string folder = Path.Combine(modelsRoot, engine.Archive);
        if (Directory.Exists(folder))
        {
            return folder;
        }

        Directory.CreateDirectory(modelsRoot);
        string archive = Path.Combine(modelsRoot, engine.Archive + ".tar.bz2");
        Console.WriteLine($"Downloading {engine.Name} ({engine.Archive})…");
        using (HttpResponseMessage response = await Http.GetAsync(ReleaseUrl + engine.Archive + ".tar.bz2", HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            await using FileStream file = File.Create(archive);
            await response.Content.CopyToAsync(file);
        }

        // Windows' own tar (bsdtar) unpacks .tar.bz2, which .NET can't.
        Console.WriteLine("Unpacking…");
        string unpacking = folder + ".unpacking";
        Directory.CreateDirectory(unpacking);
        using (Process tar = Process.Start(new ProcessStartInfo("tar", ["-xjf", archive, "-C", unpacking]) { UseShellExecute = false })!)
        {
            await tar.WaitForExitAsync();
            if (tar.ExitCode != 0)
            {
                throw new InvalidOperationException($"tar couldn't unpack {archive} (exit {tar.ExitCode}).");
            }
        }

        // The archive holds one folder, named like the archive.
        string unpacked = Directory.GetDirectories(unpacking).Single();
        Directory.Move(unpacked, folder);
        Directory.Delete(unpacking);
        File.Delete(archive);
        return folder;
    }

    /// <summary>A recognizer for <paramref name="engine"/>, its model in <paramref name="folder"/>.</summary>
    public static OfflineRecognizer Load(OtherEngine engine, string folder, int threads, bool gpu)
    {
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = 16000;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.NumThreads = threads;
        config.ModelConfig.Provider = gpu ? "cuda" : "cpu";
        config.DecodingMethod = "greedy_search";
        string tokens = Path.Combine(folder, "tokens.txt");
        if (File.Exists(tokens))
        {
            config.ModelConfig.Tokens = tokens;
        }

        switch (engine.Id)
        {
            case "cohere":
                config.ModelConfig.CohereTranscribe.Encoder = Find(folder, "encoder");
                config.ModelConfig.CohereTranscribe.Decoder = Find(folder, "decoder");
                config.ModelConfig.CohereTranscribe.Language = "en";
                config.ModelConfig.CohereTranscribe.UsePunct = 1;
                config.ModelConfig.CohereTranscribe.UseItn = 1; // digits, as dictation writes them
                break;
            case "qwen3":
                config.ModelConfig.Qwen3Asr.ConvFrontend = Find(folder, "conv");
                config.ModelConfig.Qwen3Asr.Encoder = Find(folder, "encoder");
                config.ModelConfig.Qwen3Asr.Decoder = Find(folder, "decoder");
                config.ModelConfig.Qwen3Asr.Tokenizer = Directory.GetDirectories(folder, "*tokenizer*").FirstOrDefault() ?? folder;
                config.ModelConfig.Qwen3Asr.MaxNewTokens = 256;
                config.ModelConfig.Qwen3Asr.MaxTotalLen = 1024;
                config.ModelConfig.Qwen3Asr.Temperature = 0;
                config.ModelConfig.Qwen3Asr.TopP = 1;
                break;
            default: // a NeMo Parakeet transducer
                config.FeatConfig.FeatureDim = 128;
                config.ModelConfig.Transducer.Encoder = Find(folder, "encoder");
                config.ModelConfig.Transducer.Decoder = Find(folder, "decoder");
                config.ModelConfig.Transducer.Joiner = Find(folder, "joiner");
                config.ModelConfig.ModelType = "nemo_transducer";
                break;
        }

        return new OfflineRecognizer(config);
    }

    /// <summary>The model's text for 16 kHz <paramref name="samples"/>.</summary>
    public static string Transcribe(OfflineRecognizer recognizer, float[] samples)
    {
        using OfflineStream stream = recognizer.CreateStream();
        stream.AcceptWaveform(16000, samples);
        recognizer.Decode(stream);
        return stream.Result.Text.Trim();
    }

    // The one model file matching a name part, preferring int8 weights (some archives prefix their
    // files, e.g. "cohere-encoder.int8.onnx").
    private static string Find(string folder, string part)
    {
        List<string> files = [.. Directory.GetFiles(folder, $"*{part}*.onnx").Order(StringComparer.Ordinal)];
        return files.FirstOrDefault(f => f.Contains("int8", StringComparison.Ordinal))
            ?? files.FirstOrDefault()
            ?? throw new FileNotFoundException($"No *{part}*.onnx in {folder}");
    }
}
