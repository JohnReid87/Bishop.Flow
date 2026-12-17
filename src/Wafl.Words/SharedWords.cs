namespace Wafl.Words;

/// <summary>
/// The glossary and replacements as one document: the file <c>Export…</c> writes and <c>Import…</c>
/// reads, and what the sync server keeps for an account. Either list may be missing from a file
/// someone writes by hand.
/// </summary>
public sealed record SharedWords(List<string>? Glossary, List<ReplacementRule>? Replacements);
