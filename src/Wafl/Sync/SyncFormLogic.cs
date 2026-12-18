using System.Globalization;

namespace Wafl.Sync;

/// <summary>What the Sync section's passphrase panel is for.</summary>
internal enum PassphraseMode
{
    /// <summary>The account's first passphrase, after signing in.</summary>
    Choose,

    /// <summary>The account's passphrase, on a PC that doesn't have its key.</summary>
    Enter,

    /// <summary>Change passphrase…: a new one for words this PC can open.</summary>
    Change,

    /// <summary>Forgot it?: a new one, with the account's words replaced by this PC's.</summary>
    Reset,
}

/// <summary>The Sync tab: its lines of text and the server field. Pure, so it's unit-tested.</summary>
internal static class SyncFormLogic
{
    /// <summary>
    /// The server field as an address to sign in to: <c>http</c> or <c>https</c> with no query, without a
    /// trailing slash; blank means the default server. <c>null</c> when it isn't one.
    /// </summary>
    public static string? ParseServer(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return Settings.AppSettings.DefaultSyncServer;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
            && uri.Scheme is "https" or "http"
            && uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.UserInfo.Length == 0
            ? uri.GetLeftPart(UriPartial.Path).TrimEnd('/')
            : null;
    }

    /// <summary>"Signed in as octocat", naming the server when it isn't the default one.</summary>
    public static string DescribeAccount(SyncStatus status) =>
        status.Server is { } server && !string.Equals(server, Settings.AppSettings.DefaultSyncServer, StringComparison.OrdinalIgnoreCase)
            ? $"Signed in as {status.Login} on {Host(server)}"
            : $"Signed in as {status.Login}";

    /// <summary>
    /// The line under the account: the last sync and what it did, or why it failed. Signed out, only a
    /// problem (such as being signed out by the server) is shown. With Sync automatically off, it says
    /// when changes here are waiting for Sync now.
    /// </summary>
    public static string DescribeSync(SyncStatus status, DateTime nowLocal)
    {
        if (!status.SignedIn)
        {
            return status.Problem ?? string.Empty;
        }

        if (status.Syncing)
        {
            return "Syncing…";
        }

        if (status.Problem is { } problem)
        {
            return status.Automatic
                ? $"Couldn't sync: {problem}. Wafl tries again every {WordsSync.PullInterval.TotalMinutes:F0} minutes, and when you save."
                : $"Couldn't sync: {problem}. Click Sync now to try again.";
        }

        if (status.Passphrase != PassphraseNeed.None)
        {
            return "Waiting for your passphrase.";
        }

        if (status.LastSynced is not { } synced)
        {
            return status.Automatic ? "Syncing…" : "Not synced yet.";
        }

        string line = $"Last synced {When(synced.LocalDateTime, nowLocal)}.";
        if (status.Change is { } change)
        {
            line = $"{line} {change}";
        }

        return !status.Automatic && status.Pending ? $"{line} Changes on this PC are waiting for Sync now." : line;
    }

    /// <summary>What the passphrase panel shows, or <c>null</c> when it's hidden: Change or Forgot it? while asked for, else what the sync is waiting for.</summary>
    public static PassphraseMode? PanelMode(SyncStatus status, PassphraseMode? asked) =>
        !status.SignedIn ? null
        : asked is { } mode ? mode
        : status.Passphrase switch
        {
            PassphraseNeed.Choose => PassphraseMode.Choose,
            PassphraseNeed.Enter => PassphraseMode.Enter,
            _ => null,
        };

    /// <summary>The line above the passphrase fields.</summary>
    public static string PanelTitle(PassphraseMode mode) => mode switch
    {
        PassphraseMode.Choose => "Choose a passphrase. Your words are encrypted with it on this PC before they're synced, so nobody can read them on the server.",
        PassphraseMode.Enter => "Your words in this account are encrypted. Enter your passphrase to sync them on this PC.",
        PassphraseMode.Change => "Choose a new passphrase. Your other PCs will ask for it before they sync again.",
        _ => "Choose a new passphrase. The words in your account are replaced with this PC's; your other PCs add theirs back once you enter it on them.",
    };

    /// <summary>The panel's button.</summary>
    public static string PanelButton(PassphraseMode mode) => mode == PassphraseMode.Enter ? "Unlock" : "Use this passphrase";

    /// <summary>The note under the fields.</summary>
    public const string PassphraseNote =
        "You'll type this once on each PC you sign in on. Wafl can't recover it, but your words stay on every PC.";

    /// <summary>Why a new passphrase (typed twice) can't be used, or <c>null</c> when it can.</summary>
    public static string? CheckNewPassphrase(string passphrase, string again)
    {
        if (WordsCipher.Prepare(passphrase).Length < WordsCipher.MinPassphraseLength)
        {
            return $"Use at least {WordsCipher.MinPassphraseLength} characters. Suggest one makes four random words.";
        }

        return WordsCipher.Prepare(passphrase) == WordsCipher.Prepare(again) ? null : "The two passphrases don't match.";
    }

    /// <summary>"at 14:02" today, "on 16 Dec at 14:02" before.</summary>
    internal static string When(DateTime local, DateTime nowLocal) =>
        local.Date == nowLocal.Date
            ? $"at {local.ToString("HH:mm", CultureInfo.InvariantCulture)}"
            : $"on {local.ToString("d MMM", CultureInfo.InvariantCulture)} at {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";

    private static string Host(string server) =>
        Uri.TryCreate(server, UriKind.Absolute, out Uri? uri) ? uri.Authority : server;
}
