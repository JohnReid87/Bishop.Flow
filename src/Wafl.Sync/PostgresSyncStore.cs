using Npgsql;

namespace Wafl.Sync;

/// <summary>
/// <see cref="ISyncStore"/> in Postgres (plain Npgsql; three tables don't need an ORM), from the
/// <c>Wafl</c> connection string. On the box it's a <c>wafl</c> database in the Postgres FotM.IO and
/// bishop.homes share, so the nightly dump backs it up with the rest.
/// </summary>
internal sealed class PostgresSyncStore : ISyncStore, IAsyncDisposable
{
    // Serialises first sign-ins (pg_advisory_xact_lock), so two at once can't both slip under the cap:
    // under READ COMMITTED each would otherwise count the users without seeing the other's insert.
    private const long SignUpLock = 0x5761_666c_5379_6e63; // "WaflSync"

    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _time;

    public PostgresSyncStore(IConfiguration configuration, TimeProvider time)
        : this(configuration.GetConnectionString("Wafl")
            ?? throw new InvalidOperationException("The Wafl connection string (ConnectionStrings__Wafl) isn't set."), time)
    {
    }

    public PostgresSyncStore(string connectionString, TimeProvider time)
    {
        _dataSource = NpgsqlDataSource.Create(connectionString);
        _time = time;
    }

    public async Task EnsureCreatedAsync(CancellationToken cancellationToken) =>
        await ExecuteAsync(
            """
            CREATE TABLE IF NOT EXISTS users (
                id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                github_id bigint NOT NULL UNIQUE,
                github_login text NOT NULL,
                created_at timestamptz NOT NULL,
                last_seen_at timestamptz NOT NULL);
            CREATE TABLE IF NOT EXISTS tokens (
                hash text PRIMARY KEY,
                user_id bigint NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                created_at timestamptz NOT NULL);
            CREATE INDEX IF NOT EXISTS tokens_user_id ON tokens(user_id);
            CREATE TABLE IF NOT EXISTS words (
                user_id bigint PRIMARY KEY REFERENCES users(id) ON DELETE CASCADE,
                document text NOT NULL,
                version bigint NOT NULL);
            """,
            cancellationToken);

    public async Task<bool> IsHealthyAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await ScalarAsync<int?>("SELECT 1", cancellationToken) == 1;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            return false;
        }
    }

    public async Task<long?> SignInAsync(long gitHubId, string login, int cap, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _time.GetUtcNow();
        if (await UpdateLoginAsync(gitHubId, login, now, cancellationToken) is { } existing)
        {
            return existing;
        }

        try
        {
            await using NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(cancellationToken);
            await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (NpgsqlCommand wait = new("SELECT pg_advisory_xact_lock($1)", connection, transaction))
            {
                wait.Parameters.AddWithValue(SignUpLock);
                await wait.ExecuteNonQueryAsync(cancellationToken);
            }

            await using NpgsqlCommand insert = new(
                """
                INSERT INTO users (github_id, github_login, created_at, last_seen_at)
                SELECT $1, $2, $3, $3 WHERE (SELECT count(*) FROM users) < $4
                RETURNING id
                """,
                connection,
                transaction);
            insert.Parameters.AddWithValue(gitHubId);
            insert.Parameters.AddWithValue(login);
            insert.Parameters.AddWithValue(now);
            insert.Parameters.AddWithValue((long)cap);
            object? id = await insert.ExecuteScalarAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return id is long created ? created : null;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // The same person's first sign-in finished in another request meanwhile.
            return await UpdateLoginAsync(gitHubId, login, now, cancellationToken);
        }
    }

    public async Task<bool> AddTokenAsync(long userId, string tokenHash, CancellationToken cancellationToken)
    {
        try
        {
            await ExecuteAsync(
                "INSERT INTO tokens (hash, user_id, created_at) VALUES ($1, $2, $3)",
                cancellationToken, tokenHash, userId, _time.GetUtcNow());
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return false;
        }
    }

    public Task<long?> UserForTokenAsync(string tokenHash, CancellationToken cancellationToken) =>
        ScalarAsync<long?>(
            "UPDATE users SET last_seen_at = $1 WHERE id = (SELECT user_id FROM tokens WHERE hash = $2) RETURNING id",
            cancellationToken, _time.GetUtcNow(), tokenHash);

    public Task RemoveTokenAsync(string tokenHash, CancellationToken cancellationToken) =>
        ExecuteAsync("DELETE FROM tokens WHERE hash = $1", cancellationToken, tokenHash);

    public Task DeleteUserAsync(long userId, CancellationToken cancellationToken) =>
        ExecuteAsync("DELETE FROM users WHERE id = $1", cancellationToken, userId);

    public async Task<StoredWords> GetWordsAsync(long userId, CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = _dataSource.CreateCommand("SELECT document, version FROM words WHERE user_id = $1");
        command.Parameters.AddWithValue(userId);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new StoredWords(reader.GetString(0), reader.GetInt64(1))
            : new StoredWords(null, 0);
    }

    // An UPDATE's WHERE is checked again once it has the row, so of two uploads based on the same
    // version, only one moves it on.
    public Task<long?> PutWordsAsync(long userId, long baseVersion, string document, CancellationToken cancellationToken) =>
        baseVersion == 0
            ? ScalarAsync<long?>(
                "INSERT INTO words (user_id, document, version) VALUES ($1, $2, 1) ON CONFLICT (user_id) DO NOTHING RETURNING version",
                cancellationToken, userId, document)
            : ScalarAsync<long?>(
                "UPDATE words SET document = $1, version = version + 1 WHERE user_id = $2 AND version = $3 RETURNING version",
                cancellationToken, document, userId, baseVersion);

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();

    private Task<long?> UpdateLoginAsync(long gitHubId, string login, DateTimeOffset now, CancellationToken cancellationToken) =>
        ScalarAsync<long?>(
            "UPDATE users SET github_login = $1, last_seen_at = $2 WHERE github_id = $3 RETURNING id",
            cancellationToken, login, now, gitHubId);

    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken, params object[] parameters)
    {
        await using NpgsqlCommand command = Command(sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<T?> ScalarAsync<T>(string sql, CancellationToken cancellationToken, params object[] parameters)
    {
        await using NpgsqlCommand command = Command(sql, parameters);
        object? value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull ? default : (T)value;
    }

    private NpgsqlCommand Command(string sql, object[] parameters)
    {
        NpgsqlCommand command = _dataSource.CreateCommand(sql);
        foreach (object parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter);
        }

        return command;
    }
}
