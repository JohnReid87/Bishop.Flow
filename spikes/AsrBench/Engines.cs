using System.Diagnostics;
using SherpaOnnx;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace AsrBench;

/// <param name="LatencyMs">
/// Override for the latency to record. Streaming engines set it to the post-release tail (the work
/// left after the last audio chunk arrives), since the rest overlaps with the user still speaking.
/// </param>
internal sealed record EngineResult(string Text, double? LatencyMs = null, double? TotalComputeMs = null);

internal interface IEngine : IDisposable
{
    EngineResult Transcribe(float[] samples);
}

internal static class Engines
{
    /// <summary>
    /// Engine names:
    ///   whisper-{turbo|small|medium}-{cuda|cpu}[-beam]
    ///   parakeet-{v2|ultra|unified|v3}, cohere-{nano|14}, qwen3, nemotron   (sherpa-onnx; append @cuda to try the CUDA provider)
    /// </summary>
    public static IEngine Create(Options o)
    {
        string name = o.Engine;
        if (name.StartsWith("whisper-", StringComparison.Ordinal))
        {
            string[] p = name.Split('-');
            string file = p[1] switch
            {
                "turbo" => "ggml-large-v3-turbo.bin",
                "small" => "ggml-small.en.bin",
                "medium" => "ggml-medium.en.bin",
                _ => throw new ArgumentException(name),
            };
            return new WhisperEngine(Path.Combine(o.WhisperModelsDir, file), cuda: p[2] == "cuda", beam: p.Length > 3, o.Threads);
        }

        string provider = name.EndsWith("@cuda", StringComparison.Ordinal) ? "cuda" : "cpu";
        string baseName = name.Split('@')[0];
        string Dir(string prefix) => Directory.GetDirectories(o.ModelsDir, prefix + "*").Single();

        return baseName switch
        {
            "parakeet-v2" => SherpaOffline.Transducer(Dir("sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8"), o.Threads, provider),
            "parakeet-ultra" => SherpaOffline.Transducer(Dir("sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8"), o.Threads, provider),
            "parakeet-unified" => SherpaOffline.Transducer(Dir("sherpa-onnx-nemo-parakeet-unified-en-0.6b-int8-non-streaming"), o.Threads, provider),
            "parakeet-v3" => SherpaOffline.Transducer(Dir("sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8"), o.Threads, provider),
            "cohere-nano" => SherpaOffline.Cohere(Dir("sherpa-onnx-cohere-transcribe-2.0-nano-int8"), o.Threads, provider),
            "cohere-14" => SherpaOffline.Cohere(Dir("sherpa-onnx-cohere-transcribe-14-lang-int8"), o.Threads, provider),
            "qwen3" => SherpaOffline.Qwen3(Dir("sherpa-onnx-qwen3-asr-0.6B-int8"), o.Threads, provider),
            "nemotron" => new SherpaStreaming(Dir("sherpa-onnx-nemotron-3.5-asr-streaming-0.6b-1120ms"), o.Threads, provider),
            _ => throw new ArgumentException($"unknown engine {name}"),
        };
    }

    /// <summary>Picks the one file in <paramref name="dir"/> matching a prefix, preferring int8 weights.</summary>
    internal static string Find(string dir, string prefix, string ext = ".onnx")
    {
        // Match anywhere in the name: some archives prefix files (e.g. "cohere-encoder.int8.onnx").
        var files = Directory.GetFiles(dir, "*" + prefix + "*" + ext).Order().ToList();
        return files.FirstOrDefault(f => f.Contains("int8", StringComparison.Ordinal))
            ?? files.FirstOrDefault()
            ?? throw new FileNotFoundException($"{prefix}*{ext} in {dir}");
    }
}

internal sealed class WhisperEngine : IEngine
{
    private readonly WhisperFactory _factory;
    private readonly WhisperProcessor _processor;

    public WhisperEngine(string modelPath, bool cuda, bool beam, int threads)
    {
        RuntimeOptions.RuntimeLibraryOrder = cuda ? [RuntimeLibrary.Cuda] : [RuntimeLibrary.Cpu];
        _factory = WhisperFactory.FromPath(modelPath);
        WhisperProcessorBuilder b = _factory.CreateBuilder().WithLanguage("en").WithThreads(threads)
            .WithPrompt("Okay, so here's what I was thinking."); // Bishop.Flow's new style prompt
        b = beam ? b.WithBeamSearchSamplingStrategy(s => s.WithBeamSize(5)) : b.WithGreedySamplingStrategy();
        _processor = b.Build();
        Console.Error.WriteLine($"Whisper backend: {RuntimeOptions.LoadedLibrary}");
    }

    public EngineResult Transcribe(float[] samples)
    {
        var text = string.Concat(_processor.ProcessAsync(samples).ToBlockingEnumerable().Select(s => s.Text));
        return new EngineResult(text.Trim());
    }

    public void Dispose()
    {
        _processor.Dispose();
        _factory.Dispose();
    }
}

internal sealed class SherpaOffline(OfflineRecognizer recognizer) : IEngine
{
    private static OfflineRecognizerConfig Base(string dir, int threads, string provider)
    {
        var c = new OfflineRecognizerConfig();
        c.FeatConfig.SampleRate = 16000;
        c.FeatConfig.FeatureDim = 80;
        c.ModelConfig.NumThreads = threads;
        c.ModelConfig.Provider = provider;
        c.ModelConfig.Debug = 0;
        string tokens = Path.Combine(dir, "tokens.txt");
        if (File.Exists(tokens))
        {
            c.ModelConfig.Tokens = tokens;
        }

        c.DecodingMethod = "greedy_search";
        return c;
    }

    public static SherpaOffline Transducer(string dir, int threads, string provider)
    {
        var c = Base(dir, threads, provider);
        c.FeatConfig.FeatureDim = 128; // NeMo Parakeet uses 128 mel bins; sherpa reads the true value from model metadata
        c.ModelConfig.Transducer.Encoder = Engines.Find(dir, "encoder");
        c.ModelConfig.Transducer.Decoder = Engines.Find(dir, "decoder");
        c.ModelConfig.Transducer.Joiner = Engines.Find(dir, "joiner");
        c.ModelConfig.ModelType = "nemo_transducer";
        return new SherpaOffline(new OfflineRecognizer(c));
    }

    public static SherpaOffline Cohere(string dir, int threads, string provider)
    {
        var c = Base(dir, threads, provider);
        c.ModelConfig.CohereTranscribe.Encoder = Engines.Find(dir, "encoder");
        c.ModelConfig.CohereTranscribe.Decoder = Engines.Find(dir, "decoder");
        c.ModelConfig.CohereTranscribe.Language = "en";
        c.ModelConfig.CohereTranscribe.UsePunct = 1;
        c.ModelConfig.CohereTranscribe.UseItn = 0; // spelled-out numbers, to match LibriSpeech references
        return new SherpaOffline(new OfflineRecognizer(c));
    }

    public static SherpaOffline Qwen3(string dir, int threads, string provider)
    {
        var c = Base(dir, threads, provider);
        c.ModelConfig.Qwen3Asr.ConvFrontend = Engines.Find(dir, "conv");
        c.ModelConfig.Qwen3Asr.Encoder = Engines.Find(dir, "encoder");
        c.ModelConfig.Qwen3Asr.Decoder = Engines.Find(dir, "decoder");
        c.ModelConfig.Qwen3Asr.Tokenizer = Directory.GetDirectories(dir, "*tokenizer*").FirstOrDefault() ?? dir;
        c.ModelConfig.Qwen3Asr.MaxNewTokens = 256;
        c.ModelConfig.Qwen3Asr.MaxTotalLen = 1024;
        c.ModelConfig.Qwen3Asr.Temperature = 0;
        c.ModelConfig.Qwen3Asr.TopP = 1;
        return new SherpaOffline(new OfflineRecognizer(c));
    }

    public EngineResult Transcribe(float[] samples)
    {
        using OfflineStream stream = recognizer.CreateStream();
        stream.AcceptWaveform(16000, samples);
        recognizer.Decode(stream);
        return new EngineResult(stream.Result.Text.Trim());
    }

    public void Dispose() => recognizer.Dispose();
}

/// <summary>
/// Streaming transducer (Nemotron): fed in 100 ms chunks as a live microphone would deliver them.
/// The recorded latency is only the tail after the last chunk — the rest happens while speaking.
/// </summary>
internal sealed class SherpaStreaming : IEngine
{
    private readonly OnlineRecognizer _recognizer;

    public SherpaStreaming(string dir, int threads, string provider)
    {
        var c = new OnlineRecognizerConfig();
        c.FeatConfig.SampleRate = 16000;
        c.FeatConfig.FeatureDim = 128;
        c.ModelConfig.Transducer.Encoder = Engines.Find(dir, "encoder");
        c.ModelConfig.Transducer.Decoder = Engines.Find(dir, "decoder");
        c.ModelConfig.Transducer.Joiner = Engines.Find(dir, "joiner");
        c.ModelConfig.Tokens = Path.Combine(dir, "tokens.txt");
        c.ModelConfig.NumThreads = threads;
        c.ModelConfig.Provider = provider;
        c.DecodingMethod = "greedy_search";
        c.EnableEndpoint = 0;
        _recognizer = new OnlineRecognizer(c);
    }

    public EngineResult Transcribe(float[] samples)
    {
        using OnlineStream stream = _recognizer.CreateStream();
        const int chunk = 1600; // 100 ms
        var total = Stopwatch.StartNew();
        for (int i = 0; i < samples.Length; i += chunk)
        {
            stream.AcceptWaveform(16000, samples[i..Math.Min(samples.Length, i + chunk)]);
            while (_recognizer.IsReady(stream))
            {
                _recognizer.Decode(stream);
            }
        }

        var tail = Stopwatch.StartNew();
        stream.AcceptWaveform(16000, new float[(int)(16000 * 0.8)]); // tail padding flushes the final chunk
        stream.InputFinished();
        while (_recognizer.IsReady(stream))
        {
            _recognizer.Decode(stream);
        }

        string text = _recognizer.GetResult(stream).Text.Trim();
        return new EngineResult(text, tail.Elapsed.TotalMilliseconds, total.Elapsed.TotalMilliseconds);
    }

    public void Dispose() => _recognizer.Dispose();
}
