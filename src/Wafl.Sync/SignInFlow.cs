using System.Collections.Concurrent;

namespace Wafl.Sync;

/// <summary>A sign-in waiting for GitHub: where the app is listening, and the state it gave us.</summary>
internal sealed record PendingSignIn(int Port, string AppState, DateTimeOffset Expires);

/// <summary>A finished sign-in waiting for the app to collect its token.</summary>
internal sealed record IssuedCode(long UserId, string Login, DateTimeOffset Expires);

/// <summary>
/// The short-lived parts of signing in, held in memory: a restart only loses sign-ins in progress.
/// The browser goes app → <c>/signin</c> → GitHub → <c>/signin-github</c> → the app's loopback
/// listener, carrying a one-time code rather than the token itself, so the token never sits in the
/// browser's history; the app then swaps the code for the token at <c>/signin/token</c>.
/// </summary>
internal sealed class SignInFlow(TimeProvider time)
{
    // Enough to finish a sign-in on GitHub, including signing in there first.
    private static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(10);

    // The app collects its code straight after the redirect.
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(2);

    // Bounds the memory a flood of abandoned sign-ins can take, on top of the rate limit.
    private const int MaxOutstanding = 1000;

    private readonly ConcurrentDictionary<string, PendingSignIn> _pending = new();
    private readonly ConcurrentDictionary<string, IssuedCode> _codes = new();

    /// <summary>Starts a sign-in, returning the state to send GitHub, or <c>null</c> when too many are open.</summary>
    public string? Start(int port, string appState)
    {
        Prune(_pending, pending => pending.Expires);
        if (_pending.Count >= MaxOutstanding)
        {
            return null;
        }

        string state = Tokens.New();
        _pending[state] = new PendingSignIn(port, appState, time.GetUtcNow() + PendingLifetime);
        return state;
    }

    /// <summary>The sign-in GitHub's callback belongs to, once only, or <c>null</c> if unknown or expired.</summary>
    public PendingSignIn? Resume(string state) =>
        _pending.TryRemove(state, out PendingSignIn? pending) && pending.Expires > time.GetUtcNow() ? pending : null;

    /// <summary>A one-time code the app swaps for a token for <paramref name="userId"/>.</summary>
    public string IssueCode(long userId, string login)
    {
        Prune(_codes, code => code.Expires);
        string code = Tokens.New();
        _codes[code] = new IssuedCode(userId, login, time.GetUtcNow() + CodeLifetime);
        return code;
    }

    /// <summary>What a code was issued for, once only, or <c>null</c> if unknown or expired.</summary>
    public IssuedCode? Redeem(string code) =>
        _codes.TryRemove(code, out IssuedCode? issued) && issued.Expires > time.GetUtcNow() ? issued : null;

    private void Prune<T>(ConcurrentDictionary<string, T> entries, Func<T, DateTimeOffset> expires)
    {
        DateTimeOffset now = time.GetUtcNow();
        foreach ((string key, T value) in entries)
        {
            if (expires(value) <= now)
            {
                entries.TryRemove(key, out _);
            }
        }
    }
}
