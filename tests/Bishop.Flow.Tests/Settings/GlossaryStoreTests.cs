using System.IO;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Settings;

namespace Bishop.Flow.Tests.Settings;

public class GlossaryStoreTests : IDisposable
{
    // Hard-coded so the "falls back to defaults" tests verify observable content rather than
    // comparing result.Terms to Glossary.DefaultTerms (both derive from the same static field,
    // which makes such an assertion tautological and unable to catch a blanked default term).
    private static readonly string[] ExpectedDefaultTerms =
    [
        ".NET", "MediatR", "CQRS", "EF Core", "DbContext", "Kestrel", "Serilog",
        "Dapper", "Polly", "vertical slice", "dependency injection", "middleware",
        "Blazor", "Razor", "NuGet", "Roslyn", "LINQ", "xUnit",
    ];

    private readonly string _root;
    private readonly AppPaths _paths;
    private readonly GlossaryStore _store;

    public GlossaryStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "bishop-flow-tests", Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(Path.Combine(_root, "roaming"), Path.Combine(_root, "local"));
        _paths.EnsureDirectoriesExist();
        _store = new GlossaryStore(_paths);
    }

    [Fact]
    public void FilePath_IsGlossaryJsonUnderGlossaryDirectory()
    {
        _store.FilePath.Should().Be(Path.Combine(_paths.GlossaryDirectory, "glossary.json"));
    }

    [Fact]
    public void Load_MissingFile_ReturnsSeededDefaultsAndWritesThemOut()
    {
        Glossary result = _store.Load();

        result.Terms.Should().Equal(ExpectedDefaultTerms);
        // A missing file is written out so the user has something to edit next time.
        File.Exists(_store.FilePath).Should().BeTrue();
    }

    [Fact]
    public void Load_CorruptFile_ReturnsSeededDefaultsAndLeavesFileInPlace()
    {
        File.WriteAllText(_store.FilePath, "{ this is not valid json");

        Glossary result = _store.Load();

        result.Terms.Should().Equal(ExpectedDefaultTerms);
        // The user's (broken) file is preserved so they can repair it rather than silently lose it.
        File.ReadAllText(_store.FilePath).Should().Be("{ this is not valid json");
    }

    [Fact]
    public void SaveThenLoad_RoundTripsTerms()
    {
        var saved = new Glossary { Terms = ["MediatR", "CQRS", "vertical slice"] };

        _store.Save(saved);
        Glossary result = _store.Load();

        result.Terms.Should().Equal(new[] { "MediatR", "CQRS", "vertical slice" });
    }

    [Fact]
    public void Save_WritesHumanReadableIndentedJson()
    {
        _store.Save(new Glossary { Terms = ["Kestrel"] });

        string json = File.ReadAllText(_store.FilePath);

        // Indented output spans multiple lines and names the field.
        json.Should().Contain("\n");
        json.Should().Contain("Terms");
        json.Should().Contain("Kestrel");
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("null")]
    [InlineData("[]")]
    public void TryParse_MalformedDocument_ReturnsNull(string json)
    {
        JsonFileStore<Glossary>.TryParse(json).Should().BeNull();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
