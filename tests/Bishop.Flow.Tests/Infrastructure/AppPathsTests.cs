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
        Assert.Equal(Path.Combine(_paths.RoamingRoot, "settings"), _paths.SettingsDirectory);
        Assert.Equal(Path.Combine(_paths.RoamingRoot, "glossary"), _paths.GlossaryDirectory);
    }

    [Fact]
    public void ModelsAndLogs_ResolveToNamedSubdirectoriesOfLocalRoot()
    {
        Assert.Equal(Path.Combine(_paths.LocalRoot, "models"), _paths.ModelsDirectory);
        Assert.Equal(Path.Combine(_paths.LocalRoot, "logs"), _paths.LogsDirectory);
    }

    [Fact]
    public void DirectoryProperties_PerformNoIo()
    {
        // Reading every directory property must not touch the filesystem.
        _ = _paths.SettingsDirectory;
        _ = _paths.GlossaryDirectory;
        _ = _paths.ModelsDirectory;
        _ = _paths.LogsDirectory;

        Assert.False(Directory.Exists(_paths.SettingsDirectory));
        Assert.False(Directory.Exists(_paths.GlossaryDirectory));
        Assert.False(Directory.Exists(_paths.ModelsDirectory));
        Assert.False(Directory.Exists(_paths.LogsDirectory));
    }

    [Fact]
    public void EnsureDirectoriesExist_CreatesEveryDirectory()
    {
        _paths.EnsureDirectoriesExist();

        Assert.True(Directory.Exists(_paths.SettingsDirectory));
        Assert.True(Directory.Exists(_paths.GlossaryDirectory));
        Assert.True(Directory.Exists(_paths.ModelsDirectory));
        Assert.True(Directory.Exists(_paths.LogsDirectory));
    }

    [Fact]
    public void CreateDefault_RootsUnderAppDataFolders()
    {
        AppPaths defaults = AppPaths.CreateDefault();

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.Equal(Path.Combine(appData, "Bishop", "Flow"), defaults.RoamingRoot);
        Assert.Equal(Path.Combine(localAppData, "Bishop", "Flow"), defaults.LocalRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
