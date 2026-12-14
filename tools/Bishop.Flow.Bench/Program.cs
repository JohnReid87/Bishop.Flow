using Bishop.Flow.Bench;
using Bishop.Flow.Clips;
using Bishop.Flow.Infrastructure;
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
    // The same GPU runtime the app uses, if it has been downloaded (Settings > GPU).
    Bishop.Flow.Transcription.GpuRuntime.Activate(Bishop.Flow.Transcription.GpuRuntime.DirectoryFor(paths));
    var clips = new ClipLibrary(options.ClipsFolder ?? paths.ClipsDirectory);
    string resultsFolder = Path.Combine(paths.LocalRoot, "bench");

    return options.Command switch
    {
        "review" => ReviewCommand.Run(clips, options.All),
        "run" => await RunCommand.RunAsync(clips, paths, resultsFolder, options),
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
        (Settings > Advanced > Save my dictation clips for benchmarking).

          clips                        How many clips are saved and reviewed.
          review [--all]               Listen to each unreviewed clip and confirm or correct its text.
                                       --all includes clips already reviewed.
          run [--model <id>] [--glossary] [--beam <n>] [--threads <n>] [--label <text>]
                                       Transcribe every clip and report speed, and accuracy on the
                                       reviewed ones. Defaults to the model the app would pick.
                                       --beam sets the glossary's beam width (the app uses 2 on
                                       the GPU, 4 on the CPU).
          results                      Compare past runs.

        Any command takes --clips <folder> to use another clips folder.
        """);
    return 1;
}
