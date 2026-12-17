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

/// <summary>What the Words tab's Sync section shows.</summary>
/// <param name="Problem">Why the last sync or sign-in failed, or why this PC was signed out; null when all's well.</param>
/// <param name="Change">What the last sync did to the words on this PC, if anything.</param>
internal sealed record SyncStatus(
    bool SignedIn, string? Login, string? Server, DateTimeOffset? LastSynced, string? Problem, string? Change);

/// <summary>
/// Keeps the glossary and replacements in step with the account this PC is signed in to. The server
/// holds the truth and the local files are its cache, so Wafl works offline and dictation never waits
/// on the network. Each sync fetches the account's words and their version, then:
/// <list type="bullet">
/// <item>nothing changed here (<see cref="SyncState.Dirty"/> clear) and the server has a newer version:
/// its words replace this PC's;</item>
/// <item>changes here, and the server is still on the version they were based on: they're uploaded;</item>
/// <item>changes on both sides: the two are merged by the Import rules (additions from both kept; on a
/// differing replacement this PC's wins, or the server's on the first sync after signing in), saved here
/// and uploaded.</item>
/// </list>
/// An upload names the version it was based on, so one that loses a race to another PC is refused and
/// the sync goes round again. Syncs run one at a time.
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
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ITimer? _timer;

    private SyncState? _state;
    private string? _problem;
    private string? _change;

    public WordsSync(ISyncApi api, SyncStateStore store, IWordsHost host, TimeProvider time)
    {
        _api = api;
        _store = store;
        _host = host;
        _time = time;
        _state = store.Load();
    }

    /// <summary>Raised, on any thread, whenever <see cref="Status"/> may have changed.</summary>
    public event EventHandler? Changed;

    public SyncStatus Status
    {
        get
        {
            SyncState? state = _state;
            return new SyncStatus(state is not null, state?.Login, state?.Server, state?.LastSynced, _problem, _change);
        }
    }

    /// <summary>Syncs now, then every <see cref="PullInterval"/>. Does nothing on the network while signed out.</summary>
    public void Start() => _timer ??= _time.CreateTimer(_ => _ = SyncAsync(), null, TimeSpan.Zero, PullInterval);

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

    /// <summary>The Words tab was saved with changes: upload them (now, or at the next sync if this fails).</summary>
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
        }

        await SyncAsync().ConfigureAwait(false);
    }

    /// <summary>Brings this PC and the account into step. Never throws: a failure is logged and shown, and the next sync tries again.</summary>
    public async Task SyncAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_state is null)
            {
                return;
            }

            _change = await SyncOnceAsync(_state).ConfigureAwait(false);
            _state = _state with { LastSynced = _time.GetUtcNow() };
            _store.Save(_state);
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

    // One sync, under the gate. Returns what it did to this PC's words, for the Sync section.
    private async Task<string?> SyncOnceAsync(SyncState state)
    {
        string? change = null;
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            RemoteWords remote = await _api.GetWordsAsync(state.Server, state.Token).ConfigureAwait(false);

            if (!state.Dirty && remote.Version != state.Version && remote.Words is { } newer)
            {
                await _host.ApplyAsync(Cleaned(newer)).ConfigureAwait(false);
                SaveState(state = state with { Version = remote.Version });
                Log.Information("Words updated from the sync server (version {Version})", remote.Version);
                return "Updated from your account.";
            }

            // On the same version, words that differ from the server's are edits made here, even if the
            // flag saying so was never written (a Save just before the app restarted).
            SharedWords local = await _host.CurrentAsync().ConfigureAwait(false);
            SharedWords upload = local;
            if (remote.Words is { } theirs && remote.Version != state.Version)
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

            if (remote.Words is { } current && Same(upload, current))
            {
                // Nothing the server hasn't got: no need for a new version.
                SaveState(state = state with { Version = remote.Version, Dirty = false });
                return change;
            }

            long? version = await _api.PutWordsAsync(
                state.Server, state.Token, WordsDocument.Write(upload.Glossary ?? [], upload.Replacements ?? []), remote.Version)
                .ConfigureAwait(false);
            if (version is { } saved)
            {
                SaveState(state = state with { Version = saved, Dirty = false });
                Log.Information("Words uploaded to the sync server (version {Version})", saved);
                return change;
            }

            Log.Information("Another PC uploaded words first; syncing again");
        }

        throw new SyncException("the words kept changing on the server");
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
}
