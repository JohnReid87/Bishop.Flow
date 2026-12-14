using System.IO;
using Bishop.Flow.Infrastructure;

namespace Bishop.Flow.Tests.Infrastructure;

public class AppPathsTests : IDisposable
{
    private readonly string _root;
    private readonly AppPaths _paths;

    public AppPathsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "bishop-flow-tests", Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(Path.Combine(_root, "roaming"), Path.Combine(_root, "local"));
    }

    [Fact]
    public void SettingsAndGlossary_ResolveToNamedSubdirectoriesOfRoamingRoot()
    {
        _paths.SettingsDirectory.Should().Be(Path.Combine(_paths.RoamingRoot, "settings"));
        _paths.GlossaryDirectory.Should().Be(Path.Combine(_paths.RoamingRoot, "glossary"));
    }

    [Fact]
    public void ModelsAndLogs_ResolveToNamedSubdirectoriesOfLocalRoot()
    {
        _paths.ModelsDirectory.Should().Be(Path.Combine(_paths.LocalRoot, "models"));
        _paths.LogsDirectory.Should().Be(Path.Combine(_paths.LocalRoot, "logs"));
        _paths.ClipsDirectory.Should().Be(Path.Combine(_paths.LocalRoot, "clips"));
        _paths.GpuRuntimeDirectory.Should().Be(Path.Combine(_paths.LocalRoot, "gpu-runtime"));
    }

    [Fact]
    public void EnsureDirectoriesExist_LeavesTheClipsFolderUntilAClipIsSaved()
    {
        _paths.EnsureDirectoriesExist();

        // It only appears once the user switches clip saving on and dictates.
        Directory.Exists(_paths.ClipsDirectory).Should().BeFalse();
    }

    [Fact]
    public void DirectoryProperties_PerformNoIo()
    {
        // Reading every directory property must not touch the filesystem.
        _ = _paths.SettingsDirectory;
        _ = _paths.GlossaryDirectory;
        _ = _paths.ModelsDirectory;
        _ = _paths.LogsDirectory;

        Directory.Exists(_paths.SettingsDirectory).Should().BeFalse();
        Directory.Exists(_paths.GlossaryDirectory).Should().BeFalse();
        Directory.Exists(_paths.ModelsDirectory).Should().BeFalse();
        Directory.Exists(_paths.LogsDirectory).Should().BeFalse();
    }

    [Fact]
    public void EnsureDirectoriesExist_CreatesEveryDirectory()
    {
        _paths.EnsureDirectoriesExist();

        Directory.Exists(_paths.SettingsDirectory).Should().BeTrue();
        Directory.Exists(_paths.GlossaryDirectory).Should().BeTrue();
        Directory.Exists(_paths.ModelsDirectory).Should().BeTrue();
        Directory.Exists(_paths.LogsDirectory).Should().BeTrue();
    }

    [Fact]
    public void CreateDefault_RootsUnderAppDataFolders()
    {
        AppPaths defaults = AppPaths.CreateDefault();

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        defaults.RoamingRoot.Should().Be(Path.Combine(appData, "Bishop", "Flow"));
        defaults.LocalRoot.Should().Be(Path.Combine(localAppData, "Bishop", "Flow"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
