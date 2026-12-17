using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Serilog;

namespace Wafl.Sync;

/// <summary>
/// The account this PC is signed in to.
/// </summary>
/// <param name="Server">The server signed in to; every sync goes there until signing out.</param>
/// <param name="Version">The server's version the local words were last in step with: 0 before the
/// first sync after signing in.</param>
/// <param name="Dirty">Whether the local words have changes the server hasn't had yet (a Save, or the
/// words this PC had when it signed in), kept so an offline Save is uploaded later.</param>
internal sealed record SyncState(
    string Server, string Token, string Login, long Version, bool Dirty, DateTimeOffset? LastSynced);

/// <summary>
/// Keeps <see cref="SyncState"/> in <c>sync.json</c> in the sync folder, with the token encrypted for
/// the Windows user (DPAPI) so the file is no use copied to another account or PC. No file means
/// signed out; one that can't be read or decrypted counts as signed out too.
/// </summary>
internal sealed class SyncStateStore
{
    private const string FileName = "sync.json";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _directory;
    private readonly Func<byte[], byte[]> _protect;
    private readonly Func<byte[], byte[]> _unprotect;

    public SyncStateStore(string directory)
        : this(
            directory,
            plain => ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser),
            secret => ProtectedData.Unprotect(secret, null, DataProtectionScope.CurrentUser))
    {
    }

    /// <summary>With the encryption passed in, for tests.</summary>
    internal SyncStateStore(string directory, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
    {
        _directory = directory;
        _protect = protect;
        _unprotect = unprotect;
    }

    public string FilePath => Path.Combine(_directory, FileName);

    /// <summary>The stored account, or <c>null</c> when signed out (or the file can't be used).</summary>
    public SyncState? Load()
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        try
        {
            StoredState? stored = JsonSerializer.Deserialize<StoredState>(File.ReadAllText(FilePath));
            if (stored is not { Server: not null, Login: not null, ProtectedToken: not null })
            {
                Log.Warning("{Path} was unreadable; treating this PC as signed out", FilePath);
                return null;
            }

            string token = Encoding.UTF8.GetString(_unprotect(Convert.FromBase64String(stored.ProtectedToken)));
            return new SyncState(stored.Server, token, stored.Login, stored.Version, stored.Dirty, stored.LastSynced);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or FormatException or CryptographicException)
        {
            Log.Warning(ex, "Could not read {Path}; treating this PC as signed out", FilePath);
            return null;
        }
    }

    /// <summary>Writes <paramref name="state"/>. Throws on I/O failure.</summary>
    public void Save(SyncState state)
    {
        Directory.CreateDirectory(_directory);
        var stored = new StoredState(
            state.Server,
            state.Login,
            Convert.ToBase64String(_protect(Encoding.UTF8.GetBytes(state.Token))),
            state.Version,
            state.Dirty,
            state.LastSynced);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(stored, JsonOptions));
    }

    /// <summary>Forgets the account. Throws on I/O failure.</summary>
    public void Delete() => File.Delete(FilePath);

    private sealed record StoredState(
        string? Server, string? Login, string? ProtectedToken, long Version, bool Dirty, DateTimeOffset? LastSynced);
}
