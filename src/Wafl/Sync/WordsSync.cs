using System.IO;
using System.Net.Http;
using Serilog;

namespace Wafl.Sync;

/// <summary>Where the words sync reads and writes them: the app, which saves them and applies them live.</summary>
internal interface IWordsHost
{
    /// <summary>The words as saved on this PC.</summary>
    Task<SharedWords> CurrentAsync();

    /// <summary>Saves <paramref name="words"/> in place of this PC's and applies them, as a Save would.</summary>
    Task ApplyAsync(SharedWords words);
}

/// <summary>Whether this PC is waiting for the account's passphrase, and which way it's asked for.</summary>
internal enum PassphraseNeed
{
    /// <summary>Not waiting: this PC has the key, or hasn't heard from the server yet.</summary>
    None,

    /// <summary>The account has no encrypted words yet (it's empty, or holds plain words from 0.5.0): choose a passphrase.</summary>
    Choose,

    /// <summary>The account's words are encrypted under a passphrase this PC doesn't have the key for: enter it.</summary>
    Enter,
}

/// <summary>What the Sync tab shows.</summary>
/// <param name="Problem">Why the last sync or sign-in failed, or why this PC was signed out; null when all's well.</param>
/// <param name="Change">What the last sync did to the words on this PC, if anything.</param>
/// <param name="Passphrase">Whether syncing is waiting for the passphrase.</param>
/// <param name="HasKey">Whether this PC has the key, so the passphrase can be changed.</param>
/// <param name="Automatic">Whether Sync automatically is on.</param>
/// <param name="Pending">Whether this PC has changes the account hasn't had yet.</param>
/// <param name="Syncing">Whether a sync is running now.</param>
internal sealed record SyncStatus(
    bool SignedIn,
    string? Login,
    string? Server,
    DateTimeOffset? LastSynced,
    string? Problem,
    string? Change,
    PassphraseNeed Passphrase = PassphraseNeed.None,
    bool HasKey = false,
    bool Automatic = true,
    bool Pending = false,
    bool Syncing = false);

/// <summary>
/// Keeps the glossary and replacements in step with the account this PC is signed in to. The server
/// holds the truth and the local files are its cache, so Wafl works offline and dictation never waits
/// on the network. Each sync fetches the account's words and their version, then:
/// <list type="bullet">
/// <item>nothing changed here (<see cref="SyncState.Dirty"/> clear) and the server has a newer version:
/// its words replace this PC's;</item>
/// <item>changes here, and the server is still on the version they were based on: they're uploaded;</item>
/// <item>changes on both sides: the two are merged by <see cref="WordsDocument.Merge"/> (additions from both kept; on a
/// differing replacement this PC's wins, or the server's on the first sync after signing in), saved here
/// and uploaded.</item>
/// </list>
/// An upload names the version it was based on, so one that loses a race to another PC is refused and
/// the sync goes round again. Syncs run one at a time.
/// <para>
/// Syncs run by themselves at startup, every <see cref="PullInterval"/>, when Settings opens and after a
/// Save (<see cref="AutoSyncAsync"/>), unless the Sync automatically setting is off (<see cref="SetAutomatic"/>):
/// then only <see cref="SyncAsync"/> (Sync now) and the passphrase panel sync, and a Save only notes the
/// words need uploading.
/// </para>
/// <para>
/// The words are encrypted end to end (<see cref="WordsCipher"/>): merging works on the decrypted words,
/// and nothing is synced until this PC has the key the account's passphrase makes. After signing in,
/// an account with no encrypted words asks for a passphrase to be chosen, and one with them asks for it
/// to be entered. An envelope made with another salt or settings means the passphrase was changed on
/// another PC: the key is forgotten and the passphrase asked for again.
/// </para>
/// </summary>
internal sealed class WordsSync : IDisposable
{
    /// <summary>How often the account's words are fetched, besides at startup and when Settings opens.</summary>
    public static readonly TimeSpan PullInterval = TimeSpan.FromMinutes(15);

    // Another PC would have to upload between each fetch and upload for this to run out.
    private const int MaxAttempts = 3;

    private readonly ISyncApi _api;
    private readonly SyncStateStore _store;
    private readonly IWordsHost _host;
    private readonly TimeProvider _time;
    private readonly KdfSettings _newKeys;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ITimer? _timer;

    private SyncState? _state;
    private string? _problem;
    private string? _change;
    private PassphraseNeed _need;
    private volatile bool _syncing;
    private volatile bool _automatic = true;

    /// <param name="newKeys">How a newly chosen passphrase becomes a key; tests pass cheaper settings.</param>
    public WordsSync(ISyncApi api, SyncStateStore store, IWordsHost host, TimeProvider time, KdfSettings? newKeys = null)
    {
        _api = api;
        _store = store;
        _host = host;
        _time = time;
        _newKeys = newKeys ?? KdfSettings.Default;
        _state = store.Load();
    }

    /// <summary>Raised, on any thread, whenever <see cref="Status"/> may have changed.</summary>
    public event EventHandler? Changed;

    public SyncStatus Status
    {
        get
        {
            SyncState? state = _state;
            return new SyncStatus(
                state is not null, state?.Login, state?.Server, state?.LastSynced, _problem, _change,
                state is null ? PassphraseNeed.None : _need, state?.Key is not null,
                Automatic: _automatic, Pending: state?.Dirty == true, Syncing: _syncing);
        }
    }

    /// <summary>
    /// Syncs now, then every <see cref="PullInterval"/>, while Sync automatically is on. Does nothing on
    /// the network while signed out.
    /// </summary>
    public void Start() => _timer ??= _time.CreateTimer(_ => _ = AutoSyncAsync(), null, TimeSpan.Zero, PullInterval);

    /// <summary>
    /// Signs in through <paramref name="browser"/> to <paramref name="server"/>, then syncs: this PC's
    /// words count as changes, so an empty account gets them and a used one is merged with them. Returns
    /// why it failed, or <c>null</c> once signed in. Throws <see cref="OperationCanceledException"/> if cancelled.
    /// </summary>
    public async Task<string?> SignInAsync(string server, ISignInBrowser browser, CancellationToken cancellationToken)
    {
        SignedInAccount account;
        try
        {
            SignInCallback callback = await browser.SignInAsync(server, cancellationToken).ConfigureAwait(false);
            if (callback.Code is not { } code)
            {
                return DescribeSignInError(callback.Error ?? SignInError.Denied);
            }

            account = await _api.RedeemCodeAsync(server, code, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsSyncFailure(ex) && !cancellationToken.IsCancellationRequested)
        {
            Log.Warning(ex, "Signing in to {Server} failed", server);
            return $"Couldn't sign in: {Describe(ex)}.";
        }

        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            _state = new SyncState(server, account.Token, account.Login, Version: 0, Dirty: true, LastSynced: null);
            _store.Save(_state);
            _problem = null;
            _change = null;
            _need = PassphraseNeed.None;
            Log.Information("Signed in to {Server} for syncing words", server);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _state = null;
            Log.Error(ex, "Couldn't keep the sign-in");
            return "Couldn't keep the sign-in on this PC. See the log for details.";
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        await SyncAsync().ConfigureAwait(false);
        return null;
    }

    /// <summary>
    /// The Words tab was saved with changes: upload them (now, or at the next sync if this fails). With
    /// Sync automatically off, they wait for Sync now.
    /// </summary>
    public async Task WordsSavedAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_state is null)
            {
                return;
            }

            _state = _state with { Dirty = true };
            _store.Save(_state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The words themselves are saved; without the flag they'd wait for the next change.
            Log.Warning(ex, "Couldn't note the words need uploading");
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        await AutoSyncAsync().ConfigureAwait(false);
    }

    /// <summary>A sync Wafl starts by itself (the timer, Settings opening, a Save): skipped while Sync automatically is off.</summary>
    public Task AutoSyncAsync() => _automatic ? SyncAsync() : Task.CompletedTask;

    /// <summary>
    /// Follows the Sync automatically setting (<see cref="Settings.AppSettings.SyncAutomatically"/>): the
    /// app passes it at startup and after each Save. Turning it on syncs straight away, to catch up on
    /// what waited; the returned task is that sync.
    /// </summary>
    public Task SetAutomatic(bool automatic)
    {
        if (_automatic == automatic)
        {
            return Task.CompletedTask;
        }

        _automatic = automatic;
        Log.Information("Sync automatically turned {State}", automatic ? "on" : "off");
        Changed?.Invoke(this, EventArgs.Empty);
        return automatic ? SyncAsync() : Task.CompletedTask;
    }

    /// <summary>
    /// Brings this PC and the account into step, whether or not Sync automatically is on (Sync now). Never
    /// throws: a failure is logged and shown, and the next sync tries again.
    /// </summary>
    public async Task SyncAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_state is null)
            {
                return;
            }

            _syncing = true;
            Changed?.Invoke(this, EventArgs.Empty);
            _change = await SyncOnceAsync(_state).ConfigureAwait(false);
            _state = _state with { LastSynced = _time.GetUtcNow() };
            _store.Save(_state);
            _problem = null;
            _need = PassphraseNeed.None;
        }
        catch (PassphraseNeededException needed)
        {
            _need = needed.Need;
            _problem = null;
        }
        catch (SyncUnauthorizedException)
        {
            Log.Information("The sync server no longer knows this PC; signing out");
            Forget();
            _problem = "You were signed out: the account was deleted, or this PC was signed out of it.";
        }
        catch (Exception ex) when (IsSyncFailure(ex) || ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Syncing words failed");
            _problem = ex is IOException or UnauthorizedAccessException
                ? "couldn't save the words on this PC"
                : Describe(ex);
        }
        finally
        {
            _syncing = false;
            _gate.Release();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Signs this PC out: the token is revoked on the server (if it can be reached) and forgotten here.
    /// The words on this PC stay.
    /// </summary>
    public async Task SignOutAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_state is not { } state)
            {
                return;
            }

            try
            {
                await _api.SignOutAsync(state.Server, state.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsSyncFailure(ex))
            {
                // Forgetting the token here is what matters to the user; the server's copy only lets in
                // someone who has it.
                Log.Warning(ex, "Couldn't revoke the token on the server");
            }

            Forget();
            _problem = null;
            Log.Information("Signed out of syncing words");
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Deletes the account and its words on the server, then signs out. Returns why it couldn't, or
    /// <c>null</c> once done; the account stays signed in if the server couldn't be told.
    /// </summary>
    public async Task<string?> DeleteAccountAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_state is not { } state)
            {
                return null;
            }

            await _api.DeleteAccountAsync(state.Server, state.Token).ConfigureAwait(false);
            Forget();
            _problem = null;
            Log.Information("Deleted the sync account");
            return null;
        }
        catch (SyncUnauthorizedException)
        {
            // Already gone.
            Forget();
            return null;
        }
        catch (Exception ex) when (IsSyncFailure(ex))
        {
            Log.Warning(ex, "Deleting the sync account failed");
            return $"Couldn't delete the account: {Describe(ex)}.";
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Sets the account's first passphrase, when it has no encrypted words (<see cref="PassphraseNeed.Choose"/>):
    /// the key is kept on this PC, and the words (this PC's, merged with any plain ones from 0.5.0) are
    /// uploaded encrypted. Returns why it couldn't, or <c>null</c>.
    /// </summary>
    public Task<string?> ChoosePassphraseAsync(string passphrase) =>
        WithPassphraseAsync("Couldn't use the passphrase", async state =>
        {
            if (state.Key is not null)
            {
                return null;
            }

            WordsKey key = await Task.Run(() => WordsCipher.NewKey(passphrase, _newKeys)).ConfigureAwait(false);
            SaveState(state with { Key = key });
            _need = PassphraseNeed.None;
            Log.Information("Chose a passphrase for the synced words");
            await SyncNowAsync(_state!, rekey: null).ConfigureAwait(false);
            return null;
        });

    /// <summary>
    /// Opens the account's encrypted words with <paramref name="passphrase"/> (<see cref="PassphraseNeed.Enter"/>)
    /// and keeps the key on this PC, then syncs. Returns "isn't right" when it doesn't open them.
    /// </summary>
    public Task<string?> EnterPassphraseAsync(string passphrase) =>
        WithPassphraseAsync("Couldn't check the passphrase", async state =>
        {
            RemoteWords remote = await _api.GetWordsAsync(state.Server, state.Token).ConfigureAwait(false);
            if (remote.Document is null || WordsEnvelope.Read(remote.Document) is not { } envelope)
            {
                // Rare: emptied, or overwritten by a 0.5.0 PC, since the passphrase was asked for.
                throw remote.Document is null || WordsDocument.Read(remote.Document) is not null
                    ? new PassphraseNeededException(PassphraseNeed.Choose)
                    : new SyncException("the words on the server weren't readable");
            }

            WordsKey? key = await Task.Run(() => WordsCipher.Unlock(passphrase, envelope)).ConfigureAwait(false);
            if (key is null)
            {
                return "That passphrase isn't right.";
            }

            // Marked as changes, so words only this PC has are merged in, as after a conflict. After a
            // Forgot it? elsewhere the account holds only that PC's words, and this brings this PC's back.
            SaveState(state with { Key = key, Dirty = true });
            _need = PassphraseNeed.None;
            Log.Information("Entered the passphrase for the synced words");
            await SyncNowAsync(_state!, rekey: null).ConfigureAwait(false);
            return null;
        });

    /// <summary>
    /// Re-encrypts the account's words under <paramref name="passphrase"/> with a new salt, after
    /// bringing them into step. Other PCs then ask for the new one. Returns why it couldn't, or <c>null</c>.
    /// </summary>
    public Task<string?> ChangePassphraseAsync(string passphrase) =>
        WithPassphraseAsync("Couldn't change the passphrase", async state =>
        {
            if (state.Key is null)
            {
                return null;
            }

            WordsKey key = await Task.Run(() => WordsCipher.NewKey(passphrase, _newKeys)).ConfigureAwait(false);
            await SyncNowAsync(state, rekey: key).ConfigureAwait(false);
            _change = "Passphrase changed. Your other PCs will ask for it.";
            Log.Information("Changed the passphrase for the synced words");
            return null;
        });

    /// <summary>
    /// Forgot it?: replaces the account's words, which can't be opened without the old passphrase, with
    /// this PC's, encrypted under <paramref name="passphrase"/>. Words only another PC had come back when
    /// that PC enters the new passphrase. Returns why it couldn't, or <c>null</c>.
    /// </summary>
    public Task<string?> ResetPassphraseAsync(string passphrase) =>
        WithPassphraseAsync("Couldn't set the new passphrase", async state =>
        {
            WordsKey key = await Task.Run(() => WordsCipher.NewKey(passphrase, _newKeys)).ConfigureAwait(false);
            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                RemoteWords remote = await _api.GetWordsAsync(state.Server, state.Token).ConfigureAwait(false);
                SharedWords local = await _host.CurrentAsync().ConfigureAwait(false);
                if (await _api.PutWordsAsync(state.Server, state.Token, Seal(local, key), remote.Version).ConfigureAwait(false) is { } saved)
                {
                    SaveState(state with { Key = key, Version = saved, Dirty = false, LastSynced = _time.GetUtcNow() });
                    _need = PassphraseNeed.None;
                    _problem = null;
                    _change = "Your account now has this PC's words, under the new passphrase.";
                    Log.Information("Replaced the account's words under a new passphrase (version {Version})", saved);
                    return null;
                }
            }

            throw new SyncException("the words kept changing on the server");
        });

    /// <summary>
    /// The Words tab's lists to save, when the words on this PC changed (from another PC) while it was
    /// open: <paramref name="arrived"/>'s additions are kept alongside the form's, and on a replacement
    /// both have, the form's wins. Without this, saving would drop what arrived.
    /// </summary>
    public static SharedWords Reconcile(SharedWords form, SharedWords? arrived) =>
        arrived is null
            ? form
            : WordsDocument.Merge(
                form.Glossary ?? [], form.Replacements ?? [],
                WordsDocument.Compare(arrived, form.Glossary ?? [], form.Replacements ?? [], MergeWinner.Current));

    /// <summary>Whether two sets of words are the same once cleaned as they'd be saved.</summary>
    public static bool Same(SharedWords a, SharedWords b) =>
        WordsDocument.Write(a.Glossary ?? [], a.Replacements ?? []) == WordsDocument.Write(b.Glossary ?? [], b.Replacements ?? []);

    // The gate isn't disposed: a sync still in flight at exit would fail releasing it.
    public void Dispose() => _timer?.Dispose();

    // A passphrase method's work, under the gate: a failure is logged and returned as "<failure>: why."
    private async Task<string?> WithPassphraseAsync(string failure, Func<SyncState, Task<string?>> work)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return _state is { } state ? await work(state).ConfigureAwait(false) : null;
        }
        catch (PassphraseNeededException needed)
        {
            _need = needed.Need;
            return needed.Need == PassphraseNeed.Enter
                ? "The passphrase was just changed on another PC. Enter that one."
                : "Your account has no encrypted words now. Choose a passphrase.";
        }
        catch (SyncUnauthorizedException)
        {
            Log.Information("The sync server no longer knows this PC; signing out");
            Forget();
            _problem = "You were signed out: the account was deleted, or this PC was signed out of it.";
            return null;
        }
        catch (Exception ex) when (IsSyncFailure(ex) || ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "{Failure}", failure);
            return ex is IOException or UnauthorizedAccessException
                ? $"{failure}: couldn't save it on this PC."
                : $"{failure}: {Describe(ex)}.";
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    // A sync from a passphrase method, already under the gate.
    private async Task SyncNowAsync(SyncState state, WordsKey? rekey)
    {
        _change = await SyncOnceAsync(state, rekey).ConfigureAwait(false);
        SaveState(_state! with { LastSynced = _time.GetUtcNow() });
        _problem = null;
    }

    // One sync, under the gate. Returns what it did to this PC's words, for the Sync section. With
    // rekey, the upload is encrypted under it (and always made), and it becomes this PC's key.
    private async Task<string?> SyncOnceAsync(SyncState state, WordsKey? rekey = null)
    {
        string? change = null;
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            RemoteWords remote = await _api.GetWordsAsync(state.Server, state.Token).ConfigureAwait(false);
            (SharedWords? theirs, bool encrypted) = Open(state, remote);

            // A plain (0.5.0) document, or a new passphrase, still needs an upload after taking the words.
            bool mustUpload = !encrypted || rekey is not null;

            if (!state.Dirty && remote.Version != state.Version && theirs is { } newer)
            {
                await _host.ApplyAsync(Cleaned(newer)).ConfigureAwait(false);
                SaveState(state = state with { Version = remote.Version });
                Log.Information("Words updated from the sync server (version {Version})", remote.Version);
                change = "Updated from your account.";
                if (!mustUpload)
                {
                    return change;
                }
            }

            // On the same version, words that differ from the server's are edits made here, even if the
            // flag saying so was never written (a Save just before the app restarted).
            SharedWords local = await _host.CurrentAsync().ConfigureAwait(false);
            SharedWords upload = local;
            if (theirs is not null && remote.Version != state.Version)
            {
                // Edits on both sides. The first sync after signing in lets the account's replacements
                // win, since this PC's words were never part of it.
                MergeWinner winner = state.Version == 0 ? MergeWinner.Incoming : MergeWinner.Current;
                upload = WordsDocument.Merge(
                    local.Glossary ?? [], local.Replacements ?? [],
                    WordsDocument.Compare(theirs, local.Glossary ?? [], local.Replacements ?? [], winner));
                if (!Same(upload, local))
                {
                    await _host.ApplyAsync(upload).ConfigureAwait(false);
                }

                // This PC now has that version's words; if the upload fails, the next sync uploads them on it.
                SaveState(state = state with { Version = remote.Version });
                if (!Same(upload, local))
                {
                    change = state.LastSynced is null
                        ? "Merged with the words already in your account."
                        : "Merged with changes from another PC.";
                }
            }

            if (!mustUpload && theirs is { } current && Same(upload, current))
            {
                // Nothing the server hasn't got: no need for a new version.
                SaveState(state = state with { Version = remote.Version, Dirty = false });
                return change;
            }

            WordsKey key = rekey ?? state.Key!;
            long? version = await _api.PutWordsAsync(state.Server, state.Token, Seal(upload, key), remote.Version)
                .ConfigureAwait(false);
            if (version is { } saved)
            {
                SaveState(state = state with { Version = saved, Dirty = false, Key = key });
                Log.Information("Words uploaded to the sync server (version {Version})", saved);
                return change;
            }

            Log.Information("Another PC uploaded words first; syncing again");
        }

        throw new SyncException("the words kept changing on the server");
    }

    /// <summary>
    /// The account's words from <paramref name="remote"/>, and whether they were encrypted. Throws
    /// <see cref="PassphraseNeededException"/> when they can't be synced without a passphrase: none
    /// chosen yet, or this PC lacks the key, or the key no longer fits (it's then forgotten).
    /// </summary>
    private (SharedWords? Words, bool Encrypted) Open(SyncState state, RemoteWords remote)
    {
        if (remote.Document is not { } document)
        {
            if (state.Key is null)
            {
                throw new PassphraseNeededException(PassphraseNeed.Choose);
            }

            return (null, false);
        }

        if (WordsEnvelope.Read(document) is { } envelope)
        {
            if (state.Key is not { } key)
            {
                throw new PassphraseNeededException(PassphraseNeed.Enter);
            }

            if (WordsCipher.Decrypt(envelope, key) is not { } plain)
            {
                // Made with another salt: the passphrase was changed, or reset, on another PC.
                Log.Information("The words on the sync server are under a passphrase this PC doesn't have; asking for it");
                SaveState(state with { Key = null });
                throw new PassphraseNeededException(PassphraseNeed.Enter);
            }

            return (WordsDocument.Read(plain) ?? throw new SyncException("the words on the server weren't readable"), true);
        }

        if (WordsDocument.Read(document) is { } plainWords)
        {
            // Uploaded by Wafl 0.5.0, before encryption: once a passphrase is chosen they're merged and
            // uploaded encrypted.
            if (state.Key is null)
            {
                throw new PassphraseNeededException(PassphraseNeed.Choose);
            }

            return (plainWords, false);
        }

        throw new SyncException("the words on the server weren't readable");
    }

    // The upload: the words document encrypted under key. The server can't check the size inside an
    // envelope, so it's checked here.
    private static string Seal(SharedWords words, WordsKey key)
    {
        string document = WordsDocument.Write(words.Glossary ?? [], words.Replacements ?? []);
        if (System.Text.Encoding.UTF8.GetByteCount(document) > WordsDocument.MaxBytes)
        {
            throw new SyncException("your glossary and replacements are too big for the server");
        }

        return WordsCipher.Encrypt(document, key).Write();
    }

    private void SaveState(SyncState state)
    {
        _state = state;
        _store.Save(state);
    }

    private void Forget()
    {
        _state = null;
        _change = null;
        _need = PassphraseNeed.None;
        try
        {
            _store.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error(ex, "Couldn't delete {Path}", _store.FilePath);
        }
    }

    private static SharedWords Cleaned(SharedWords words) =>
        new(WordLists.CleanTerms(words.Glossary ?? []), WordLists.CleanRules(words.Replacements ?? []));

    private static bool IsSyncFailure(Exception ex) =>
        ex is HttpRequestException or SyncException or TaskCanceledException or System.Text.Json.JsonException;

    private static string Describe(Exception ex) => ex switch
    {
        SyncException sync => sync.Message,
        TaskCanceledException => "the server didn't answer in time",
        System.Text.Json.JsonException => "the server's answer wasn't readable",
        _ => "couldn't reach the server",
    };

    private static string DescribeSignInError(SignInError error) => error switch
    {
        SignInError.Full => "That server isn't taking new accounts.",
        SignInError.GitHub => "GitHub didn't accept the sign-in. Try again.",
        _ => "The sign-in was cancelled on GitHub.",
    };

    /// <summary>Syncing can't go on until the passphrase is chosen or entered.</summary>
    private sealed class PassphraseNeededException(PassphraseNeed need) : Exception
    {
        public PassphraseNeed Need { get; } = need;
    }
}
