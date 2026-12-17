using System.ComponentModel.DataAnnotations;

namespace Wafl.Sync;

/// <summary>The server's settings: the <c>Sync</c> section, or <c>Sync__*</c> environment variables.</summary>
internal sealed class SyncOptions
{
    public const string Section = "Sync";

    /// <summary>
    /// How many accounts may exist. Signing up is refused past it; existing accounts are unaffected.
    /// Sign-up is open to anyone with a GitHub account, so this keeps the server's size bounded.
    /// </summary>
    [Range(0, int.MaxValue)]
    public int UserCap { get; set; } = 100;
}

/// <summary>The GitHub OAuth app's credentials: the <c>GitHub</c> section, or <c>GitHub__*</c>.</summary>
internal sealed class GitHubOptions
{
    public const string Section = "GitHub";

    [Required]
    public string ClientId { get; set; } = string.Empty;

    [Required]
    public string ClientSecret { get; set; } = string.Empty;
}
