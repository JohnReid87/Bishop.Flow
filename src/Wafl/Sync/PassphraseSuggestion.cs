using System.IO;
using System.Security.Cryptography;

namespace Wafl.Sync;

/// <summary>
/// Suggest one: four words picked at random from the EFF long word list (7,776 words, so about 51 bits),
/// which is easier to type on another PC than the same strength in random characters.
/// </summary>
internal static class PassphraseSuggestion
{
    public const int WordCount = 4;

    private static readonly Lazy<string[]> Words = new(LoadWords);

    /// <summary>The word list, one word per line, embedded in the app.</summary>
    internal static IReadOnlyList<string> List => Words.Value;

    /// <summary>A new suggestion: <see cref="WordCount"/> words joined by spaces.</summary>
    public static string Next() => Next(RandomNumberGenerator.GetInt32);

    /// <summary>With the random choice passed in (it's given the list's length), for tests.</summary>
    internal static string Next(Func<int, int> pick) =>
        string.Join(' ', Enumerable.Range(0, WordCount).Select(_ => Words.Value[pick(Words.Value.Length)]));

    private static string[] LoadWords()
    {
        using Stream stream = typeof(PassphraseSuggestion).Assembly.GetManifestResourceStream("Wafl.Sync.PassphraseWords.txt")
            ?? throw new InvalidOperationException("The passphrase word list isn't in the app.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
