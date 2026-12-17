using Npgsql;

namespace Wafl.Sync.Tests;

/// <summary>
/// What every <see cref="ISyncStore"/> must do, run against <see cref="MemorySyncStore"/> always and
/// against <see cref="PostgresSyncStore"/> when <c>WAFL_SYNC_TEST_POSTGRES</c> holds a connection string.
/// </summary>
public abstract class SyncStoreContract : IAsyncDisposable
{
    private ISyncStore? _store;

    private protected abstract Task<ISyncStore> CreateAsync();

    public virtual ValueTask DisposeAsync() => _store is IAsyncDisposable disposable ? disposable.DisposeAsync() : ValueTask.CompletedTask;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<ISyncStore> StoreAsync() => _store ??= await CreateAsync();

    [Fact]
    public async Task IsHealthy()
    {
        ISyncStore store = await StoreAsync();

        (await store.IsHealthyAsync(Ct)).Should().BeTrue();
    }

    [Fact]
    public async Task SigningIn_CreatesAnAccountOnce()
    {
        ISyncStore store = await StoreAsync();

        long? first = await store.SignInAsync(42, "octocat", 10, Ct);
        long? again = await store.SignInAsync(42, "renamed", 10, Ct);
        long? other = await store.SignInAsync(43, "someone", 10, Ct);

        first.Should().NotBeNull();
        again.Should().Be(first);
        other.Should().NotBeNull().And.NotBe(first);
    }

    [Fact]
    public async Task PastTheCap_NewAccountsAreRefused_ButExistingOnesSignIn()
    {
        ISyncStore store = await StoreAsync();
        long? first = await store.SignInAsync(1, "a", 1, Ct);

        (await store.SignInAsync(2, "b", 1, Ct)).Should().BeNull();
        (await store.SignInAsync(1, "a", 1, Ct)).Should().Be(first);
    }

    [Fact]
    public async Task SignUpsAtOnce_StopAtTheCap()
    {
        ISyncStore store = await StoreAsync();

        long?[] ids = await Task.WhenAll(Enumerable.Range(1, 12).Select(id => store.SignInAsync(id, $"user{id}", 3, Ct)));

        ids.Count(id => id is not null).Should().Be(3);
    }

    [Fact]
    public async Task OnePersonsSignInsAtOnce_ShareAnAccount()
    {
        ISyncStore store = await StoreAsync();

        long?[] ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => store.SignInAsync(7, "same", 10, Ct)));

        ids.Should().AllSatisfy(id => id.Should().NotBeNull().And.Be(ids[0]));
    }

    [Fact]
    public async Task ATokenSignsInItsUser_UntilItsRemoved()
    {
        ISyncStore store = await StoreAsync();
        long user = (await store.SignInAsync(1, "a", 10, Ct))!.Value;

        (await store.AddTokenAsync(user, "hash", Ct)).Should().BeTrue();
        (await store.UserForTokenAsync("hash", Ct)).Should().Be(user);
        (await store.UserForTokenAsync("other", Ct)).Should().BeNull();

        await store.RemoveTokenAsync("hash", Ct);
        (await store.UserForTokenAsync("hash", Ct)).Should().BeNull();
    }

    [Fact]
    public async Task ATokenForAMissingUser_IsntAdded()
    {
        ISyncStore store = await StoreAsync();

        (await store.AddTokenAsync(999_999, "hash", Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task Words_MoveOnOneVersionAtATime()
    {
        ISyncStore store = await StoreAsync();
        long user = (await store.SignInAsync(1, "a", 10, Ct))!.Value;

        (await store.GetWordsAsync(user, Ct)).Should().Be(new StoredWords(null, 0));
        (await store.PutWordsAsync(user, 0, "one", Ct)).Should().Be(1);
        (await store.PutWordsAsync(user, 0, "stale", Ct)).Should().BeNull();
        (await store.PutWordsAsync(user, 1, "two", Ct)).Should().Be(2);
        (await store.PutWordsAsync(user, 1, "stale", Ct)).Should().BeNull();
        (await store.PutWordsAsync(user, 5, "ahead", Ct)).Should().BeNull();
        (await store.GetWordsAsync(user, Ct)).Should().Be(new StoredWords("two", 2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task UploadsAtOnce_OnTheSameVersion_OnlyOneWins(int baseVersion)
    {
        ISyncStore store = await StoreAsync();
        long user = (await store.SignInAsync(1, "a", 10, Ct))!.Value;
        if (baseVersion == 1)
        {
            await store.PutWordsAsync(user, 0, "first", Ct);
        }

        long?[] versions = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => store.PutWordsAsync(user, baseVersion, $"doc{i}", Ct)));

        versions.Count(version => version is not null).Should().Be(1);
        (await store.GetWordsAsync(user, Ct)).Version.Should().Be(baseVersion + 1);
    }

    [Fact]
    public async Task DeletingAUser_TakesTheirTokensAndWords_AndFreesTheirPlace()
    {
        ISyncStore store = await StoreAsync();
        long user = (await store.SignInAsync(1, "a", 1, Ct))!.Value;
        await store.AddTokenAsync(user, "hash", Ct);
        await store.PutWordsAsync(user, 0, "words", Ct);

        await store.DeleteUserAsync(user, Ct);

        (await store.UserForTokenAsync("hash", Ct)).Should().BeNull();
        (await store.GetWordsAsync(user, Ct)).Should().Be(new StoredWords(null, 0));
        long? again = await store.SignInAsync(1, "a", 1, Ct);
        again.Should().NotBeNull().And.NotBe(user);
        (await store.GetWordsAsync(again!.Value, Ct)).Version.Should().Be(0);
    }
}

public sealed class MemorySyncStoreTests : SyncStoreContract
{
    private protected override Task<ISyncStore> CreateAsync() => Task.FromResult<ISyncStore>(new MemorySyncStore());
}

/// <summary>
/// The contract against a real Postgres, skipped unless <c>WAFL_SYNC_TEST_POSTGRES</c> is set. Each
/// test class instance works in a schema of its own, dropped afterwards, so it can share a database.
/// </summary>
public sealed class PostgresSyncStoreTests : SyncStoreContract
{
    private const string Variable = "WAFL_SYNC_TEST_POSTGRES";

    private readonly string _schema = $"wafl_test_{Guid.NewGuid():N}";
    private string? _connectionString;

    private protected override async Task<ISyncStore> CreateAsync()
    {
        _connectionString = Environment.GetEnvironmentVariable(Variable);
        Assert.SkipWhen(string.IsNullOrEmpty(_connectionString), $"Set {Variable} to a Postgres connection string to run these.");

        await using (var connection = new NpgsqlConnection(_connectionString))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var create = new NpgsqlCommand($"CREATE SCHEMA {_schema}", connection);
            await create.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var store = new PostgresSyncStore(
            new NpgsqlConnectionStringBuilder(_connectionString) { SearchPath = _schema }.ConnectionString,
            TimeProvider.System);
        await store.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        return store;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (string.IsNullOrEmpty(_connectionString))
        {
            return;
        }

        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP SCHEMA IF EXISTS {_schema} CASCADE", connection);
        await drop.ExecuteNonQueryAsync();
    }
}
