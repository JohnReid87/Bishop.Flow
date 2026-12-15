using System.IO;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Wafl.Transcription;
using ICSharpCode.SharpZipLib.BZip2;

namespace Wafl.Tests.Transcription;

public sealed class GpuRuntimeDownloaderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wafl-gpu-runtime-").FullName;
    private readonly Dictionary<string, byte[]> _served = [];

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Target => Path.Combine(_root, "build-2");

    [Fact]
    public async Task Install_TakesTheWantedFilesFromZipAndTarBz2_FlattenedIntoTheFolder()
    {
        GpuRuntimeArchive[] archives =
        [
            Serve("https://example.test/cuda.zip", Zip(("bin/x64/cudart.dll", "a"), ("bin/x64/cudnn_ops64_9.dll", "b"), ("readme.txt", "skip"))),
            Serve("https://example.test/sherpa.tar.bz2", TarBz2(("sherpa/lib/sherpa.dll", "c"), ("sherpa/bin/tool.exe", "skip"))),
        ];
        archives[0] = archives[0] with { Files = ["cudart.dll", "cudnn*64_9.dll"] };
        archives[1] = archives[1] with { Files = ["sherpa.dll"] };

        await Downloader(archives, ["cudart.dll", "sherpa.dll"]).InstallAsync(Target, null, TestContext.Current.CancellationToken);

        Directory.GetFiles(Target).Select(Path.GetFileName).Should().BeEquivalentTo("cudart.dll", "cudnn_ops64_9.dll", "sherpa.dll");
        File.ReadAllText(Path.Combine(Target, "sherpa.dll")).Should().Be("c");
        Directory.Exists(Target + ".partial").Should().BeFalse();
    }

    [Fact]
    public async Task Install_ReportsProgressUpToTheTotal()
    {
        GpuRuntimeArchive archive = Serve("https://example.test/a.zip", Zip(("a.dll", "data")), "a.dll");
        var reports = new List<GpuRuntimeProgress>();
        var downloader = Downloader([archive], ["a.dll"]);

        await downloader.InstallAsync(Target, new SyncProgress(reports.Add), TestContext.Current.CancellationToken);

        reports.Select(r => r.Bytes).Should().NotBeEmpty().And.BeInAscendingOrder();
        reports[^1].Bytes.Should().Be(downloader.DownloadBytes);
    }

    [Fact]
    public async Task Install_SaysWhenEachArchiveIsUnpacking()
    {
        GpuRuntimeArchive first = Serve("https://example.test/a.zip", Zip(("a.dll", "data")), "a.dll");
        GpuRuntimeArchive second = Serve("https://example.test/b.zip", Zip(("b.dll", "more data")), "b.dll");
        var reports = new List<GpuRuntimeProgress>();

        await Downloader([first, second], ["a.dll", "b.dll"])
            .InstallAsync(Target, new SyncProgress(reports.Add), TestContext.Current.CancellationToken);

        // Downloading the first, unpacking it at its full size, then the same for the second.
        reports.Where(r => r.Installing).Should().Equal(
            new GpuRuntimeProgress(first.SizeBytes, true),
            new GpuRuntimeProgress(first.SizeBytes + second.SizeBytes, true));
        reports[^1].Installing.Should().BeTrue();
        reports.SkipWhile(r => !r.Installing).Skip(1).First().Installing.Should().BeFalse("the second download moves again");
    }

    [Fact]
    public async Task Install_HashMismatch_ThrowsAndLeavesTheInstalledRuntimeAlone()
    {
        Directory.CreateDirectory(Target);
        File.WriteAllText(Path.Combine(Target, "a.dll"), "old");
        GpuRuntimeArchive archive = Serve("https://example.test/a.zip", Zip(("a.dll", "new")), "a.dll") with { Sha256 = new string('0', 64) };

        Func<Task> install = () => Downloader([archive], ["a.dll"]).InstallAsync(Target, null, TestContext.Current.CancellationToken);

        await install.Should().ThrowAsync<InvalidDataException>().WithMessage("*SHA-256*");
        File.ReadAllText(Path.Combine(Target, "a.dll")).Should().Be("old");
        Directory.Exists(Target + ".partial").Should().BeFalse();
    }

    [Fact]
    public async Task Install_WrongSize_Throws()
    {
        GpuRuntimeArchive archive = Serve("https://example.test/a.zip", Zip(("a.dll", "x")), "a.dll");
        archive = archive with { SizeBytes = archive.SizeBytes + 1 };

        Func<Task> install = () => Downloader([archive], ["a.dll"]).InstallAsync(Target, null, TestContext.Current.CancellationToken);

        await install.Should().ThrowAsync<InvalidDataException>().WithMessage("*bytes*");
        Directory.Exists(Target).Should().BeFalse();
    }

    [Fact]
    public async Task Install_ArchiveWithoutARequiredFile_Throws()
    {
        GpuRuntimeArchive archive = Serve("https://example.test/a.zip", Zip(("a.dll", "x")), "a.dll");

        Func<Task> install = () => Downloader([archive], ["a.dll", "b.dll"]).InstallAsync(Target, null, TestContext.Current.CancellationToken);

        await install.Should().ThrowAsync<InvalidDataException>().WithMessage("*b.dll*");
        Directory.Exists(Target).Should().BeFalse();
    }

    [Fact]
    public async Task Install_HttpFailure_Throws_AndCleansUp()
    {
        var archive = new GpuRuntimeArchive("https://example.test/missing.zip", 1, new string('0', 64), ["a.dll"]);

        Func<Task> install = () => Downloader([archive], ["a.dll"]).InstallAsync(Target, null, TestContext.Current.CancellationToken);

        await install.Should().ThrowAsync<HttpRequestException>();
        Directory.Exists(Target + ".partial").Should().BeFalse();
    }

    [Fact]
    public async Task Install_Cancelled_Throws_AndCleansUp()
    {
        GpuRuntimeArchive archive = Serve("https://example.test/a.zip", Zip(("a.dll", "x")), "a.dll");
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        Func<Task> install = () => Downloader([archive], ["a.dll"]).InstallAsync(Target, null, cancel.Token);

        await install.Should().ThrowAsync<OperationCanceledException>();
        Directory.Exists(Target + ".partial").Should().BeFalse();
        Directory.Exists(Target).Should().BeFalse();
    }

    [Fact]
    public async Task Install_RemovesOtherBuildsBesideIt()
    {
        string old = Path.Combine(_root, "build-1");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "a.dll"), "old build");
        GpuRuntimeArchive archive = Serve("https://example.test/a.zip", Zip(("a.dll", "x")), "a.dll");

        await Downloader([archive], ["a.dll"]).InstallAsync(Target, null, TestContext.Current.CancellationToken);

        Directory.GetDirectories(_root).Should().Equal(Target);
    }

    [Fact]
    public void Archives_ProvideEveryRequiredFile_AndAddUpToTheDownloadSize()
    {
        foreach (string file in GpuRuntime.RequiredFiles)
        {
            GpuRuntimeDownloader.Archives.Should().Contain(
                a => a.Files.Any(p => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(p, file)), file);
        }

        GpuRuntimeDownloader.Archives.Should().OnlyContain(a => a.Url.StartsWith("https://") && a.Sha256.Length == 64);
        new GpuRuntimeDownloader(new HttpClient()).DownloadBytes.Should().Be(GpuRuntimeDownloader.Archives.Sum(a => a.SizeBytes));
    }

    private GpuRuntimeDownloader Downloader(IReadOnlyList<GpuRuntimeArchive> archives, IReadOnlyList<string> required) =>
        new(new HttpClient(new FakeHandler(_served)), archives, required);

    private GpuRuntimeArchive Serve(string url, byte[] content, params string[] files)
    {
        _served[url] = content;
        return new GpuRuntimeArchive(url, content.Length, Convert.ToHexString(SHA256.HashData(content)), files);
    }

    private static byte[] Zip(params (string Name, string Text)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string text) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        }

        return buffer.ToArray();
    }

    private static byte[] TarBz2(params (string Name, string Text)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var bzip2 = new BZip2OutputStream(buffer) { IsStreamOwner = false })
        using (var tar = new TarWriter(bzip2, leaveOpen: true))
        {
            foreach ((string name, string text) in entries)
            {
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name)
                {
                    DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)),
                });
            }
        }

        return buffer.ToArray();
    }

    private sealed class SyncProgress(Action<GpuRuntimeProgress> report) : IProgress<GpuRuntimeProgress>
    {
        public void Report(GpuRuntimeProgress value) => report(value);
    }

    private sealed class FakeHandler(Dictionary<string, byte[]> served) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(served.TryGetValue(request.RequestUri!.ToString(), out byte[]? body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
