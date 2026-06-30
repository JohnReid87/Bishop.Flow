using Bishop.Flow.Audio;

namespace Bishop.Flow.Tests;

public class AudioDeviceEnumeratorTests
{
    private static readonly IReadOnlyList<string> Devices =
        ["Microphone (Headset)", "Webcam Mic", "Microphone Array"];

    [Fact]
    public void ResolveDeviceNumber_EmptyName_FallsBackToDeviceZero()
    {
        Assert.Equal(0, AudioDeviceEnumerator.ResolveDeviceNumber("", Devices));
    }

    [Theory]
    [InlineData("Microphone (Headset)", 0)]
    [InlineData("Webcam Mic", 1)]
    [InlineData("Microphone Array", 2)]
    public void ResolveDeviceNumber_KnownName_ReturnsItsIndex(string name, int expected)
    {
        Assert.Equal(expected, AudioDeviceEnumerator.ResolveDeviceNumber(name, Devices));
    }

    [Fact]
    public void ResolveDeviceNumber_MatchesCaseInsensitively()
    {
        Assert.Equal(1, AudioDeviceEnumerator.ResolveDeviceNumber("webcam mic", Devices));
    }

    [Fact]
    public void ResolveDeviceNumber_AbsentName_FallsBackToDeviceZero()
    {
        // A saved device that is no longer connected resolves to the default rather than erroring.
        Assert.Equal(0, AudioDeviceEnumerator.ResolveDeviceNumber("Unplugged USB Mic", Devices));
    }

    [Fact]
    public void ResolveDeviceNumber_AbsentName_NoDevices_FallsBackToDeviceZero()
    {
        Assert.Equal(0, AudioDeviceEnumerator.ResolveDeviceNumber("Anything", []));
    }
}
