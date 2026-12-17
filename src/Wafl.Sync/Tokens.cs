using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Wafl.Sync;

/// <summary>
/// Random secrets: the tokens the app signs in with, the one-time codes that hand them over, and the
/// state that ties GitHub's callback to a sign-in. Only a token's SHA-256 is stored, so a copy of the
/// database can't be used to sign in.
/// </summary>
internal static class Tokens
{
    /// <summary>32 random bytes, URL-safe base64.</summary>
    public static string New() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>The SHA-256 of <paramref name="token"/>, as lowercase hex: what's stored and looked up.</summary>
    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>The token in an <c>Authorization: Bearer …</c> header, or <c>null</c>.</summary>
    public static string? FromAuthorization(string? header)
    {
        const string Scheme = "Bearer ";
        return header is not null && header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)
            && header[Scheme.Length..].Trim() is { Length: > 0 } token
            ? token
            : null;
    }
}
