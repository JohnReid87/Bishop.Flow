using Wafl.Sync;

namespace Wafl.Tests.Sync;

/// <summary>An in-memory sync server: one account's words document and version, and what was asked of it.</summary>
internal sealed class FakeSyncApi : ISyncApi
{
    /// <summary>The account's passphrase in these tests.</summary>
    public const string Passphrase = "correct horse battery";

    /// <summary>The cheapest settings an envelope may have, so the tests' key derivations take milliseconds.</summary>
    public static readonly KdfSettings Cheap = new(KdfSettings.MinMemoryKiB, 1, 1);

    private static readonly WordsKey AccountKey = WordsCipher.DeriveKey(Passphrase, new byte[WordsEnvelope.SaltBytes], Cheap);

    /// <summary>What the server holds, as uploaded.</summary>
    public string? Document { get; set; }

    /// <summary>
    /// The account's words, opened with <see cref="Passphrase"/> (or read plain, as 0.5.0 uploaded
    /// them); setting them encrypts them under it, as another PC would have: with the account's salt
    /// when it has encrypted words already.
    /// </summary>
    public SharedWords? Words
    {
        get => WordsUnder(Passphrase);
        set => Document = value is null ? null : WordsCipher.Encrypt(Write(value), CurrentKey()).Write();
    }

    /// <summary>Sets the account's words unencrypted, as Wafl 0.5.0 uploaded them.</summary>
    public SharedWords PlainWords
    {
        set => Document = Write(value);
    }

    /// <summary>The account's words opened with <paramref name="passphrase"/>; throws if it doesn't open them.</summary>
    public SharedWords? WordsUnder(string passphrase)
    {
        if (Document is null)
        {
            return null;
        }

        if (WordsEnvelope.Read(Document) is not { } envelope)
        {
            return WordsDocument.Read(Document);
        }

        WordsKey key = WordsCipher.Unlock(passphrase, envelope) ?? throw new InvalidOperationException("The passphrase doesn't open the account's words.");
        return WordsDocument.Read(WordsCipher.Decrypt(envelope, key)!);
    }

    public long Version { get; set; }

    public int Puts { get; private set; }

    public bool SignedOut { get; private set; }

    public bool Deleted { get; private set; }

    /// <summary>Thrown by every call while set.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Runs before a PUT is checked, to have another PC upload first.</summary>
    public Action? BeforePut { get; set; }

    public Task<SignedInAccount> RedeemCodeAsync(string server, string code, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        return Task.FromResult(new SignedInAccount("token-" + code, "octocat"));
    }

    public Task<RemoteWords> GetWordsAsync(string server, string token, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        return Task.FromResult(new RemoteWords(Document, Version));
    }

    public Task<long?> PutWordsAsync(string server, string token, string document, long baseVersion, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        BeforePut?.Invoke();
        BeforePut = null;
        if (baseVersion != Version)
        {
            return Task.FromResult<long?>(null);
        }

        Puts++;
        Document = document;
        Version++;
        return Task.FromResult<long?>(Version);
    }

    public Task SignOutAsync(string server, string token, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        SignedOut = true;
        return Task.CompletedTask;
    }

    public Task DeleteAccountAsync(string server, string token, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        Deleted = true;
        return Task.CompletedTask;
    }

    private WordsKey CurrentKey() =>
        Document is not null && WordsEnvelope.Read(Document) is { } envelope
            ? WordsCipher.Unlock(Passphrase, envelope) ?? throw new InvalidOperationException("The account's words are under another passphrase.")
            : AccountKey;

    private static string Write(SharedWords words) => WordsDocument.Write(words.Glossary ?? [], words.Replacements ?? []);

    private void ThrowIfFailing()
    {
        if (Failure is not null)
        {
            throw Failure;
        }
    }
}

/// <summary>The app's side: the words saved on this PC, and how often a sync replaced them.</summary>
internal sealed class FakeWordsHost(SharedWords words) : IWordsHost
{
    public SharedWords Words { get; set; } = words;

    public int Applied { get; private set; }

    public Task<SharedWords> CurrentAsync() => Task.FromResult(Words);

    public Task ApplyAsync(SharedWords words)
    {
        Words = words;
        Applied++;
        return Task.CompletedTask;
    }
}

/// <summary>A browser that comes straight back with <see cref="Callback"/>.</summary>
internal sealed class FakeBrowser(SignInCallback callback) : ISignInBrowser
{
    public Task<SignInCallback> SignInAsync(string server, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(callback);
    }
}

internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
