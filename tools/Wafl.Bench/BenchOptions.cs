namespace Wafl.Bench;

/// <summary>A mistake on the command line, reported with the usage text.</summary>
internal sealed class BenchUsageException(string message) : Exception(message);

/// <summary>The parsed command line: a command, then <c>--name value</c> options and flags.</summary>
internal sealed record BenchOptions
{
    public string Command { get; init; } = "";

    public string? ClipsFolder { get; init; }

    public string? Model { get; init; }

    public bool Glossary { get; init; }

    public int Threads { get; init; }

    /// <summary>Beam width for glossary decoding; 0 keeps the app's own.</summary>
    public int Beam { get; init; }

    public string? Label { get; init; }

    /// <summary>For <c>uncertain</c>: the confidence, in percent, under which a word counts as unsure.</summary>
    public int Below { get; init; } = 70;

    /// <summary>For <c>uncertain</c>: how many different clips a word must be unsure in.</summary>
    public int MinClips { get; init; } = 2;

    public bool All { get; init; }

    /// <summary>For <c>review</c>: review in the terminal rather than the window.</summary>
    public bool Console { get; init; }

    /// <summary>For <c>compare</c>: the one other engine to run; null runs them all.</summary>
    public string? Engine { get; init; }

    /// <summary>For <c>compare</c>: run the other engines on the GPU.</summary>
    public bool Gpu { get; init; }

    /// <summary>For <c>review</c>: a second pass over only the clips another engine disagrees on.</summary>
    public bool Disagreements { get; init; }

    public static BenchOptions Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return new BenchOptions();
        }

        var options = new BenchOptions { Command = args[0].ToLowerInvariant() };
        for (int i = 1; i < args.Count; i++)
        {
            options = args[i] switch
            {
                "--clips" => options with { ClipsFolder = Value(args, ref i) },
                "--model" => options with { Model = Value(args, ref i) },
                "--label" => options with { Label = Value(args, ref i) },
                "--threads" => options with { Threads = Number(Value(args, ref i)) },
                "--beam" => options with { Beam = Number(Value(args, ref i)) },
                "--below" => options with { Below = Percent(Value(args, ref i)) },
                "--min-clips" => options with { MinClips = Number(Value(args, ref i)) },
                "--glossary" => options with { Glossary = true },
                "--all" => options with { All = true },
                "--console" => options with { Console = true },
                "--engine" => options with { Engine = Value(args, ref i) },
                "--gpu" => options with { Gpu = true },
                "--disagreements" => options with { Disagreements = true },
                _ => throw new BenchUsageException($"Unknown option: {args[i]}"),
            };
        }

        return options;
    }

    private static string Value(IReadOnlyList<string> args, ref int i) =>
        ++i < args.Count ? args[i] : throw new BenchUsageException($"{args[i - 1]} needs a value");

    private static int Number(string text) =>
        int.TryParse(text, out int n) && n >= 0 ? n : throw new BenchUsageException($"Not a count: {text}");

    private static int Percent(string text) =>
        int.TryParse(text.TrimEnd('%'), out int n) && n is > 0 and <= 100
            ? n
            : throw new BenchUsageException($"Not a percentage from 1 to 100: {text}");
}
