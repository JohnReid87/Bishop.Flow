using Bishop.Flow.Audio;

namespace Bishop.Flow.Tests.Audio;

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

    [Fact]
    public void ResolveDeviceNumber_Provider_YieldsTheNameItReturns()
    {
        Assert.Equal(1, AudioDeviceEnumerator.ResolveDeviceNumber(() => "Webcam Mic", Devices));
    }

    [Fact]
    public void ResolveDeviceNumber_NullProvider_FallsBackToDeviceZero()
    {
        Assert.Equal(0, AudioDeviceEnumerator.ResolveDeviceNumber((Func<string>?)null, Devices));
    }

    [Fact]
    public void ResolveDeviceNumber_ProviderYieldingEmpty_FallsBackToDeviceZero()
    {
        Assert.Equal(0, AudioDeviceEnumerator.ResolveDeviceNumber(() => string.Empty, Devices));
    }

    [Fact]
    public void ResolveDeviceNumber_NullProvider_DoesNotMatchAnyDeviceName()
    {
        // A null provider must fall back to the empty (system-default) name, not to a literal that could
        // accidentally match a real device — so the scan finds nothing and resolves to device 0.
        IReadOnlyList<string> devices = ["Webcam Mic", "Stryker was here!"];
        Assert.Equal(0, AudioDeviceEnumerator.ResolveDeviceNumber((Func<string>?)null, devices));
    }

    [Fact]
    public void ResolveDeviceNumber_EmptyName_ShortCircuitsBeforeScanningEmptyNamedDevices()
    {
        // An empty saved name means "system default" and must resolve to device 0 up front, even when an
        // empty-named device sits at a non-zero index that the fall-through scan would otherwise match.
        IReadOnlyList<string> devices = ["Webcam Mic", ""];
        Assert.Equal(0, AudioDeviceEnumerator.ResolveDeviceNumber("", devices));
    }

    [Fact]
    public void EnumerateOptions_PrependsSystemDefaultThenEachDevice()
    {
        IReadOnlyList<AudioDeviceOption> options = AudioDeviceEnumerator.EnumerateOptions(Devices);

        Assert.Equal(Devices.Count + 1, options.Count);
        Assert.Equal(AudioDeviceEnumerator.SystemDefaultLabel, options[0].DisplayName);
        Assert.Equal("", options[0].DeviceName); // empty name = "follow Windows default"
        Assert.Equal(new AudioDeviceOption("Webcam Mic", "Webcam Mic"), options[2]);
    }

    [Fact]
    public void EnumerateOptions_NoDevices_IsJustTheSystemDefaultEntry()
    {
        AudioDeviceOption only = Assert.Single(AudioDeviceEnumerator.EnumerateOptions([]));

        Assert.Equal(AudioDeviceEnumerator.SystemDefaultLabel, only.DisplayName);
        Assert.Equal("", only.DeviceName);
    }

    [Fact]
    public void DeviceNames_QueryingLiveDevices_ReturnsANonNullList()
    {
        // Exercises the hardware-backed enumeration; the count depends on the box but the call must
        // always return a usable (never null) list.
        Assert.NotNull(AudioDeviceEnumerator.DeviceNames());
    }

    [Fact]
    public void EnumerateOptions_QueryingLiveDevices_LeadsWithTheSystemDefault()
    {
        IReadOnlyList<AudioDeviceOption> options = AudioDeviceEnumerator.EnumerateOptions();

        Assert.Equal(AudioDeviceEnumerator.SystemDefaultLabel, options[0].DisplayName);
        Assert.Equal("", options[0].DeviceName);
    }

    [Fact]
    public void ResolveDeviceNumber_QueryingLiveDevices_EmptyNameResolvesToZero()
    {
        // The single-arg overload resolves against the live device list; an empty name is always device 0.
        Assert.Equal(0, AudioDeviceEnumerator.ResolveDeviceNumber(""));
    }
}
