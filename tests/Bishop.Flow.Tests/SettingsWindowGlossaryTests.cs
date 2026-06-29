using Bishop.Flow.Settings;

namespace Bishop.Flow.Tests;

public class SettingsWindowGlossaryTests
{
    [Fact]
    public void ParseGlossary_SplitsLinesTrimsAndDropsBlanks()
    {
        List<string> terms = SettingsWindow.ParseGlossary("  MediatR \n\nCQRS\r\n   \nEF Core");

        Assert.Equal(new[] { "MediatR", "CQRS", "EF Core" }, terms);
    }

    [Fact]
    public void ParseGlossary_RemovesCaseInsensitiveDuplicatesKeepingFirst()
    {
        List<string> terms = SettingsWindow.ParseGlossary("MediatR\nmediatr\nCQRS\nMediatR");

        Assert.Equal(new[] { "MediatR", "CQRS" }, terms);
    }

    [Fact]
    public void ParseGlossary_EmptyText_ReturnsEmptyList()
    {
        Assert.Empty(SettingsWindow.ParseGlossary(""));
    }
}
