using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wafl.Words;

/// <summary>
/// How a passphrase becomes a key: Argon2id with this much memory, this many passes and lanes. The
/// bounds keep a key derivation (on either side) from being turned into a way to exhaust a PC's memory
/// or time: an envelope outside them isn't one.
/// </summary>
public sealed record KdfSettings(int MemoryKiB, int Iterations, int Parallelism)
{
    /// <summary>
    /// What new passphrases use. Measured Dec 2026 with Konscious (managed code, slower than native):
    /// 128 MiB and 3 passes took 0.95 s on a Ryzen 7 5800X3D (64 MiB took 0.44 s). It runs once per PC,
    /// so it can afford to be slow; memory is what makes guessing on GPUs expensive.
    /// </summary>
    public static readonly KdfSettings Default = new(128 * 1024, 3, 1);

    public const int MinMemoryKiB = 8 * 1024;
    public const int MaxMemoryKiB = 512 * 1024;
    public const int MaxIterations = 10;
    public const int MaxParallelism = 8;

    public bool InBounds =>
        MemoryKiB is >= MinMemoryKiB and <= MaxMemoryKiB
        && Iterations is >= 1 and <= MaxIterations
        && Parallelism is >= 1 and <= MaxParallelism;
}

/// <summary>
/// The synced words as they leave the PC: the words document encrypted with AES-256-GCM under a key
/// derived from the account's passphrase (see <see cref="WordsCipher"/>). Everything is in the clear
/// except <see cref="Ciphertext"/>: the settings and salt are needed to derive the key again on another
/// PC, and they're bound to the ciphertext as associated data, so they can't be swapped. Binary fields
/// are base64. The server checks only this shape (<see cref="Read"/>); it can't read the words.
/// </summary>
/// <param name="Ciphertext">The encrypted document followed by GCM's 16-byte tag.</param>
public sealed record WordsEnvelope(
    [property: JsonPropertyName("v")] int V,
    [property: JsonPropertyName("kdf")] string Kdf,
    [property: JsonPropertyName("memoryKiB")] int MemoryKiB,
    [property: JsonPropertyName("iterations")] int Iterations,
    [property: JsonPropertyName("parallelism")] int Parallelism,
    [property: JsonPropertyName("salt")] string Salt,
    [property: JsonPropertyName("nonce")] string Nonce,
    [property: JsonPropertyName("ciphertext")] string Ciphertext)
{
    public const int CurrentVersion = 1;
    public const string Argon2id = "argon2id";
    public const int SaltBytes = 16;
    public const int NonceBytes = 12;
    public const int TagBytes = 16;

    /// <summary>
    /// The largest envelope the sync server accepts, in bytes: a <see cref="WordsDocument.MaxBytes"/>
    /// document grows by a third in base64, plus the tag and the other fields.
    /// </summary>
    public const int MaxBytes = 384 * 1024;

    // The most ciphertext a WordsDocument.MaxBytes document makes.
    private const int MaxCiphertextBytes = WordsDocument.MaxBytes + TagBytes;

    public KdfSettings Settings => new(MemoryKiB, Iterations, Parallelism);

    /// <summary>The envelope's JSON, as uploaded.</summary>
    public string Write() => JsonSerializer.Serialize(this);

    /// <summary>
    /// The envelope in <paramref name="json"/>, or <c>null</c> if it isn't one: the right version and
    /// KDF, settings within bounds, a 16-byte salt, a 12-byte nonce, and ciphertext no bigger than the
    /// largest document makes. A plain words document isn't one.
    /// </summary>
    public static WordsEnvelope? Read(string json)
    {
        WordsEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<WordsEnvelope>(json);
        }
        catch (JsonException)
        {
            return null;
        }

        return envelope is { V: CurrentVersion, Kdf: Argon2id, Salt: not null, Nonce: not null, Ciphertext: not null }
            && envelope.Settings.InBounds
            && DecodedLength(envelope.Salt) == SaltBytes
            && DecodedLength(envelope.Nonce) == NonceBytes
            && DecodedLength(envelope.Ciphertext) is >= TagBytes and <= MaxCiphertextBytes
            ? envelope
            : null;
    }

    private static int DecodedLength(string base64)
    {
        // Checked by length first, so a huge field isn't decoded only to be refused.
        if (base64.Length > (MaxCiphertextBytes + 2) / 3 * 4)
        {
            return -1;
        }

        try
        {
            return Convert.FromBase64String(base64).Length;
        }
        catch (FormatException)
        {
            return -1;
        }
    }
}
