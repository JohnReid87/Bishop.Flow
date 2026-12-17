namespace Wafl.Settings;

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
