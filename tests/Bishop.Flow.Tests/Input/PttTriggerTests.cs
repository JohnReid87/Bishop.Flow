using Bishop.Flow.Input;
using Bishop.Flow.Settings;

namespace Bishop.Flow.Tests.Input;

public class PttTriggerTests
{
    [Theory]
    [InlineData("x1")]
    [InlineData("X1")] // case-insensitive
    [InlineData("x2")]
    [InlineData("middle")]
    public void FromId_KnownId_ResolvesTheButton(string id)
    {
        PttMouseButton.FromId(id)!.Id.Should().Be(id.ToLowerInvariant());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense")]
    public void FromId_UnknownOrUnsetId_IsNull(string? id)
    {
        PttMouseButton.FromId(id).Should().BeNull();
    }

    [Fact]
    public void Keyboard_FactoryCarriesTheVirtualKeyAndNoMouseButton()
    {
        PttTrigger trigger = PttTrigger.Keyboard(0x5C);

        trigger.Kind.Should().Be(PttTriggerKind.Keyboard);
        trigger.KeyboardKey.Should().Be(0x5C);
        trigger.MouseButton.Should().BeNull();
    }

    [Fact]
    public void Mouse_FactoryCarriesTheButton()
    {
        PttTrigger trigger = PttTrigger.Mouse(PttMouseButton.XButton1);

        trigger.Kind.Should().Be(PttTriggerKind.Mouse);
        trigger.MouseButton.Should().BeSameAs(PttMouseButton.XButton1);
    }

    [Fact]
    public void PushToTalkTrigger_NoMouseButton_ResolvesToTheKeyboardKey()
    {
        var settings = new AppSettings { PushToTalkKey = 0x5C };

        PttTrigger trigger = settings.PushToTalkTrigger;

        trigger.Kind.Should().Be(PttTriggerKind.Keyboard);
        trigger.KeyboardKey.Should().Be(0x5C);
    }

    [Fact]
    public void PushToTalkTrigger_KnownMouseButton_ResolvesToThatButton()
    {
        var settings = new AppSettings { PushToTalkKey = 0x5C, PushToTalkMouseButton = "x1" };

        PttTrigger trigger = settings.PushToTalkTrigger;

        trigger.Kind.Should().Be(PttTriggerKind.Mouse);
        trigger.MouseButton.Should().BeSameAs(PttMouseButton.XButton1);
    }

    [Fact]
    public void PushToTalkTrigger_UnknownMouseButton_FallsBackToTheKeyboardKey()
    {
        // A hand-edited settings.json with a bad button id must not wedge PTT — it falls back to the key.
        var settings = new AppSettings { PushToTalkKey = 0x5C, PushToTalkMouseButton = "nonsense" };

        settings.PushToTalkTrigger.Kind.Should().Be(PttTriggerKind.Keyboard);
    }
}
