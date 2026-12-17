using System.Security.Cryptography;

namespace Wafl.Sync;

/// <summary>Why a sign-in didn't finish.</summary>
internal enum SignInError
{
    /// <summary>Declined on GitHub (or the browser came back without a code).</summary>
    Denied,

    /// <summary>GitHub didn't accept the sign-in when the server checked it.</summary>
    GitHub,

    /// <summary>The server has all the accounts it takes.</summary>
    Full,
}

/// <summary>
/// What the browser brought back to the loopback listener: the one-time code to swap for a token, or
/// why there isn't one.
/// </summary>
internal sealed record SignInCallback(string? Code, SignInError? Error)
{
    /// <summary>A fresh random state for one sign-in, URL-safe, as the server requires.</summary>
    public static string NewState() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// Reads the callback's query values, or returns <c>null</c> when its state isn't the one this sign-in
    /// sent (a stale tab or a request that isn't the server's), which is ignored.
    /// </summary>
    public static SignInCallback? Parse(string? code, string? error, string? state, string expectedState)
    {
        if (state is null || !CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(state), System.Text.Encoding.UTF8.GetBytes(expectedState)))
        {
            return null;
        }

        if (code is { Length: > 0 } && error is null)
        {
            return new SignInCallback(code, null);
        }

        return new SignInCallback(null, error switch
        {
            "full" => SignInError.Full,
            "github" => SignInError.GitHub,
            _ => SignInError.Denied,
        });
    }

    /// <summary>The address that starts a sign-in on <paramref name="server"/>, coming back to <paramref name="port"/>.</summary>
    public static Uri StartAddress(string server, int port, string state) =>
        SyncClient.Address(server, $"signin?port={port}&state={Uri.EscapeDataString(state)}");
}

/// <summary>Sends the user through the server's sign-in in their browser and waits for it to come back.</summary>
internal interface ISignInBrowser
{
    Task<SignInCallback> SignInAsync(string server, CancellationToken cancellationToken);
}
