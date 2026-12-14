namespace Bishop.Flow.Transcription;

/// <summary>One file of a <see cref="ParakeetModel"/>, with its exact size and (for large files) SHA-256.</summary>
/// <param name="Sha256">
/// Lower-case hex SHA-256 the download is verified against, or <c>null</c> for small text files that
/// Hugging Face stores without an LFS hash (those are still checked against <paramref name="SizeBytes"/>).
/// </param>
internal sealed record ParakeetModelFile(string Name, long SizeBytes, string? Sha256);

/// <summary>
/// An NVIDIA Parakeet (NeMo TDT transducer) speech model, run on the CPU through sherpa-onnx. The int8
/// ONNX export is downloaded file by file from a Hugging Face repository pinned to an exact revision,
/// so a later upload to that repository can never change what an install downloads.
/// </summary>
/// <remarks>
/// Benchmarked against Whisper in the Dec 2026 spike (<c>spikes/AsrBench/FINDINGS.md</c> on the
/// <c>spike/asr-models</c> branch): on 8 CPU threads Parakeet transcribes a clip in ~0.4 s at ~3%
/// WER, against Whisper Small's ~2.4 s at ~6.7% — and it beats Whisper large-v3-turbo on a GPU for
/// accuracy.
/// </remarks>
internal sealed record ParakeetModel(
    string Id,
    string DisplayName,
    string Repository,
    string Revision,
    string DirectoryName,
    IReadOnlyList<ParakeetModelFile> Files) : ISpeechModel
{
    /// <summary>
    /// Parakeet Unified 0.6B — the default. The best Parakeet on fast and noisy speech in the spike.
    /// NVIDIA Open Model License.
    /// </summary>
    public static readonly ParakeetModel Unified = new(
        "parakeet-unified",
        "Parakeet Unified — recommended",
        "csukuangfj2/sherpa-onnx-nemo-parakeet-unified-en-0.6b-int8-non-streaming",
        "8c3a10fb13408c7a7054f6898958bf1c64a8d6c7",
        "parakeet-unified-en-0.6b-int8",
        [
            new("encoder.int8.onnx", 654_040_552, "6716910b7a0833997fec7a410494c995d70124001a0e9b66d6370d6aced577e0"),
            new("decoder.int8.onnx", 7_257_753, "a5e223392c90e75f8144cdb5eb95af7625db389e39edef2bd1a9c872b3298fe6"),
            new("joiner.int8.onnx", 1_735_860, "869f43f7d24595c55581ad3bf249a935fb8a71389fbdaa7504b9f46f93140f8a"),
            new("tokens.txt", 8_952, null),
        ]);

    /// <summary>
    /// Parakeet TDT 0.6B v2 — slightly better than Unified on clean speech, with more reliable
    /// end-of-sentence punctuation. CC-BY-4.0.
    /// </summary>
    public static readonly ParakeetModel V2 = new(
        "parakeet-v2",
        "Parakeet v2",
        "csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8",
        "84b478d541cdbf0c296a7ab5f1e20a6f8f998114",
        "parakeet-tdt-0.6b-v2-int8",
        [
            new("encoder.int8.onnx", 652_282_309, "92a10bd9c23936ea0566c29f963bc57c2a5df4261b6a8921c39abea66557ca8b"),
            new("decoder.int8.onnx", 7_257_753, "4d097bae3bac5c96018d5293ba39f1b657296102b142affda40378f38b020f41"),
            new("joiner.int8.onnx", 1_739_080, "77a29f3e5ac7d37074e0af465391b80f314015d5b97f0f90c6c7767f1d56f428"),
            new("tokens.txt", 9_384, null),
        ]);

    /// <summary>All offered Parakeet models, recommended first.</summary>
    public static IReadOnlyList<ParakeetModel> All { get; } = [Unified, V2];

    /// <summary>Total download size across every file.</summary>
    public long SizeBytes => Files.Sum(f => f.SizeBytes);

    /// <summary>The pinned download URL for one of this model's files.</summary>
    public Uri UrlFor(ParakeetModelFile file) =>
        new($"https://huggingface.co/{Repository}/resolve/{Revision}/{file.Name}");
}
