using System.Globalization;

namespace Wafl.Sync;

/// <summary>The Words tab's Sync section: its lines of text and the server field. Pure, so it's unit-tested.</summary>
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
    /// problem (such as being signed out by the server) is shown.
    /// </summary>
    public static string DescribeSync(SyncStatus status, DateTime nowLocal)
    {
        if (!status.SignedIn)
        {
            return status.Problem ?? string.Empty;
        }

        if (status.Problem is { } problem)
        {
            return $"Couldn't sync: {problem}. Wafl tries again every {WordsSync.PullInterval.TotalMinutes:F0} minutes, and when you save.";
        }

        if (status.LastSynced is not { } synced)
        {
            return "Syncing…";
        }

        string line = $"Last synced {When(synced.LocalDateTime, nowLocal)}.";
        return status.Change is { } change ? $"{line} {change}" : line;
    }

    /// <summary>"at 14:02" today, "on 16 Dec at 14:02" before.</summary>
    internal static string When(DateTime local, DateTime nowLocal) =>
        local.Date == nowLocal.Date
            ? $"at {local.ToString("HH:mm", CultureInfo.InvariantCulture)}"
            : $"on {local.ToString("d MMM", CultureInfo.InvariantCulture)} at {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";

    private static string Host(string server) =>
        Uri.TryCreate(server, UriKind.Absolute, out Uri? uri) ? uri.Authority : server;
}
