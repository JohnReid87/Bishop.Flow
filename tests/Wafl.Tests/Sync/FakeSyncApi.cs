using Wafl.Sync;

namespace Wafl.Tests.Sync;

/// <summary>An in-memory sync server: one account's words and version, and what was asked of it.</summary>
internal sealed class FakeSyncApi : ISyncApi
{
    public SharedWords? Words { get; set; }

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
        return Task.FromResult(new RemoteWords(Words, Version));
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
        Words = WordsDocument.Read(document);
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
