using NAudio.Wave;

namespace Bishop.Flow.Audio;

/// <summary>
/// One selectable capture device for the settings UI: a human-readable <see cref="DisplayName"/>
/// and the <see cref="DeviceName"/> persisted to <c>settings.json</c>. The "system default" entry
/// carries an empty <see cref="DeviceName"/>, matching <see cref="Settings.AppSettings.AudioDevice"/>'s
/// empty-means-default convention.
/// </summary>
internal sealed record AudioDeviceOption(string DisplayName, string DeviceName);

/// <summary>
/// Enumerates NAudio input (<see cref="WaveInEvent"/>) devices and resolves a saved device
/// <em>name</em> back to a capture index. Names are persisted rather than indices because NAudio
/// renumbers devices on plug/unplug, so a stored index would silently repoint at the wrong mic.
/// </summary>
internal static class AudioDeviceEnumerator
{
    /// <summary>Top settings-dropdown entry: capture follows whatever Windows treats as the default.</summary>
    public const string SystemDefaultLabel = "System default (follows Windows)";

    /// <summary>Product names of the connected input devices, in NAudio index order.</summary>
    public static IReadOnlyList<string> DeviceNames()
    {
        int count = WaveInEvent.DeviceCount;
        var names = new List<string>(count);
        for (int i = 0; i < count; i++)
        {
            names.Add(WaveInEvent.GetCapabilities(i).ProductName);
        }

        return names;
    }

    /// <summary>
    /// The settings-dropdown options: a leading "system default" entry plus every connected device.
    /// </summary>
    public static IReadOnlyList<AudioDeviceOption> EnumerateOptions() => EnumerateOptions(DeviceNames());

    /// <summary>
    /// Testable core of <see cref="EnumerateOptions()"/>: prepends the "system default" entry to
    /// <paramref name="deviceNames"/>, each mapped to an <see cref="AudioDeviceOption"/> whose
    /// persisted name equals its display name.
    /// </summary>
    internal static IReadOnlyList<AudioDeviceOption> EnumerateOptions(IReadOnlyList<string> deviceNames)
    {
        var options = new List<AudioDeviceOption> { new(SystemDefaultLabel, AppSettingsAudioDeviceDefault) };
        foreach (string name in deviceNames)
        {
            options.Add(new AudioDeviceOption(name, name));
        }

        return options;
    }

    /// <summary>
    /// Resolves a saved device name to a capture index against the connected devices. An empty name
    /// (system default) or a name no longer present resolves to device 0 — today's behaviour.
    /// </summary>
    public static int ResolveDeviceNumber(string deviceName) => ResolveDeviceNumber(deviceName, DeviceNames());

    /// <summary>
    /// Resolves a lazily-supplied saved device name to a capture index against <paramref name="deviceNames"/>.
    /// A null provider, or one yielding an empty/absent name, resolves to device 0. Lets a caller defer reading
    /// the saved name to capture time without owning the null/empty-default plumbing itself.
    /// </summary>
    internal static int ResolveDeviceNumber(Func<string>? deviceNameProvider, IReadOnlyList<string> deviceNames) =>
        ResolveDeviceNumber(deviceNameProvider?.Invoke() ?? string.Empty, deviceNames);

    /// <summary>
    /// Testable core of <see cref="ResolveDeviceNumber(string)"/>: matches <paramref name="deviceName"/>
    /// case-insensitively against <paramref name="deviceNames"/>, falling back to device 0 when the name
    /// is empty or absent.
    /// </summary>
    internal static int ResolveDeviceNumber(string deviceName, IReadOnlyList<string> deviceNames)
    {
        if (string.IsNullOrEmpty(deviceName))
        {
            return 0;
        }

        for (int i = 0; i < deviceNames.Count; i++)
        {
            if (string.Equals(deviceNames[i], deviceName, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return 0;
    }

    // Kept in sync with AppSettings.DefaultAudioDevice without taking a Settings dependency here.
    private const string AppSettingsAudioDeviceDefault = "";
}
