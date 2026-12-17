using System.IO;
using System.Security.Cryptography;
using Wafl.Sync;

namespace Wafl.Tests.Sync;

public class SyncStateStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void NoFile_IsSignedOut() => Store().Load().Should().BeNull();

    [Fact]
    public void SaveThenLoad_RoundTrips_WithTheTokenNotInPlainText()
    {
        var state = new SyncState("https://sync.example", "secret-token", "octocat", 4, true, new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));
        SyncStateStore store = Store();

        store.Save(state);

        store.Load().Should().Be(state);
        File.ReadAllText(store.FilePath).Should().NotContain("secret-token");
    }

    [Fact]
    public void TheWordsKey_RoundTrips_NotInPlainText()
    {
        var key = new WordsKey(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray(), new byte[16], new KdfSettings(131072, 3, 1));
        var state = new SyncState("https://sync.example", "t", "octocat", 4, false, null, key);
        SyncStateStore store = Store();

        store.Save(state);

        store.Load().Should().Be(state);
        File.ReadAllText(store.FilePath).Should().NotContain(Convert.ToBase64String(key.Key));
    }

    [Fact]
    public void AFileFrom050_WithNoKey_LoadsSignedInWithoutOne()
    {
        Directory.CreateDirectory(_root);
        SyncStateStore store = Store();
        File.WriteAllText(store.FilePath, $$"""{"Server":"https://s","Login":"o","ProtectedToken":"{{Convert.ToBase64String([.. "t"u8.ToArray().Reverse()])}}","Version":3,"Dirty":false}""");

        store.Load().Should().Be(new SyncState("https://s", "t", "o", 3, false, null));
    }

    [Fact]
    public void TokenThatWontDecrypt_IsSignedOut()
    {
        Store().Save(new SyncState("https://sync.example", "t", "octocat", 1, false, null));
        var other = new SyncStateStore(_root, bytes => bytes, _ => throw new CryptographicException("another user's"));

        other.Load().Should().BeNull();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"Server":"https://s","Login":"o","ProtectedToken":"%%%"}""")]
    public void UnreadableFile_IsSignedOut(string content)
    {
        Directory.CreateDirectory(_root);
        SyncStateStore store = Store();
        File.WriteAllText(store.FilePath, content);

        store.Load().Should().BeNull();
    }

    [Fact]
    public void Delete_SignsOut()
    {
        SyncStateStore store = Store();
        store.Save(new SyncState("https://sync.example", "t", "octocat", 1, false, null));

        store.Delete();

        store.Load().Should().BeNull();
    }

    [Fact]
    public void RealProtection_RoundTripsForThisUser()
    {
        var store = new SyncStateStore(_root);
        var state = new SyncState("https://sync.example", "secret-token", "octocat", 2, false, null);

        store.Save(state);

        store.Load().Should().Be(state);
    }

    private SyncStateStore Store() => new(_root, bytes => [.. bytes.Reverse()], bytes => [.. bytes.Reverse()]);
}
