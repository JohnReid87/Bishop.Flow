using Wafl.Settings;

namespace Wafl.Tests.Settings;

public class SettingsSavedEventArgsTests
{
    [Fact]
    public void Constructor_ExposesTheSuppliedSettingsGlossaryAndReplacements()
    {
        var settings = new AppSettings { Model = "large-v3-turbo" };
        var glossary = new Glossary { Terms = ["MediatR", "CQRS"] };
        var replacements = new Replacements { Rules = [new("waffle", "Wafl")] };

        var args = new SettingsSavedEventArgs(settings, glossary, replacements);

        args.Settings.Should().BeSameAs(settings);
        args.Glossary.Should().BeSameAs(glossary);
        args.Replacements.Should().BeSameAs(replacements);
    }

    [Fact]
    public void Constructor_IsAnEventArgs()
    {
        var args = new SettingsSavedEventArgs(new AppSettings(), new Glossary(), new Replacements());

        args.Should().BeAssignableTo<EventArgs>();
    }

    [Fact]
    public void RequiresRestart_DefaultsToFalse_AndCarriesTheFlag()
    {
        new SettingsSavedEventArgs(new AppSettings(), new Glossary(), new Replacements())
            .RequiresRestart.Should().BeFalse();
        new SettingsSavedEventArgs(new AppSettings(), new Glossary(), new Replacements(), requiresRestart: true)
            .RequiresRestart.Should().BeTrue();
    }
}
