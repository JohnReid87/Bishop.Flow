namespace Bishop.Flow.Transcription;

/// <summary>One file of a <see cref="ParakeetModel"/>, with its exact size and (for large files) SHA-256.</summary>
/// <param name="Sha256">
/// Lower-case hex SHA-256 the download is verified against, or <c>null</c> for small text files that
/// Hugging Face stores without an LFS hash (those are still checked against <paramref name="SizeBytes"/>).
/// </param>
internal sealed record ParakeetModelFile(string Name, long SizeBytes, string? Sha256);

/// <summary>
/// An NVIDIA Parakeet (NeMo TDT transducer) speech model run through sherpa-onnx, on the CPU or on an
/// NVIDIA GPU. The ONNX export is downloaded file by file from a Hugging Face repository pinned to an
/// exact revision, so a later upload to that repository can never change what an install downloads.
/// </summary>
/// <remarks>
/// Both entries are the same model, Parakeet Unified 0.6B, exported two ways. The CPU entry is the
/// int8 export (~0.4 s for a short clip on 8 threads, ~3.8 s for a minute of speech). The GPU entry is
/// the full-precision export, since an int8 model gets no speed-up from CUDA: on an RTX 4080 it takes
/// ~0.14 s for a short clip and ~0.6 s for a minute of speech, at the same accuracy. Benchmarked in
/// <c>spikes/AsrBench/FINDINGS.md</c> on the <c>spike/asr-models</c> branch.
/// </remarks>
/// <param name="Id">The id persisted in <c>settings.json</c>.</param>
/// <param name="DisplayName">Human-readable label for the settings dropdown.</param>
/// <param name="UsesGpu">Whether the model runs on CUDA (see <see cref="GpuRuntime"/>) rather than the CPU.</param>
internal sealed record ParakeetModel(
    string Id,
    string DisplayName,
    bool UsesGpu,
    string Repository,
    string Revision,
    string DirectoryName,
    string Encoder,
    string Decoder,
    string Joiner,
    IReadOnlyList<ParakeetModelFile> Files)
{
    /// <summary>The token table every export of the model shares.</summary>
    public const string Tokens = "tokens.txt";

    /// <summary>
    /// Parakeet Unified 0.6B, int8, on the CPU: works on any machine. NVIDIA Open Model License.
    /// </summary>
    public static readonly ParakeetModel Cpu = new(
        "parakeet-unified",
        "Parakeet Unified — CPU",
        UsesGpu: false,
        "csukuangfj2/sherpa-onnx-nemo-parakeet-unified-en-0.6b-int8-non-streaming",
        "8c3a10fb13408c7a7054f6898958bf1c64a8d6c7",
        "parakeet-unified-en-0.6b-int8",
        "encoder.int8.onnx",
        "decoder.int8.onnx",
        "joiner.int8.onnx",
        [
            new("encoder.int8.onnx", 654_040_552, "6716910b7a0833997fec7a410494c995d70124001a0e9b66d6370d6aced577e0"),
            new("decoder.int8.onnx", 7_257_753, "a5e223392c90e75f8144cdb5eb95af7625db389e39edef2bd1a9c872b3298fe6"),
            new("joiner.int8.onnx", 1_735_860, "869f43f7d24595c55581ad3bf249a935fb8a71389fbdaa7504b9f46f93140f8a"),
            new(Tokens, 8_952, null),
        ]);

    /// <summary>
    /// Parakeet Unified 0.6B, full precision, on an NVIDIA GPU. The encoder's weights sit in a separate
    /// <c>encoder.weights</c> file, which ONNX Runtime loads from beside <c>encoder.onnx</c>.
    /// </summary>
    public static readonly ParakeetModel Gpu = new(
        "parakeet-unified-gpu",
        "Parakeet Unified — NVIDIA GPU",
        UsesGpu: true,
        "csukuangfj2/sherpa-onnx-nemo-parakeet-unified-en-0.6b-non-streaming",
        "e69c9fb5322532e9995b116b6f1e4b34ab0c4b13",
        "parakeet-unified-en-0.6b-fp32",
        "encoder.onnx",
        "decoder.onnx",
        "joiner.onnx",
        [
            new("encoder.onnx", 41_900_099, "b96ad329f7190b672655c7c5020e191098705d4a736508012b89ad8ef820315a"),
            new("encoder.weights", 2_437_091_328, "c054b2932ee13aa39ed84982a399822f3193311fb6fd8e1e204566722614bd87"),
            new("decoder.onnx", 28_883_664, "41136a36f1673de81e1b5182f2aad09791815ec6cc9861ebaf2c56b1a374474f"),
            new("joiner.onnx", 6_894_757, "680ddf13ab1f8a75b8d9f831980124b826dbbf4640f92cdfd30b72d4d2e811a4"),
            new(Tokens, 8_952, null),
        ]);

    /// <summary>Total download size across every file.</summary>
    public long SizeBytes => Files.Sum(f => f.SizeBytes);

    /// <summary>The pinned download URL for one of this model's files.</summary>
    public Uri UrlFor(ParakeetModelFile file) =>
        new($"https://huggingface.co/{Repository}/resolve/{Revision}/{file.Name}");
}
