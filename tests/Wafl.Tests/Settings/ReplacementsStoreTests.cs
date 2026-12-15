using System.IO;
using Wafl.Infrastructure;
using Wafl.Settings;

namespace Wafl.Tests.Settings;

public class ReplacementsStoreTests : IDisposable
{
    private readonly string _root;
    private readonly AppPaths _paths;
    private readonly ReplacementsStore _store;

    public ReplacementsStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(Path.Combine(_root, "roaming"), Path.Combine(_root, "local"));
        _paths.EnsureDirectoriesExist();
        _store = new ReplacementsStore(_paths);
    }

    [Fact]
    public void FilePath_IsReplacementsJsonUnderItsDirectory()
    {
        _store.FilePath.Should().Be(Path.Combine(_paths.ReplacementsDirectory, "replacements.json"));
    }

    [Fact]
    public void Load_MissingFile_ReturnsTheDefaultRuleAndWritesItOut()
    {
        Replacements result = _store.Load();

        result.Rules.Should().Equal(new ReplacementRule("C sharp", "C#"));
        File.Exists(_store.FilePath).Should().BeTrue();
    }

    [Fact]
    public void Load_RuleSavedBeforeJoin_LoadsWithoutJoin()
    {
        File.WriteAllText(_store.FilePath, """{ "Rules": [ { "Replace": "slash", "With": "/" } ] }""");

        _store.Load().Rules.Should().Equal(new ReplacementRule("slash", "/", Join: false));
    }

    [Fact]
    public void SaveThenLoad_KeepsJoin()
    {
        _store.Save(new Replacements { Rules = [new("slash", "/", Join: true)] });

        _store.Load().Rules.Should().Equal(new ReplacementRule("slash", "/", Join: true));
    }

    [Fact]
    public void Load_CorruptFile_ReturnsTheDefaults()
    {
        File.WriteAllText(_store.FilePath, "{ not json");

        _store.Load().Rules.Should().Equal(new ReplacementRule("C sharp", "C#"));
    }

    [Fact]
    public void SaveThenLoad_RoundTripsTheRules()
    {
        _store.Save(new Replacements { Rules = [new("waffle", "Wafl"), new("velo pack", "Velopack")] });

        _store.Load().Rules.Should().Equal(new ReplacementRule("waffle", "Wafl"), new ReplacementRule("velo pack", "Velopack"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
