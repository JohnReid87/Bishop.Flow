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
        "review" => ReviewWindowHost.Run(clips, paths, options),
        "run" => await RunCommand.RunAsync(clips, paths, resultsFolder, options),
        "uncertain" => await UncertainCommand.RunAsync(clips, paths, options),
        "results" => ResultsCommand.Run(resultsFolder),
        "clips" => ClipsCommand.Run(clips),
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

static int Usage()
{
    Console.WriteLine("""
        Benchmarks speech models on the dictation clips the app saves
        (Settings > General > Advanced > Save my dictation clips for benchmarking).

          clips                        How many clips are saved and reviewed.
          review                       Open the review window: every clip, played as you select it,
                                       the model's unsure words highlighted, and its text to correct.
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

        Any command takes --clips <folder> to use another clips folder.
        """);
    return 1;
}
