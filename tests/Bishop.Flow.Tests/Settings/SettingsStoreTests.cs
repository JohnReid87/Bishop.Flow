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
        Assert.Equal(Path.Combine(_paths.SettingsDirectory, "settings.json"), _store.FilePath);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaultsAndWritesThemOut()
    {
        JsonFileLoadResult<AppSettings> result = _store.Load();

        Assert.Equal(JsonFileLoadStatus.Missing, result.Status);
        Assert.Equal(AppSettings.DefaultPushToTalkKey, result.Value.PushToTalkKey);
        Assert.Equal(AppSettings.DefaultModel, result.Value.Model);
        Assert.Equal(AppSettings.DefaultMinimumClipDurationMs, result.Value.MinimumClipDurationMs);
        Assert.Equal(AppSettings.DefaultShowRecordingIndicator, result.Value.ShowRecordingIndicator);
        Assert.Equal(AppSettings.DefaultAudioDevice, result.Value.AudioDevice);
        // A missing file is written out so the user has something to edit next time.
        Assert.True(File.Exists(_store.FilePath));
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaultsAndLeavesFileInPlace()
    {
        File.WriteAllText(_store.FilePath, "{ this is not valid json");

        JsonFileLoadResult<AppSettings> result = _store.Load();

        Assert.Equal(JsonFileLoadStatus.Corrupt, result.Status);
        Assert.Equal(AppSettings.DefaultPushToTalkKey, result.Value.PushToTalkKey);
        // The user's (broken) file is preserved so they can repair it rather than silently lose it.
        Assert.Equal("{ this is not valid json", File.ReadAllText(_store.FilePath));
    }

    [Fact]
    public void SaveThenLoad_RoundTripsValues()
    {
        var saved = new AppSettings
        {
            PushToTalkKey = 0x41,
            MinimumClipDurationMs = 500,
            Model = "tiny.en",
            ShowRecordingIndicator = false,
            AudioDevice = "Microphone (Headset)",
        };

        _store.Save(saved);
        JsonFileLoadResult<AppSettings> result = _store.Load();

        Assert.Equal(JsonFileLoadStatus.Loaded, result.Status);
        Assert.Equal(0x41, result.Value.PushToTalkKey);
        Assert.Equal(500, result.Value.MinimumClipDurationMs);
        Assert.Equal("tiny.en", result.Value.Model);
        Assert.False(result.Value.ShowRecordingIndicator);
        Assert.Equal("Microphone (Headset)", result.Value.AudioDevice);
    }

    [Fact]
    public void Save_WritesHumanReadableIndentedJson()
    {
        _store.Save(new AppSettings());

        string json = File.ReadAllText(_store.FilePath);

        // Indented output spans multiple lines and names each field.
        Assert.Contains("\n", json);
        Assert.Contains("PushToTalkKey", json);
        Assert.Contains("Model", json);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("null")]
    [InlineData("[]")]
    public void TryParse_MalformedDocument_ReturnsNull(string json)
    {
        Assert.Null(JsonFileStore<AppSettings>.TryParse(json));
    }

    [Fact]
    public void TryParse_ValidJsonWithWrongFieldType_ReturnsNullViaCatch()
    {
        // Well-formed JSON, but PushToTalkKey is an int: a string value throws JsonException
        // inside Deserialize rather than returning null, so only the catch block yields null here.
        Assert.Null(JsonFileStore<AppSettings>.TryParse("{\"PushToTalkKey\": \"not-a-number\"}"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
