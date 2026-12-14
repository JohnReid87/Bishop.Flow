using System.IO;
using System.Runtime.InteropServices;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Transcription;
using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests.Transcription;

/// <summary>
/// Runs the real Parakeet model through a live glossary swap. Skipped unless the model has been
/// downloaded (by running the app once): the 650 MB of weights are hard-linked, not copied, into a
/// temporary folder, so the test never writes into the installed model folder.
/// </summary>
public sealed class ParakeetRealModelTests : IDisposable
{
    private static readonly string[] ModelFiles = ["encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt"];
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "bishop-flow-tests", Guid.NewGuid().ToString("N"));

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
        AppPaths paths = LinkInstalledModel();
        byte[] clip = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "nuget-roslyn.wav"));
        using var service = new ParakeetTranscriptionService(new NullStatusReporter(), paths, ParakeetModel.Unified, 4);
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

    private AppPaths LinkInstalledModel()
    {
        AppPaths installed = AppPaths.CreateDefault();
        string source = ParakeetTranscriptionService.ResolveModelDirectory(installed, ParakeetModel.Unified);
        Assert.SkipUnless(
            ModelFiles.All(f => File.Exists(Path.Combine(source, f))),
            $"The Parakeet model isn't downloaded at {source}; run the app once to fetch it.");

        var paths = new AppPaths(_root, _root);
        string target = ParakeetTranscriptionService.ResolveModelDirectory(paths, ParakeetModel.Unified);
        Directory.CreateDirectory(target);
        foreach (string file in ModelFiles)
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
