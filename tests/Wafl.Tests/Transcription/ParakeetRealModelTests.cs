using System.IO;
using System.Runtime.InteropServices;
using Wafl.Infrastructure;
using Wafl.Transcription;
using Wafl.Tray;

namespace Wafl.Tests.Transcription;

/// <summary>
/// Runs the real Parakeet model. Skipped unless the model has been downloaded (by running the app
/// once): its weights are hard-linked, not copied, into a temporary folder, so the test never writes
/// into the installed model folder. The GPU test also needs the GPU runtime beside the test exe,
/// which a normal build doesn't have, so it runs only when that's been set up by hand.
/// </summary>
public sealed class ParakeetRealModelTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task SetGlossaryAsync_SwapsLive_AndDictationKeepsWorkingDuringTheSwap()
    {
        AppPaths paths = LinkInstalledModel(ParakeetModel.Cpu);
        byte[] clip = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "nuget-roslyn.wav"));
        using var service = new ParakeetTranscriptionService(new NullStatusReporter(), paths, ParakeetModel.Cpu, 4);
        await service.WarmUpAsync().WaitAsync(Timeout, TestContext.Current.CancellationToken);
        service.IsReady.Should().BeTrue();

        // Without a glossary the model mishears both terms ("new get", "Roslin").
        (await service.TranscribeAsync(clip)).Should().NotContain("NuGet").And.NotContain("Roslyn");

        // On: a press made while the new recognizer is still building is served by the old one.
        Task<bool> swapOn = service.SetGlossaryAsync(["NuGet", "Roslyn"]);
        (await service.TranscribeAsync(clip).WaitAsync(Timeout, TestContext.Current.CancellationToken)).Should().NotBeNullOrWhiteSpace();
        (await swapOn.WaitAsync(Timeout, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await service.TranscribeAsync(clip)).Should().Contain("NuGet").And.Contain("Roslyn");

        // Off, then on again: every swap releases its locks.
        (await service.SetGlossaryAsync([]).WaitAsync(Timeout, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await service.TranscribeAsync(clip)).Should().NotContain("NuGet");
        (await service.SetGlossaryAsync(["NuGet", "Roslyn"]).WaitAsync(Timeout, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await service.TranscribeAsync(clip)).Should().Contain("NuGet");
    }

    [Fact]
    public async Task TakeLastWords_ScoresTheLastTranscriptionOnce_AndNotAcrossAGlossarySwap()
    {
        AppPaths paths = LinkInstalledModel(ParakeetModel.Cpu);
        byte[] clip = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "nuget-roslyn.wav"));
        using var service = new ParakeetTranscriptionService(new NullStatusReporter(), paths, ParakeetModel.Cpu, 4);
        await service.WarmUpAsync().WaitAsync(Timeout, TestContext.Current.CancellationToken);
        service.TakeLastWords().Should().BeNull(); // nothing transcribed yet

        string? text = await service.TranscribeAsync(clip);
        IReadOnlyList<ScoredWord>? words = service.TakeLastWords();

        words.Should().NotBeNullOrEmpty();
        string.Join(" ", words!.Select(word => word.Text)).Should().Be(text!.TrimEnd('.'));
        words.Should().OnlyContain(word => word.Confidence > 0 && word.Confidence <= 1);
        service.TakeLastWords().Should().BeNull(); // read once

        // A glossary swap disposes the recognizer the kept decode belongs to, so it's let go too.
        await service.TranscribeAsync(clip);
        (await service.SetGlossaryAsync(["NuGet"]).WaitAsync(Timeout, TestContext.Current.CancellationToken)).Should().BeTrue();
        service.TakeLastWords().Should().BeNull();
    }

    [Fact]
    public async Task GpuModel_TranscribesOnCuda_WithAndWithoutTheGlossary()
    {
        Assert.SkipUnless(GpuRuntime.IsAvailable, "The GPU runtime isn't active in the test process.");
        AppPaths paths = LinkInstalledModel(ParakeetModel.Gpu);
        byte[] clip = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "nuget-roslyn.wav"));
        using var service = new ParakeetTranscriptionService(new NullStatusReporter(), paths, ParakeetModel.Gpu, 4);
        await service.WarmUpAsync().WaitAsync(Timeout, TestContext.Current.CancellationToken);

        service.IsReady.Should().BeTrue();
        (await service.BackendDescription).Should().Be("NVIDIA GPU (CUDA)");
        (await service.TranscribeAsync(clip)).Should().NotBeNullOrWhiteSpace();

        (await service.SetGlossaryAsync(["NuGet", "Roslyn"]).WaitAsync(Timeout, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await service.TranscribeAsync(clip)).Should().Contain("NuGet").And.Contain("Roslyn");
    }

    private AppPaths LinkInstalledModel(ParakeetModel model)
    {
        AppPaths installed = AppPaths.CreateDefault();
        string source = ParakeetTranscriptionService.ResolveModelDirectory(installed, model);
        Assert.SkipUnless(
            ParakeetTranscriptionService.IsDownloaded(source, model),
            $"The {model.Id} model isn't downloaded at {source}; run the app once to fetch it.");

        var paths = new AppPaths(_root, _root);
        string target = ParakeetTranscriptionService.ResolveModelDirectory(paths, model);
        Directory.CreateDirectory(target);
        foreach (string file in model.Files.Select(f => f.Name))
        {
            bool linked = CreateHardLink(Path.Combine(target, file), Path.Combine(source, file), IntPtr.Zero);
            Assert.SkipUnless(linked, $"Couldn't hard-link {file} into the temp folder (another volume?).");
        }

        return paths;
    }

    private sealed class NullStatusReporter : IStatusReporter
    {
        public void Report(TrayIconState state)
        {
            // The tray icon isn't under test here.
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);
}
