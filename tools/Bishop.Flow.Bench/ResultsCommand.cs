using System.Text.Json;

namespace Bishop.Flow.Bench;

/// <summary><c>results</c>: past runs side by side, oldest first.</summary>
internal static class ResultsCommand
{
    public static int Run(string resultsFolder)
    {
        List<RunReport> reports = Directory.Exists(resultsFolder)
            ? Directory.GetFiles(resultsFolder, "*.json")
                .Order(StringComparer.Ordinal)
                .Select(Read)
                .OfType<RunReport>()
                .ToList()
            : [];
        if (reports.Count == 0)
        {
            Console.WriteLine("No runs yet. Try: bench.ps1 run");
            return 0;
        }

        PrintTable(reports);
        return 0;
    }

    /// <summary>Prints one row per run: what ran, then speed and accuracy.</summary>
    public static void PrintTable(IReadOnlyList<RunReport> reports)
    {
        Console.WriteLine($"{"When",-16} {"Model",-24} {"Backend",-20} {"Label",-16} {"Clips",5} {"Median",8} {"p95",8} {"Max",8} {"RTF",6} {"WER",13}");
        foreach (RunReport r in reports)
        {
            RunSummary s = r.Summary;
            string model = r.Model + (r.Glossary ? " +gloss" : "");
            string wer = s.WerPercent is double w ? $"{w:F2}% ({s.Reviewed})" : "—";
            Console.WriteLine(
                $"{r.RanAt:yyyy-MM-dd HH:mm} {Cut(model, 24),-24} {Cut(r.Backend, 20),-20} {Cut(r.Label ?? "", 16),-16} " +
                $"{s.Clips,5} {s.MedianMs,6:F0}ms {s.P95Ms,6:F0}ms {s.MaxMs,6:F0}ms {s.RealTimeFactor,6:F3} {wer,13}");
        }
    }

    private static string Cut(string text, int width) => text.Length <= width ? text : text[..(width - 1)] + "…";

    private static RunReport? Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<RunReport>(File.ReadAllText(path), RunCommand.Json);
        }
        catch (JsonException)
        {
            Console.Error.WriteLine($"Skipping unreadable results file {path}");
            return null;
        }
    }
}
