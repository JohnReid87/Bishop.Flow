namespace Wafl.Settings;

/// <summary>
/// One replacement: <see cref="Replace"/> as the speech model writes it, and <see cref="With"/>, the
/// text to put in its place.
/// </summary>
/// <param name="Join">Whether the spaces either side of the match are removed, so "GPU slash CPU"
/// with <c>slash</c> → <c>/</c> becomes "GPU/CPU" rather than "GPU / CPU".</param>
internal sealed record ReplacementRule(string Replace, string With, bool Join = false);

/// <summary>
/// The user's replacements, persisted as <c>replacements.json</c> under
/// <see cref="Infrastructure.AppPaths.ReplacementsDirectory"/> and applied to each transcript by
/// <see cref="Transcription.TranscriptReplacer"/>. A fresh install starts with one rule the glossary
/// can't do (the model's tokenizer has no <c>#</c>), as a worked example.
/// </summary>
internal sealed class Replacements
{
    /// <summary>The rules a fresh install ships with.</summary>
    public static IReadOnlyList<ReplacementRule> DefaultRules { get; } =
    [
        new("C sharp", "C#"),
    ];

    /// <summary>The rules, in the order the user listed them.</summary>
    public List<ReplacementRule> Rules { get; set; } = [.. DefaultRules];
}
