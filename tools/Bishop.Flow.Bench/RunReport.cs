namespace Bishop.Flow.Bench;

/// <summary>One clip's outcome in a run. <see cref="Words"/> is 0 for an unreviewed clip.</summary>
internal sealed record ClipResult(
    string Id, double AudioSeconds, double Milliseconds, string? Text, string? Reference, int Errors, int Words);

/// <summary>
/// The headline figures of a run. Speed covers every clip; accuracy (<see cref="WerPercent"/>) only the
/// reviewed ones, and is null when none are reviewed.
/// </summary>
internal sealed record RunSummary(
    int Clips,
    double AudioSeconds,
    double MedianMs,
    double P95Ms,
    double MaxMs,
    double RealTimeFactor,
    int Reviewed,
    double? WerPercent)
{
    public static RunSummary From(IReadOnlyList<ClipResult> results)
    {
        double[] times = results.Select(r => r.Milliseconds).Order().ToArray();
        double audio = results.Sum(r => r.AudioSeconds);
        ClipResult[] reviewed = results.Where(r => r.Reference is not null).ToArray();
        int words = reviewed.Sum(r => r.Words);

        return new RunSummary(
            results.Count,
            audio,
            Percentile(times, 0.5),
            Percentile(times, 0.95),
            times.Length == 0 ? 0 : times[^1],
            audio == 0 ? 0 : times.Sum() / 1000 / audio,
            reviewed.Length,
            words == 0 ? null : 100.0 * reviewed.Sum(r => r.Errors) / words);
    }

    // Nearest-rank percentile of an ascending list; 0 for an empty one.
    internal static double Percentile(IReadOnlyList<double> ascending, double fraction) =>
        ascending.Count == 0 ? 0 : ascending[Math.Clamp((int)Math.Ceiling(fraction * ascending.Count) - 1, 0, ascending.Count - 1)];
}

/// <summary>A whole run, as saved to the results folder.</summary>
internal sealed record RunReport(
    DateTimeOffset RanAt,
    string Model,
    string Backend,
    bool Glossary,
    int Threads,
    string? Label,
    RunSummary Summary,
    IReadOnlyList<ClipResult> Clips);
