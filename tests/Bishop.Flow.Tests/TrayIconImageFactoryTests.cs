using System.Windows.Media;
using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests;

public class TrayIconImageFactoryTests
{
    [Theory]
    [InlineData(TrayIconState.Idle, 0x9E, 0x9E, 0x9E)]
    [InlineData(TrayIconState.Recording, 0xE5, 0x39, 0x35)]
    [InlineData(TrayIconState.Processing, 0xFF, 0xB3, 0x00)]
    [InlineData(TrayIconState.Downloading, 0x1E, 0x88, 0xE5)]
    public void ColorFor_MapsEachStateToItsColour(TrayIconState state, byte r, byte g, byte b)
    {
        Color color = TrayIconImageFactory.ColorFor(state);

        Assert.Equal(Color.FromRgb(r, g, b), color);
    }

    [Fact]
    public void Create_ReturnsFrozenImage()
    {
        ImageSource image = TrayIconImageFactory.Create(TrayIconState.Recording);

        Assert.True(image.IsFrozen);
    }
}
