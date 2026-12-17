namespace Wafl.Words;

/// <summary>
/// The glossary and replacements as one document: what's synced with an account, encrypted inside a
/// <see cref="WordsEnvelope"/>. Either list may be missing from a document written by hand.
/// </summary>
public sealed record SharedWords(List<string>? Glossary, List<ReplacementRule>? Replacements);
