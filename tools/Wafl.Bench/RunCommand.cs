using System.Diagnostics;
using System.Text.Json;
using Wafl.Clips;
using Wafl.Infrastructure;
using Wafl.Settings;
using Wafl.Transcription;
using Wafl.Tray;

namespace Wafl.Bench;

/// <summary>
/// <c>run</c>: transcribes every saved clip with the app's own <see cref="ParakeetTranscriptionService"/>
/// (so the result reflects the code as shipped), then reports speed over all clips and accuracy over
/// the reviewed ones, and saves the report to the results folder.
/// </summary>
internal static class RunCommand
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static async Task<int> RunAsync(ClipLibrary library, AppPaths paths, string resultsFolder, BenchOptions options)
    {
        IReadOnlyList<(string Id, SavedClip Clip)> clips = library.List();
        if (clips.Count == 0)
        {
            Console.WriteLine($"No clips in {library.DirectoryPath}.");
            return 1;
        }

        (ParakeetTranscriptionService? loaded, ParakeetModel model, int threads) = await LoadAsync(paths, options);
        if (loaded is null)
        {
            return 1;
        }

        using ParakeetTranscriptionService service = loaded;
        string backend = await service.BackendDescription;
        Console.WriteLine($"Running on {backend}, {clips.Count} clips.");

        // One untimed pass first: the first transcription pays one-off start-up costs (on the GPU, kernel
        // selection) that a dictation in the running app never sees.
        await service.TranscribeAsync(library.ReadAudio(clips[0].Id));

        var results = new List<ClipResult>();
        foreach ((string id, SavedClip clip) in clips)
        {
            byte[] audio = library.ReadAudio(id);
            long started = Stopwatch.GetTimestamp();
            string? text = await service.TranscribeAsync(audio);
            double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

            string? reference = clip.ScoredReference();
            (int errors, int words) = reference is null ? (0, 0) : WordErrors.Count(reference, text ?? "");
            results.Add(new ClipResult(id, clip.AudioSeconds, ms, text, reference, errors, words));
            Console.WriteLine(
                $"  {id}  {clip.AudioSeconds,5:F1} s  {ms,7:F0} ms" +
                (reference is null ? "" : $"  {errors}/{words} wrong"));
        }

        var report = new RunReport(
            DateTimeOffset.Now, model.Id, backend, options.Glossary, threads, options.Label,
            RunSummary.From(results), results);
        Directory.CreateDirectory(resultsFolder);
        string path = Path.Combine(resultsFolder, $"{report.RanAt:yyyyMMdd-HHmmss}-{model.Id}.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, Json));

        Console.WriteLine();
        ResultsCommand.PrintTable([report]);
        Console.WriteLine($"Saved to {path}");
        return 0;
    }

    /// <summary>
    /// Loads the model the options ask for (the app's own pick by default), with the glossary and beam
    /// width they set, through the app's <see cref="ParakeetTranscriptionService"/>. The service is null
    /// when the model didn't load; the reason has been printed.
    /// </summary>
    internal static async Task<(ParakeetTranscriptionService? Service, ParakeetModel Model, int Threads)> LoadAsync(
        AppPaths paths, BenchOptions options)
    {
        ParakeetModel model = options.Model is null
            ? SpeechModels.Default
            : SpeechModels.Find(options.Model)
              ?? throw new BenchUsageException(
                  $"No model '{options.Model}' on this machine. Offered: {string.Join(", ", SpeechModels.All.Select(m => m.Id))}");
        int threads = ParakeetTranscriptionService.ResolveInferenceThreads(options.Threads, ProcessorTopology.PerformanceCoreCount());
        IReadOnlyList<string> glossary = options.Glossary ? new GlossaryStore(paths).Load().Terms : [];

        int beam = options.Beam > 0 ? options.Beam : ParakeetTranscriptionService.BeamWidthFor(model);
        var service = new ParakeetTranscriptionService(
            new NoStatus(), paths, model, threads, glossary, beamWidth: beam);
        Console.WriteLine($"Loading {model.Id}{(options.Glossary ? $" with the glossary ({glossary.Count} terms, beam {beam})" : "")}…");
        await service.WarmUpAsync();
        if (!service.IsReady)
        {
            Console.Error.WriteLine("The model didn't load; see the messages above.");
            service.Dispose();
            return (null, model, threads);
        }

        return (service, model, threads);
    }

    private sealed class NoStatus : IStatusReporter
    {
        public void Report(TrayIconState state)
        {
            // The bench has no tray to update.
        }
    }
}
