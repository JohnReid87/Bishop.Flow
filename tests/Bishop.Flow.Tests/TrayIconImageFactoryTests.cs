using System.Windows.Media;
using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests;

public class TrayIconImageFactoryTests
{
    [Theory]
    [InlineData(TrayIconState.Idle, 0x9E, 0x9E, 0x9E)]
    [InlineData(TrayIconState.Recording, 0x00, 0xFF, 0x41)]
    [InlineData(TrayIconState.Processing, 0x00, 0xFF, 0x41)]
    [InlineData(TrayIconState.Downloading, 0x3E, 0x9B, 0xFF)]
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

    [Theory]
    [InlineData(TrayIconState.Idle)]
    [InlineData(TrayIconState.Recording)]
    [InlineData(TrayIconState.Processing)]
    [InlineData(TrayIconState.Downloading)]
    public void Create_ReturnsTheSameCachedInstancePerState(TrayIconState state)
    {
        ImageSource first = TrayIconImageFactory.Create(state);
        ImageSource second = TrayIconImageFactory.Create(state);

        Assert.Same(first, second);
    }

    [Fact]
    public void Create_ReturnsADistinctImagePerState()
    {
        ImageSource idle = TrayIconImageFactory.Create(TrayIconState.Idle);
        ImageSource recording = TrayIconImageFactory.Create(TrayIconState.Recording);

        Assert.NotSame(idle, recording);
    }
}
