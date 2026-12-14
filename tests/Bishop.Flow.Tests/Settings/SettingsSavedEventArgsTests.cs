using Bishop.Flow.Settings;

namespace Bishop.Flow.Tests.Settings;

public class SettingsSavedEventArgsTests
{
    [Fact]
    public void Constructor_ExposesTheSuppliedSettingsAndGlossary()
    {
        var settings = new AppSettings { Model = "large-v3-turbo" };
        var glossary = new Glossary { Terms = ["MediatR", "CQRS"] };

        var args = new SettingsSavedEventArgs(settings, glossary);

        args.Settings.Should().BeSameAs(settings);
        args.Glossary.Should().BeSameAs(glossary);
    }

    [Fact]
    public void Constructor_IsAnEventArgs()
    {
        var args = new SettingsSavedEventArgs(new AppSettings(), new Glossary());

        args.Should().BeAssignableTo<EventArgs>();
    }

    [Fact]
    public void RequiresRestart_DefaultsToFalse_AndCarriesTheFlag()
    {
        new SettingsSavedEventArgs(new AppSettings(), new Glossary()).RequiresRestart.Should().BeFalse();
        new SettingsSavedEventArgs(new AppSettings(), new Glossary(), requiresRestart: true).RequiresRestart.Should().BeTrue();
    }
}
