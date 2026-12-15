using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text.Json;
using SherpaOnnx;

namespace Wafl.Transcription;

/// <summary>A word of a transcript as the model wrote it, and how sure the model was of it (0–1).</summary>
internal sealed record ScoredWord(string Text, double Confidence);

/// <summary>
/// Turns sherpa-onnx's per-token log-probabilities into per-word confidence: a word is only as certain
/// as its least certain word piece. Punctuation pieces are left out, because the model is often unsure
/// whether a full stop belongs and that says nothing about the word (Dec 2026, 152 real clips: 291
/// words under 70% counting them, 158 without).
/// </summary>
internal static class WordConfidence
{
    /// <summary>
    /// Reads the words and their confidence from sherpa-onnx's result JSON (its <c>tokens</c> and
    /// <c>ys_log_probs</c>); empty when the JSON has no tokens or the two don't line up.
    /// </summary>
    public static IReadOnlyList<ScoredWord> FromResultJson(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (!root.TryGetProperty("tokens", out JsonElement tokens)
            || !root.TryGetProperty("ys_log_probs", out JsonElement logProbs))
        {
            return [];
        }

        return Group(
            [.. tokens.EnumerateArray().Select(t => t.GetString() ?? "")],
            [.. logProbs.EnumerateArray().Select(p => p.GetDouble())]);
    }

    /// <summary>
    /// Groups word pieces into words (a piece starting with a space begins a new word) and scores each
    /// by its least certain letter-or-digit piece. A word made only of punctuation is dropped.
    /// </summary>
    public static IReadOnlyList<ScoredWord> Group(IReadOnlyList<string> tokens, IReadOnlyList<double> logProbs)
    {
        if (tokens.Count != logProbs.Count)
        {
            return [];
        }

        var words = new List<ScoredWord>();
        string current = "";
        double lowest = 0;
        bool scored = false;

        void Flush()
        {
            string text = current.Trim();
            if (text.Length > 0 && scored)
            {
                words.Add(new ScoredWord(text, Math.Exp(lowest)));
            }

            current = "";
            lowest = 0;
            scored = false;
        }

        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].StartsWith(' '))
            {
                Flush();
            }

            current += tokens[i];
            if (tokens[i].Any(char.IsLetterOrDigit))
            {
                lowest = Math.Min(lowest, logProbs[i]);
                scored = true;
            }
        }

        Flush();
        return words;
    }
}

/// <summary>
/// The full result of a decoded stream as sherpa-onnx's JSON, which (unlike the C# wrapper's
/// <see cref="OfflineRecognizerResult"/>) carries the per-token log-probabilities.
/// </summary>
[ExcludeFromCodeCoverage]
internal static class SherpaResultJson
{
    // Resolved to the GPU build's library when the GPU runtime is active (see GpuRuntime.Activate), so
    // it is always the same native library as the recognizer that made the stream.
    private const string Library = "sherpa-onnx-c-api";

    /// <summary>The decoded <paramref name="stream"/>'s result as JSON.</summary>
    public static string Read(OfflineStream stream)
    {
        IntPtr json = SherpaOnnxGetOfflineStreamResultAsJson(stream.Handle);
        try
        {
            return Marshal.PtrToStringUTF8(json) ?? "{}";
        }
        finally
        {
            SherpaOnnxDestroyOfflineStreamResultJson(json);
        }
    }

    [DllImport(Library)]
    private static extern IntPtr SherpaOnnxGetOfflineStreamResultAsJson(IntPtr stream);

    [DllImport(Library)]
    private static extern void SherpaOnnxDestroyOfflineStreamResultJson(IntPtr json);
}
