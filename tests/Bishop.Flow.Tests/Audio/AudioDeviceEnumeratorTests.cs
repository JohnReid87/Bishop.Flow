using Bishop.Flow.Audio;

namespace Bishop.Flow.Tests.Audio;

public class AudioDeviceEnumeratorTests
{
    private static readonly IReadOnlyList<string> Devices =
        ["Microphone (Headset)", "Webcam Mic", "Microphone Array"];

    [Fact]
    public void ResolveDeviceNumber_EmptyName_FallsBackToDeviceZero()
    {
        AudioDeviceEnumerator.ResolveDeviceNumber("", Devices).Should().Be(0);
    }

    [Theory]
    [InlineData("Microphone (Headset)", 0)]
    [InlineData("Webcam Mic", 1)]
    [InlineData("Microphone Array", 2)]
    public void ResolveDeviceNumber_KnownName_ReturnsItsIndex(string name, int expected)
    {
        AudioDeviceEnumerator.ResolveDeviceNumber(name, Devices).Should().Be(expected);
    }

    [Fact]
    public void ResolveDeviceNumber_MatchesCaseInsensitively()
    {
        AudioDeviceEnumerator.ResolveDeviceNumber("webcam mic", Devices).Should().Be(1);
    }

    [Fact]
    public void ResolveDeviceNumber_AbsentName_FallsBackToDeviceZero()
    {
        // A saved device that is no longer connected resolves to the default rather than erroring.
        AudioDeviceEnumerator.ResolveDeviceNumber("Unplugged USB Mic", Devices).Should().Be(0);
    }

    [Fact]
    public void ResolveDeviceNumber_AbsentName_NoDevices_FallsBackToDeviceZero()
    {
        AudioDeviceEnumerator.ResolveDeviceNumber("Anything", []).Should().Be(0);
    }

    [Fact]
    public void ResolveDeviceNumber_Provider_YieldsTheNameItReturns()
    {
        AudioDeviceEnumerator.ResolveDeviceNumber(() => "Webcam Mic", Devices).Should().Be(1);
    }

    [Fact]
    public void ResolveDeviceNumber_NullProvider_FallsBackToDeviceZero()
    {
        AudioDeviceEnumerator.ResolveDeviceNumber((Func<string>?)null, Devices).Should().Be(0);
    }

    [Fact]
    public void ResolveDeviceNumber_ProviderYieldingEmpty_FallsBackToDeviceZero()
    {
        AudioDeviceEnumerator.ResolveDeviceNumber(() => string.Empty, Devices).Should().Be(0);
    }

    [Fact]
    public void ResolveDeviceNumber_NullProvider_DoesNotMatchAnyDeviceName()
    {
        // A null provider must fall back to the empty (system-default) name, not to a literal that could
        // accidentally match a real device — so the scan finds nothing and resolves to device 0.
        IReadOnlyList<string> devices = ["Webcam Mic", "Stryker was here!"];
        AudioDeviceEnumerator.ResolveDeviceNumber((Func<string>?)null, devices).Should().Be(0);
    }

    [Fact]
    public void ResolveDeviceNumber_EmptyName_ShortCircuitsBeforeScanningEmptyNamedDevices()
    {
        // An empty saved name means "system default" and must resolve to device 0 up front, even when an
        // empty-named device sits at a non-zero index that the fall-through scan would otherwise match.
        IReadOnlyList<string> devices = ["Webcam Mic", ""];
        AudioDeviceEnumerator.ResolveDeviceNumber("", devices).Should().Be(0);
    }

    [Fact]
    public void EnumerateOptions_PrependsSystemDefaultThenEachDevice()
    {
        IReadOnlyList<AudioDeviceOption> options = AudioDeviceEnumerator.EnumerateOptions(Devices);

        options.Count.Should().Be(Devices.Count + 1);
        options[0].DisplayName.Should().Be(AudioDeviceEnumerator.SystemDefaultLabel);
        options[0].DeviceName.Should().Be(""); // empty name = "follow Windows default"
        options[2].Should().Be(new AudioDeviceOption("Webcam Mic", "Webcam Mic"));
    }

    [Fact]
    public void EnumerateOptions_NoDevices_IsJustTheSystemDefaultEntry()
    {
        AudioDeviceOption only = Assert.Single(AudioDeviceEnumerator.EnumerateOptions([]));

        only.DisplayName.Should().Be(AudioDeviceEnumerator.SystemDefaultLabel);
        only.DeviceName.Should().Be("");
    }

    [Fact]
    public void DeviceNames_QueryingLiveDevices_ReturnsANonNullList()
    {
        // Exercises the hardware-backed enumeration; the count depends on the box but the call must
        // always return a usable (never null) list.
        AudioDeviceEnumerator.DeviceNames().Should().NotBeNull();
    }

    [Fact]
    public void EnumerateOptions_QueryingLiveDevices_LeadsWithTheSystemDefault()
    {
        IReadOnlyList<AudioDeviceOption> options = AudioDeviceEnumerator.EnumerateOptions();

        options[0].DisplayName.Should().Be(AudioDeviceEnumerator.SystemDefaultLabel);
        options[0].DeviceName.Should().Be("");
    }

    [Fact]
    public void ResolveDeviceNumber_QueryingLiveDevices_EmptyNameResolvesToZero()
    {
        // The single-arg overload resolves against the live device list; an empty name is always device 0.
        AudioDeviceEnumerator.ResolveDeviceNumber("").Should().Be(0);
    }
}
