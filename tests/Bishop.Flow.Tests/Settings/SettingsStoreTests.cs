using System.IO;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Settings;

namespace Bishop.Flow.Tests.Settings;

public class SettingsStoreTests : IDisposable
{
    private readonly string _root;
    private readonly AppPaths _paths;
    private readonly SettingsStore _store;

    public SettingsStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "bishop-flow-tests", Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(Path.Combine(_root, "roaming"), Path.Combine(_root, "local"));
        _paths.EnsureDirectoriesExist();
        _store = new SettingsStore(_paths);
    }

    [Fact]
    public void FilePath_IsSettingsJsonUnderSettingsDirectory()
    {
        _store.FilePath.Should().Be(Path.Combine(_paths.SettingsDirectory, "settings.json"));
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaultsAndWritesThemOut()
    {
        JsonFileLoadResult<AppSettings> result = _store.Load();

        result.Status.Should().Be(JsonFileLoadStatus.Missing);
        result.Value.PushToTalkKey.Should().Be(AppSettings.DefaultPushToTalkKey);
        result.Value.Model.Should().Be(AppSettings.DefaultModel);
        result.Value.MinimumClipDurationMs.Should().Be(AppSettings.DefaultMinimumClipDurationMs);
        result.Value.ShowRecordingIndicator.Should().Be(AppSettings.DefaultShowRecordingIndicator);
        result.Value.AudioDevice.Should().Be(AppSettings.DefaultAudioDevice);
        // A missing file is written out so the user has something to edit next time.
        File.Exists(_store.FilePath).Should().BeTrue();
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaultsAndLeavesFileInPlace()
    {
        File.WriteAllText(_store.FilePath, "{ this is not valid json");

        JsonFileLoadResult<AppSettings> result = _store.Load();

        result.Status.Should().Be(JsonFileLoadStatus.Corrupt);
        result.Value.PushToTalkKey.Should().Be(AppSettings.DefaultPushToTalkKey);
        // The user's (broken) file is preserved so they can repair it rather than silently lose it.
        File.ReadAllText(_store.FilePath).Should().Be("{ this is not valid json");
    }

    [Fact]
    public void SaveThenLoad_RoundTripsValues()
    {
        var saved = new AppSettings
        {
            PushToTalkKey = 0x41,
            MinimumClipDurationMs = 500,
            Model = "large-v3-turbo",
            ShowRecordingIndicator = false,
            AudioDevice = "Microphone (Headset)",
        };

        _store.Save(saved);
        JsonFileLoadResult<AppSettings> result = _store.Load();

        result.Status.Should().Be(JsonFileLoadStatus.Loaded);
        result.Value.PushToTalkKey.Should().Be(0x41);
        result.Value.MinimumClipDurationMs.Should().Be(500);
        result.Value.Model.Should().Be("large-v3-turbo");
        result.Value.ShowRecordingIndicator.Should().BeFalse();
        result.Value.AudioDevice.Should().Be("Microphone (Headset)");
    }

    [Theory]
    [InlineData("Ctrl+Shift+F9")]
    [InlineData("")]
    public void SaveThenLoad_RoundTripsThePasteHotkey(string hotkey)
    {
        _store.Save(new AppSettings { PasteLastTranscriptHotkey = hotkey });

        _store.Load().Value.PasteLastTranscriptHotkey.Should().Be(hotkey);
    }

    [Fact]
    public void Load_FileWrittenBeforeThePasteHotkeyExisted_GetsTheDefaultChord()
    {
        File.WriteAllText(_store.FilePath, """{ "PushToTalkKey": 65 }""");

        AppSettings loaded = _store.Load().Value;

        loaded.PasteLastTranscriptHotkey.Should().Be("Win+Alt+V");
        loaded.PasteLastTranscriptChord.Should().NotBeNull();
    }

    [Fact]
    public void Save_WritesHumanReadableIndentedJson()
    {
        _store.Save(new AppSettings());

        string json = File.ReadAllText(_store.FilePath);

        // Indented output spans multiple lines and names each field.
        json.Should().Contain("\n");
        json.Should().Contain("PushToTalkKey");
        json.Should().Contain("Model");
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("null")]
    [InlineData("[]")]
    public void TryParse_MalformedDocument_ReturnsNull(string json)
    {
        JsonFileStore<AppSettings>.TryParse(json).Should().BeNull();
    }

    [Fact]
    public void TryParse_ValidJsonWithWrongFieldType_ReturnsNullViaCatch()
    {
        // Well-formed JSON, but PushToTalkKey is an int: a string value throws JsonException
        // inside Deserialize rather than returning null, so only the catch block yields null here.
        JsonFileStore<AppSettings>.TryParse("{\"PushToTalkKey\": \"not-a-number\"}").Should().BeNull();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
