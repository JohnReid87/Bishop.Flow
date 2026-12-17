using System.IO;
using System.Net.Http;
using Wafl.Infrastructure;
using Wafl.Transcription;

namespace Wafl.Tests.Transcription;

public sealed class ParakeetModelDownloaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"));
    private readonly AppPaths _paths;

    public ParakeetModelDownloaderTests()
    {
        _paths = new AppPaths(_root, _root);
        _paths.EnsureDirectoriesExist();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void VerifyDownload_AcceptsAMatchingFile()
    {
        var file = new ParakeetModelFile("a.onnx", 3, FakeParakeetModel.Sha256Hex("abc"));

        FluentActions.Invoking(() => ParakeetModelDownloader.VerifyDownload(file, 3, FakeParakeetModel.Sha256Hex("abc")))
            .Should().NotThrow();
    }

    [Fact]
    public void VerifyDownload_RejectsASizeMismatch()
    {
        var file = new ParakeetModelFile("tokens.txt", 10, null);

        FluentActions.Invoking(() => ParakeetModelDownloader.VerifyDownload(file, 9, FakeParakeetModel.Sha256Hex("x")))
            .Should().Throw<InvalidDataException>().WithMessage("*tokens.txt*");
    }

    [Fact]
    public void VerifyDownload_RejectsAHashMismatch()
    {
        var file = new ParakeetModelFile("a.onnx", 3, FakeParakeetModel.Sha256Hex("abc"));

        FluentActions.Invoking(() => ParakeetModelDownloader.VerifyDownload(file, 3, FakeParakeetModel.Sha256Hex("abd")))
            .Should().Throw<InvalidDataException>().WithMessage("*SHA-256*");
    }

    [Fact]
    public async Task DownloadAsync_WritesAndVerifiesEveryFile()
    {
        var (model, files) = FakeParakeetModel.Create();
        using var http = new HttpClient(new FakeParakeetModel.Handler(files));
        var downloader = new ParakeetModelDownloader(http);
        string directory = ParakeetModelDownloader.DirectoryFor(_paths, model);

        await downloader.DownloadAsync(model, directory, new Progress<long>());

        ParakeetModelDownloader.IsDownloaded(directory, model).Should().BeTrue();
        File.ReadAllText(Path.Combine(directory, "encoder.int8.onnx")).Should().Be("encoder-bytes");
        Directory.GetFiles(directory, "*.download").Should().BeEmpty();
    }

    [Fact]
    public async Task DownloadAsync_TamperedFile_ThrowsAndLeavesNothingBehind()
    {
        var (model, files) = FakeParakeetModel.Create();
        files["encoder.int8.onnx"] = "encoder-bytez"; // same length, different hash
        using var http = new HttpClient(new FakeParakeetModel.Handler(files));
        var downloader = new ParakeetModelDownloader(http);
        string directory = ParakeetModelDownloader.DirectoryFor(_paths, model);

        await FluentActions.Awaiting(() => downloader.DownloadAsync(model, directory, new Progress<long>()))
            .Should().ThrowAsync<InvalidDataException>();

        File.Exists(Path.Combine(directory, "encoder.int8.onnx")).Should().BeFalse();
        Directory.GetFiles(directory, "*.download").Should().BeEmpty();
    }

    [Fact]
    public void IsDownloaded_WrongSizeFile_IsFalse()
    {
        var (model, files) = FakeParakeetModel.Create();
        string directory = ParakeetModelDownloader.DirectoryFor(_paths, model);
        Directory.CreateDirectory(directory);
        foreach (var (name, content) in files)
        {
            File.WriteAllText(Path.Combine(directory, name), content);
        }

        ParakeetModelDownloader.IsDownloaded(directory, model).Should().BeTrue();

        File.WriteAllText(Path.Combine(directory, "tokens.txt"), "truncated");
        ParakeetModelDownloader.IsDownloaded(directory, model).Should().BeFalse();
    }

    [Fact]
    public void RemoveDamagedFiles_IntactModel_RemovesNothing()
    {
        var (model, files) = FakeParakeetModel.Create();
        string directory = WriteModelFiles(model, files);

        ParakeetModelDownloader.RemoveDamagedFiles(directory, model).Should().BeEmpty();

        ParakeetModelDownloader.IsDownloaded(directory, model).Should().BeTrue();
    }

    [Fact]
    public void RemoveDamagedFiles_SameSizeWrongHash_DeletesOnlyThatFile()
    {
        var (model, files) = FakeParakeetModel.Create();
        string directory = WriteModelFiles(model, files);
        // Same length as "encoder-bytes", so the startup size check can't see the damage.
        File.WriteAllText(Path.Combine(directory, "encoder.int8.onnx"), "encoder-bytez");

        ParakeetModelDownloader.RemoveDamagedFiles(directory, model).Should().Equal("encoder.int8.onnx");

        File.Exists(Path.Combine(directory, "encoder.int8.onnx")).Should().BeFalse();
        File.Exists(Path.Combine(directory, "tokens.txt")).Should().BeTrue();
    }

    [Fact]
    public void RemoveDamagedFiles_WrongSizeUnhashedFile_IsDeleted()
    {
        var (model, files) = FakeParakeetModel.Create();
        string directory = WriteModelFiles(model, files);
        File.WriteAllText(Path.Combine(directory, "tokens.txt"), "truncated");

        ParakeetModelDownloader.RemoveDamagedFiles(directory, model).Should().Equal("tokens.txt");
    }

    [Fact]
    public void RemoveDamagedFiles_MissingFiles_AreSkipped()
    {
        var (model, _) = FakeParakeetModel.Create();
        string directory = ParakeetModelDownloader.DirectoryFor(_paths, model);
        Directory.CreateDirectory(directory);

        ParakeetModelDownloader.RemoveDamagedFiles(directory, model).Should().BeEmpty();
    }

    private string WriteModelFiles(ParakeetModel model, Dictionary<string, string> files)
    {
        string directory = ParakeetModelDownloader.DirectoryFor(_paths, model);
        Directory.CreateDirectory(directory);
        foreach (var (name, content) in files)
        {
            File.WriteAllText(Path.Combine(directory, name), content);
        }

        return directory;
    }
}
