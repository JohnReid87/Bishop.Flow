using Bishop.Flow.Settings;

namespace Bishop.Flow.Tests.Settings;

public class SettingsSavedEventArgsTests
{
    [Fact]
    public void Constructor_ExposesTheSuppliedSettingsAndGlossary()
    {
        var settings = new AppSettings { Model = "tiny.en" };
        var glossary = new Glossary { Terms = ["MediatR", "CQRS"] };

        var args = new SettingsSavedEventArgs(settings, glossary);

        Assert.Same(settings, args.Settings);
        Assert.Same(glossary, args.Glossary);
    }

    [Fact]
    public void Constructor_IsAnEventArgs()
    {
        var args = new SettingsSavedEventArgs(new AppSettings(), new Glossary());

        Assert.IsAssignableFrom<EventArgs>(args);
    }
}
