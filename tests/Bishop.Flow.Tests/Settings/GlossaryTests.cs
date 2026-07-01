using Bishop.Flow.Settings;

namespace Bishop.Flow.Tests.Settings;

public class GlossaryTests
{
    [Fact]
    public void DefaultTerms_AreTheSeeded_NetVocabulary()
    {
        Assert.Equal(
            new[]
            {
                ".NET", "MediatR", "CQRS", "EF Core", "DbContext", "Kestrel", "Serilog",
                "Dapper", "Polly", "vertical slice", "dependency injection", "middleware",
                "Blazor", "Razor", "NuGet", "Roslyn", "LINQ", "xUnit",
            },
            Glossary.DefaultTerms);
    }

    [Fact]
    public void Terms_AreSeededWithTheDefaults()
    {
        Assert.Equal(Glossary.DefaultTerms, new Glossary().Terms);
    }
}
