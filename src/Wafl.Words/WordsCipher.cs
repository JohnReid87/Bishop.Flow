using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace Wafl.Words;

/// <summary>
/// A key derived from the account's passphrase, with the salt and settings it was derived with. An
/// envelope made with a different salt or settings was made under another passphrase (it was changed on
/// another PC), so this key can't open it.
/// </summary>
public sealed record WordsKey(byte[] Key, byte[] Salt, KdfSettings Settings)
{
    /// <summary>Whether <paramref name="envelope"/> was made with this key's salt and settings.</summary>
    public bool Fits(WordsEnvelope envelope) =>
        envelope.Settings == Settings && envelope.Salt == Convert.ToBase64String(Salt);

    public bool Equals(WordsKey? other) =>
        other is not null && Key.AsSpan().SequenceEqual(other.Key) && Salt.AsSpan().SequenceEqual(other.Salt) && Settings == other.Settings;

    public override int GetHashCode() => HashCode.Combine(Convert.ToBase64String(Salt), Settings);
}

/// <summary>
/// Encrypts the synced words on the PC, so the server only ever holds ciphertext. The key is derived
/// from the passphrase with Argon2id (memory-hard, so guessing passphrases against a stolen database is
/// slow even on GPUs) and a random per-account salt; each upload is AES-256-GCM with a new random nonce,
/// the envelope's settings and salt bound in as associated data. A wrong passphrase shows up as a
/// ciphertext that won't open: there's nothing else to check it against.
/// </summary>
public static class WordsCipher
{
    /// <summary>The shortest passphrase accepted, after trimming.</summary>
    public const int MinPassphraseLength = 12;

    private const int KeyBytes = 32;

    /// <summary>A key for a newly chosen passphrase, with a new random salt. Takes about a second at the default settings.</summary>
    public static WordsKey NewKey(string passphrase, KdfSettings settings) =>
        DeriveKey(passphrase, RandomNumberGenerator.GetBytes(WordsEnvelope.SaltBytes), settings);

    /// <summary>The key <paramref name="passphrase"/> makes with <paramref name="salt"/> and <paramref name="settings"/>.</summary>
    public static WordsKey DeriveKey(string passphrase, byte[] salt, KdfSettings settings)
    {
        if (!settings.InBounds)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), settings, "Key derivation settings out of bounds.");
        }

        using var argon = new Argon2id(Encoding.UTF8.GetBytes(Prepare(passphrase)))
        {
            Salt = salt,
            MemorySize = settings.MemoryKiB,
            Iterations = settings.Iterations,
            DegreeOfParallelism = settings.Parallelism,
        };
        return new WordsKey(argon.GetBytes(KeyBytes), salt, settings);
    }

    /// <summary>
    /// The key <paramref name="passphrase"/> makes for <paramref name="envelope"/>, or <c>null</c> when
    /// it doesn't open it (the wrong passphrase).
    /// </summary>
    public static WordsKey? Unlock(string passphrase, WordsEnvelope envelope)
    {
        WordsKey key = DeriveKey(passphrase, Convert.FromBase64String(envelope.Salt), envelope.Settings);
        return Decrypt(envelope, key) is null ? null : key;
    }

    /// <summary>The passphrase as it's turned into a key: trimmed, and in one Unicode form, so the same typing gives the same key on every PC.</summary>
    public static string Prepare(string passphrase) => passphrase.Trim().Normalize(NormalizationForm.FormC);

    /// <summary><paramref name="document"/> encrypted under <paramref name="key"/>, with a new nonce.</summary>
    public static WordsEnvelope Encrypt(string document, WordsKey key)
    {
        byte[] plain = Encoding.UTF8.GetBytes(document);
        byte[] nonce = RandomNumberGenerator.GetBytes(WordsEnvelope.NonceBytes);
        byte[] sealedBytes = new byte[plain.Length + WordsEnvelope.TagBytes];
        string salt = Convert.ToBase64String(key.Salt);
        using (var gcm = new AesGcm(key.Key, WordsEnvelope.TagBytes))
        {
            gcm.Encrypt(
                nonce,
                plain,
                sealedBytes.AsSpan(0, plain.Length),
                sealedBytes.AsSpan(plain.Length),
                AssociatedData(key.Settings, salt));
        }

        return new WordsEnvelope(
            WordsEnvelope.CurrentVersion,
            WordsEnvelope.Argon2id,
            key.Settings.MemoryKiB,
            key.Settings.Iterations,
            key.Settings.Parallelism,
            salt,
            Convert.ToBase64String(nonce),
            Convert.ToBase64String(sealedBytes));
    }

    /// <summary>
    /// The document in <paramref name="envelope"/>, or <c>null</c> when <paramref name="key"/> doesn't
    /// open it: made under another passphrase, or altered.
    /// </summary>
    public static string? Decrypt(WordsEnvelope envelope, WordsKey key)
    {
        if (!key.Fits(envelope))
        {
            return null;
        }

        byte[] sealedBytes = Convert.FromBase64String(envelope.Ciphertext);
        int length = sealedBytes.Length - WordsEnvelope.TagBytes;
        if (length < 0)
        {
            return null;
        }

        byte[] plain = new byte[length];
        try
        {
            using var gcm = new AesGcm(key.Key, WordsEnvelope.TagBytes);
            gcm.Decrypt(
                Convert.FromBase64String(envelope.Nonce),
                sealedBytes.AsSpan(0, length),
                sealedBytes.AsSpan(length),
                plain,
                AssociatedData(envelope.Settings, envelope.Salt));
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }

        return Encoding.UTF8.GetString(plain);
    }

    // What the ciphertext is bound to, besides the key: the envelope's version and how its key was made.
    private static byte[] AssociatedData(KdfSettings settings, string salt) =>
        Encoding.UTF8.GetBytes(string.Create(
            CultureInfo.InvariantCulture,
            $"wafl-words/v{WordsEnvelope.CurrentVersion}/{WordsEnvelope.Argon2id}/{settings.MemoryKiB}/{settings.Iterations}/{settings.Parallelism}/{salt}"));
}
