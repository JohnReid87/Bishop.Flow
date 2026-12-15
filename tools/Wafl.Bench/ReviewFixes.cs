using System.Text.RegularExpressions;

namespace Wafl.Bench;

/// <summary>
/// The short way to correct a clip in <c>review</c>: instead of retyping the whole text, give just the
/// fixes, <c>wrong = right</c>, separated by semicolons (<c>Roslin = Roslyn; new get = NuGet</c>). Each
/// fix replaces whole words, ignoring case, everywhere they appear; an empty right side deletes them.
/// </summary>
internal static partial class ReviewFixes
{
    /// <summary>Whether <paramref name="answer"/> is fixes rather than the full corrected text.</summary>
    public static bool AreFixes(string answer) => answer.Contains('=');

    /// <summary>
    /// Applies the fixes in <paramref name="answer"/> to <paramref name="transcript"/>, in order.
    /// </summary>
    /// <returns>The corrected text, or an error saying which fix couldn't be applied (the text is then
    /// left as it was).</returns>
    public static (string? Text, string? Error) Apply(string transcript, string answer)
    {
        string text = transcript;
        foreach (string fix in answer.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int equals = fix.IndexOf('=');
            if (equals < 0)
            {
                return (null, $"\"{fix}\" isn't a fix: write it as wrong = right.");
            }

            string wrong = CollapseSpaces(fix[..equals]);
            string right = CollapseSpaces(fix[(equals + 1)..]);
            if (wrong.Length == 0)
            {
                return (null, $"\"{fix}\" has nothing to replace.");
            }

            var pattern = new Regex(
                $@"(?<!\w){string.Join(@"\s+", wrong.Split(' ').Select(Regex.Escape))}(?!\w)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!pattern.IsMatch(text))
            {
                return (null, $"\"{wrong}\" isn't in the text.");
            }

            text = pattern.Replace(text, right.Replace("$", "$$"));
        }

        // A deleted word leaves a double space, or a space before punctuation.
        text = SpaceBeforePunctuation().Replace(CollapseSpaces(text), "$1");
        return (text, null);
    }

    private static string CollapseSpaces(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"\s+([.,?!;:])")]
    private static partial Regex SpaceBeforePunctuation();
}
