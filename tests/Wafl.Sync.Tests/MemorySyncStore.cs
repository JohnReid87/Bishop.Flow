namespace Wafl.Sync.Tests;

/// <summary>
/// <see cref="ISyncStore"/> in memory, under one lock, for hosting the server in tests without a
/// database. <see cref="SyncStoreContract"/> holds it to the same behaviour as the Postgres store.
/// </summary>
internal sealed class MemorySyncStore : ISyncStore
{
    private readonly Lock _lock = new();
    private readonly Dictionary<long, (long GitHubId, string Login)> _users = [];
    private readonly Dictionary<string, long> _tokens = [];
    private readonly Dictionary<long, StoredWords> _words = [];
    private long _nextId = 1;

    public Task EnsureCreatedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<bool> IsHealthyAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<long?> SignInAsync(long gitHubId, string login, int cap, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            foreach ((long id, (long existing, _)) in _users)
            {
                if (existing == gitHubId)
                {
                    _users[id] = (gitHubId, login);
                    return Task.FromResult<long?>(id);
                }
            }

            if (_users.Count >= cap)
            {
                return Task.FromResult<long?>(null);
            }

            long created = _nextId++;
            _users[created] = (gitHubId, login);
            return Task.FromResult<long?>(created);
        }
    }

    public Task<bool> AddTokenAsync(long userId, string tokenHash, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_users.ContainsKey(userId))
            {
                return Task.FromResult(false);
            }

            _tokens[tokenHash] = userId;
            return Task.FromResult(true);
        }
    }

    public Task<long?> UserForTokenAsync(string tokenHash, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(_tokens.TryGetValue(tokenHash, out long userId) ? userId : (long?)null);
        }
    }

    public Task RemoveTokenAsync(string tokenHash, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _tokens.Remove(tokenHash);
            return Task.CompletedTask;
        }
    }

    public Task DeleteUserAsync(long userId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _users.Remove(userId);
            _words.Remove(userId);
            foreach (string hash in _tokens.Where(token => token.Value == userId).Select(token => token.Key).ToList())
            {
                _tokens.Remove(hash);
            }

            return Task.CompletedTask;
        }
    }

    public Task<StoredWords> GetWordsAsync(long userId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(_words.GetValueOrDefault(userId, new StoredWords(null, 0)));
        }
    }

    public Task<long?> PutWordsAsync(long userId, long baseVersion, string document, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            long current = _words.GetValueOrDefault(userId, new StoredWords(null, 0)).Version;
            if (current != baseVersion)
            {
                return Task.FromResult<long?>(null);
            }

            _words[userId] = new StoredWords(document, current + 1);
            return Task.FromResult<long?>(current + 1);
        }
    }
}
