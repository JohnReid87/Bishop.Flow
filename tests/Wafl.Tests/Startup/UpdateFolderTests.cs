using System.IO;
using Wafl.Startup;

namespace Wafl.Tests.Startup;

public class UpdateFolderTests
{
    [Theory]
    [InlineData("")]
    [InlineData("releases")]
    [InlineData(@"C:releases")]
    [InlineData(@"\releases")]
    [InlineData(@"\\server\share")]
    [InlineData("//server/share")]
    [InlineData(@"\\?\UNC\server\share")]
    [InlineData(@"\\?\C:\releases")]
    [InlineData("https://example.org")]
    public void RejectsNonLocalOrRelativePaths(string path) =>
        VelopackUpdateSource.LocalFolder(path).Should().BeNull();

    [Fact]
    public void AcceptsLocalFolder() =>
        VelopackUpdateSource.LocalFolder(AppContext.BaseDirectory)!.FullName.Should().Be(AppContext.BaseDirectory);

    [Fact]
    public void RejectsMissingFolder() =>
        VelopackUpdateSource.LocalFolder(Path.Combine(AppContext.BaseDirectory, Path.GetRandomFileName())).Should().BeNull();
}
