namespace Bishop.Flow.Settings;

/// <summary>
/// The user's jargon glossary, persisted as <c>glossary.json</c> under
/// <see cref="Infrastructure.AppPaths.GlossaryDirectory"/>. A freshly-constructed instance carries
/// the .NET-seeded defaults, so a missing or unreadable file falls back to a useful starter list.
/// The terms prime Whisper's decoder toward the correct spellings via its initial prompt — the one
/// correction local Whisper can't make on its own, since it doesn't know your vocabulary.
/// </summary>
internal sealed class Glossary
{
    /// <summary>
    /// The .NET vocabulary a fresh install ships with — the spellings raw Whisper mangles most.
    /// Kept short so the assembled prompt sits comfortably inside Whisper's ~224-token budget.
    /// </summary>
    public static IReadOnlyList<string> DefaultTerms { get; } =
    [
        ".NET",
        "MediatR",
        "CQRS",
        "EF Core",
        "DbContext",
        "Kestrel",
        "Serilog",
        "Dapper",
        "Polly",
        "vertical slice",
        "dependency injection",
        "middleware",
        "Blazor",
        "Razor",
        "NuGet",
        "Roslyn",
        "LINQ",
        "xUnit",
    ];

    /// <summary>The glossary terms, one jargon phrase per entry. Seeded with <see cref="DefaultTerms"/>.</summary>
    public List<string> Terms { get; set; } = [.. DefaultTerms];
}
