using System.Globalization;
using System.Text.RegularExpressions;

namespace Wafl.Bench;

/// <summary>
/// Word error counting for accuracy (word error rate = errors / reference words). Both texts are
/// normalised first, so case, punctuation, hyphens, filler words and digits-versus-words don't count
/// as errors: "It's 3 o'clock." and "its three o'clock" differ by one word ("it's"/"its").
/// </summary>
internal static partial class WordErrors
{
    /// <summary>
    /// The fewest word substitutions, insertions and deletions turning <paramref name="reference"/>
    /// into <paramref name="hypothesis"/>, and the reference's word count.
    /// </summary>
    public static (int Errors, int Words) Count(string reference, string hypothesis)
    {
        string[] r = Normalize(reference);
        string[] h = Normalize(hypothesis);
        int[,] d = new int[r.Length + 1, h.Length + 1];
        for (int i = 0; i <= r.Length; i++)
        {
            d[i, 0] = i;
        }

        for (int j = 0; j <= h.Length; j++)
        {
            d[0, j] = j;
        }

        for (int i = 1; i <= r.Length; i++)
        {
            for (int j = 1; j <= h.Length; j++)
            {
                int substitute = d[i - 1, j - 1] + (r[i - 1] == h[j - 1] ? 0 : 1);
                d[i, j] = Math.Min(substitute, Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1));
            }
        }

        return (d[r.Length, h.Length], r.Length);
    }

    /// <summary>
    /// Which of the model's words are wrong against <paramref name="reference"/>: substituted or extra
    /// in the closest alignment. Each word is normalised like <see cref="Count"/>, so case, punctuation
    /// and fillers don't make it wrong; a word that normalises to nothing (a filler) is never wrong.
    /// Reference words the model left out belong to no word of its own, so they aren't marked.
    /// </summary>
    public static bool[] WrongWords(string reference, IReadOnlyList<string> hypothesisWords)
    {
        string[] r = Normalize(reference);

        // Flatten the hypothesis into normalised pieces, remembering which word each came from ("3pm"
        // becomes "three pm", both owned by the one word).
        var pieces = new List<(string Text, int Word)>();
        for (int w = 0; w < hypothesisWords.Count; w++)
        {
            pieces.AddRange(Normalize(hypothesisWords[w]).Select(piece => (piece, w)));
        }

        int n = r.Length, m = pieces.Count;
        int[,] d = new int[n + 1, m + 1];
        for (int i = 0; i <= n; i++)
        {
            d[i, 0] = i;
        }

        for (int j = 0; j <= m; j++)
        {
            d[0, j] = j;
        }

        for (int i = 1; i <= n; i++)
        {
            for (int j = 1; j <= m; j++)
            {
                int substitute = d[i - 1, j - 1] + (r[i - 1] == pieces[j - 1].Text ? 0 : 1);
                d[i, j] = Math.Min(substitute, Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1));
            }
        }

        // Walk back through the cheapest alignment, marking substituted and inserted pieces' words.
        bool[] wrong = new bool[hypothesisWords.Count];
        int a = n, b = m;
        while (a > 0 || b > 0)
        {
            if (a > 0 && b > 0 && d[a, b] == d[a - 1, b - 1] + (r[a - 1] == pieces[b - 1].Text ? 0 : 1))
            {
                if (r[a - 1] != pieces[b - 1].Text)
                {
                    wrong[pieces[b - 1].Word] = true;
                }

                a--;
                b--;
            }
            else if (b > 0 && d[a, b] == d[a, b - 1] + 1)
            {
                wrong[pieces[b - 1].Word] = true;
                b--;
            }
            else
            {
                a--;
            }
        }

        return wrong;
    }

    /// <summary>Lower-cases, spells out whole numbers, strips punctuation and filler words.</summary>
    public static string[] Normalize(string text)
    {
        string t = text.ToLowerInvariant().Replace('’', '\'');
        t = Digits().Replace(t, m => long.TryParse(m.Value, CultureInfo.InvariantCulture, out long n) ? NumberWords(n) : m.Value);
        t = Hyphen().Replace(t, " ");
        t = NonWord().Replace(t, " ");
        // Strip quote apostrophes at word edges but keep contractions ("don't").
        return t.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim('\''))
            .Where(w => w.Length > 0 && w is not ("uh" or "um" or "hmm" or "mm" or "er" or "erm"))
            .ToArray();
    }

    private static readonly string[] Ones =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven",
        "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    ];

    private static readonly string[] Tens =
        ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    private static string NumberWords(long n) => n switch
    {
        < 20 => Ones[n],
        < 100 => Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : ""),
        < 1000 => Ones[n / 100] + " hundred" + (n % 100 > 0 ? " " + NumberWords(n % 100) : ""),
        < 1_000_000 => NumberWords(n / 1000) + " thousand" + (n % 1000 > 0 ? " " + NumberWords(n % 1000) : ""),
        _ => n.ToString(CultureInfo.InvariantCulture),
    };

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"[-–—]")]
    private static partial Regex Hyphen();

    [GeneratedRegex(@"[^\w' ]")]
    private static partial Regex NonWord();
}
