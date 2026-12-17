namespace Wafl.Sync;

/// <summary>An account's words document and its version; version 0 means nothing's been uploaded.</summary>
internal sealed record StoredWords(string? Document, long Version);

/// <summary>
/// Where accounts, their tokens (hashes only) and their words are kept: <see cref="PostgresSyncStore"/>,
/// or an in-memory copy in the tests. Each method is atomic on its own, which is all the version check
/// and the user cap need. Deleting a user deletes the rest; no email address or GitHub token is kept.
/// </summary>
internal interface ISyncStore
{
    /// <summary>Creates the tables if they aren't there.</summary>
    Task EnsureCreatedAsync(CancellationToken cancellationToken);

    /// <summary>Whether the store answers, for <c>/health</c>.</summary>
    Task<bool> IsHealthyAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The account for a GitHub user, created on their first sign-in unless there are already
    /// <paramref name="cap"/> accounts (then <c>null</c>). Their login is updated, since it can change.
    /// </summary>
    Task<long?> SignInAsync(long gitHubId, string login, int cap, CancellationToken cancellationToken);

    /// <summary>Stores a new token for the user, by its hash; <c>false</c> if the user no longer exists.</summary>
    Task<bool> AddTokenAsync(long userId, string tokenHash, CancellationToken cancellationToken);

    /// <summary>The user a token belongs to (marking them seen), or <c>null</c> if it's unknown or revoked.</summary>
    Task<long?> UserForTokenAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>Forgets a token; it no longer signs anyone in.</summary>
    Task RemoveTokenAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>Deletes the user, their tokens and their words.</summary>
    Task DeleteUserAsync(long userId, CancellationToken cancellationToken);

    /// <summary>The user's words and version, or version 0 and no document when nothing's been uploaded.</summary>
    Task<StoredWords> GetWordsAsync(long userId, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the user's words if they're still at <paramref name="baseVersion"/>, returning the new
    /// version, or <c>null</c> if another upload got there first.
    /// </summary>
    Task<long?> PutWordsAsync(long userId, long baseVersion, string document, CancellationToken cancellationToken);
}
