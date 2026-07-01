using System.Windows.Media;
using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests.Tray;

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

    [Fact]
    public void Create_ReturnsTheFirstAnimationFrame()
    {
        ImageSource resting = TrayIconImageFactory.Create(TrayIconState.Processing);
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(TrayIconState.Processing);

        Assert.Same(frames[0], resting);
    }

    [Theory]
    [InlineData(TrayIconState.Recording)]
    [InlineData(TrayIconState.Processing)]
    [InlineData(TrayIconState.Downloading)]
    public void CreateFrames_AnimatedStatesHaveMultipleFrozenFrames(TrayIconState state)
    {
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(state);

        Assert.True(frames.Count > 1);
        Assert.True(TrayIconImageFactory.IsAnimated(state));
        Assert.All(frames, frame => Assert.True(frame.IsFrozen));
    }

    [Fact]
    public void CreateFrames_IdleIsASingleStaticFrame()
    {
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(TrayIconState.Idle);

        Assert.Single(frames);
        Assert.False(TrayIconImageFactory.IsAnimated(TrayIconState.Idle));
    }

    [Fact]
    public void CreateFrames_ReturnsTheSameCachedListPerState()
    {
        IReadOnlyList<ImageSource> first = TrayIconImageFactory.CreateFrames(TrayIconState.Recording);
        IReadOnlyList<ImageSource> second = TrayIconImageFactory.CreateFrames(TrayIconState.Recording);

        Assert.Same(first, second);
    }
}
