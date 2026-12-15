using Wafl.Bench;
using Wafl.Clips;
using Wafl.Infrastructure;
using Serilog;

// Warnings and errors from the app's own code (model load failures and the like) reach the console.
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Warning()
    .WriteTo.Console(outputTemplate: "{Level:u3}: {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

try
{
    var options = BenchOptions.Parse(args);
    AppPaths paths = AppPaths.CreateDefault();
    // The same GPU runtime the app uses, if it has been downloaded (Settings > General > Speech model).
    Wafl.Transcription.GpuRuntime.Activate(Wafl.Transcription.GpuRuntime.DirectoryFor(paths));
    var clips = new ClipLibrary(options.ClipsFolder ?? paths.ClipsDirectory);
    string resultsFolder = Path.Combine(paths.LocalRoot, "bench");

    return options.Command switch
    {
        "review" when options.Console => ReviewCommand.Run(clips, options.All),
        "review" => WindowHost.RunReview(clips, paths, options),
        "" or "home" => WindowHost.Run(() => new BenchWindow(clips, paths, resultsFolder, options)),
        "run" => await RunCommand.RunAsync(clips, paths, resultsFolder, options),
        "uncertain" => await UncertainCommand.RunAsync(clips, paths, options),
        "compare" => await CompareCommand.RunAsync(clips, resultsFolder, options),
        "results" => ResultsCommand.Run(resultsFolder),
        "clips" => ClipsCommand.Run(clips),
        "help" => Usage(0),
        _ => Usage(),
    };
}
catch (BenchUsageException ex)
{
    Console.Error.WriteLine(ex.Message);
    return Usage();
}
finally
{
    await Log.CloseAndFlushAsync();
}

static int Usage(int exitCode = 1)
{
    Console.WriteLine("""
        Benchmarks speech models on the dictation clips the app saves
        (Settings > General > Advanced > Save my dictation clips for benchmarking).

          (no command)                 Open the bench window: every command below as a button.

          clips                        How many clips are saved and reviewed.
          review                       Open the review window: every clip, played as you select it,
                                       the model's unsure words highlighted, and its text to correct.
          review --disagreements       A second pass after compare: only the clips another engine
                                       disagrees on, with its version beside yours to choose from.
                                       Mark a mumble or made-up word Unclear to leave it out of scores.
          review --console [--all]     Review in the terminal instead: confirm or correct each
                                       unreviewed clip, in full or as fixes: Roslin = Roslyn; new get = NuGet.
                                       --all includes clips already reviewed.
          run [--model <id>] [--glossary] [--beam <n>] [--threads <n>] [--label <text>]
                                       Transcribe every clip and report speed, and accuracy on the
                                       reviewed ones. Defaults to the model the app would pick.
                                       --beam sets the glossary's beam width (the app uses 2 on
                                       the GPU, 4 on the CPU).
          results                      Compare past runs.
          uncertain [--model <id>] [--glossary] [--below <percent>] [--min-clips <n>]
                                       Score how sure the model is of each word, and list the words
                                       replacement suggestions would offer (under 70% in 2+ clips and
                                       in half their uses, by default). With reviewed clips, also how
                                       well low confidence finds real mistakes, and the ones it misses.
                                       Real words (by the Windows spell checker) and single letters
                                       are listed apart, as left out.

          compare [--engine <id>] [--threads <n>] [--gpu]
                                       Run other speech engines (cohere, qwen3, parakeet-v2) over every
                                       clip, downloading their models the first time, then score every
                                       engine, the app's included, on the reviewed clips.

        Any command takes --clips <folder> to use another clips folder.
        """);
    return exitCode;
}
