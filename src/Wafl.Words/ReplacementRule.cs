namespace Wafl.Words;

/// <summary>
/// One replacement: <see cref="Replace"/> as the speech model writes it, and <see cref="With"/>, the
/// text to put in its place.
/// </summary>
/// <param name="Join">Whether the spaces either side of the match are removed, so "GPU slash CPU"
/// with <c>slash</c> → <c>/</c> becomes "GPU/CPU" rather than "GPU / CPU".</param>
public sealed record ReplacementRule(string Replace, string With, bool Join = false);
