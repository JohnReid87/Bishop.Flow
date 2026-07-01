using System.IO;
using System.Windows.Input;
using Bishop.Flow.Audio;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Settings;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Settings;

public class SettingsViewModelTests : IDisposable
{
    private readonly string _root;
    private readonly AppPaths _paths;
    private readonly SettingsStore _store;
    private readonly GlossaryStore _glossaryStore;

    public SettingsViewModelTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "bishop-flow-tests", Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(Path.Combine(_root, "roaming"), Path.Combine(_root, "local"));
        _paths.EnsureDirectoriesExist();
        _store = new SettingsStore(_paths);
        _glossaryStore = new GlossaryStore(_paths);
    }

    [Fact]
    public void Constructor_SeedsHotkeyFromSettings()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x42), _store, _glossaryStore);

        Assert.Equal(0x42, vm.PttKey);
        Assert.False(vm.IsCapturingHotkey);
    }

    [Fact]
    public void Constructor_LeavesFreeTextFieldsEmpty()
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore);

        Assert.Equal(string.Empty, vm.MinClipText);
        Assert.Equal(string.Empty, vm.GlossaryText);
    }

    [Fact]
    public void HotkeyButtonLabel_NotCapturing_DescribesBoundKey()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);

        Assert.Equal("Right Windows", vm.HotkeyButtonLabel);
    }

    [Fact]
    public void BeginHotkeyCapture_EntersCaptureAndPromptsForAKey()
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore);

        vm.BeginHotkeyCapture();

        Assert.True(vm.IsCapturingHotkey);
        Assert.Equal("Press a key…", vm.HotkeyButtonLabel);
    }

    [Fact]
    public void CaptureHotkey_NotCapturing_IgnoresKeyAndReportsUnhandled()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);

        bool handled = vm.CaptureHotkey(Key.A, Key.None);

        Assert.False(handled);
        Assert.Equal(0x5C, vm.PttKey);
    }

    [Fact]
    public void CaptureHotkey_PrintableKey_RebindsAndEndsCapture()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);
        vm.BeginHotkeyCapture();

        bool handled = vm.CaptureHotkey(Key.A, Key.None);

        Assert.True(handled);
        Assert.Equal(KeyInterop.VirtualKeyFromKey(Key.A), vm.PttKey);
        Assert.False(vm.IsCapturingHotkey);
    }

    [Fact]
    public void CaptureHotkey_SystemKey_UnwrapsAndBindsTheRealKey()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);
        vm.BeginHotkeyCapture();

        // Alt-combinations arrive as Key.System with the real key on SystemKey.
        bool handled = vm.CaptureHotkey(Key.System, Key.F10);

        Assert.True(handled);
        Assert.Equal(KeyInterop.VirtualKeyFromKey(Key.F10), vm.PttKey);
    }

    [Fact]
    public void CaptureHotkey_Escape_AbandonsCaptureKeepingPriorKey()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);
        vm.BeginHotkeyCapture();

        bool handled = vm.CaptureHotkey(Key.Escape, Key.None);

        Assert.True(handled);
        Assert.Equal(0x5C, vm.PttKey);
        Assert.False(vm.IsCapturingHotkey);
    }

    [Fact]
    public void CaptureHotkey_UnmappedKey_KeepsPriorKeyButEndsCapture()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);
        vm.BeginHotkeyCapture();

        // Key.None has no virtual-key code, so the prior binding must survive the guard.
        bool handled = vm.CaptureHotkey(Key.None, Key.None);

        Assert.True(handled);
        Assert.Equal(0x5C, vm.PttKey);
        Assert.False(vm.IsCapturingHotkey);
    }

    [Fact]
    public void TrySave_PersistsFormValuesAndRaisesSettingsSaved()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x41), _store, _glossaryStore)
        {
            Model = WhisperModel.TinyEn,
            MinClipText = "500",
            ShowIndicator = false,
            AudioDevice = new AudioDeviceOption("Headset", "Headset Microphone"),
            GlossaryText = "MediatR\nCQRS",
        };

        SettingsSavedEventArgs? raised = null;
        vm.SettingsSaved += (_, e) => raised = e;

        bool ok = vm.TrySave();

        Assert.True(ok);
        Assert.NotNull(raised);
        Assert.Equal(0x41, raised!.Settings.PushToTalkKey);
        Assert.Equal("tiny.en", raised.Settings.Model);
        Assert.Equal(500, raised.Settings.MinimumClipDurationMs);
        Assert.False(raised.Settings.ShowRecordingIndicator);
        Assert.Equal("Headset Microphone", raised.Settings.AudioDevice);
        Assert.Equal(new[] { "MediatR", "CQRS" }, raised.Glossary.Terms);

        // The values must round-trip back through the stores, not just the event.
        Assert.Equal(0x41, _store.Load().Value.PushToTalkKey);
        Assert.Equal(new[] { "MediatR", "CQRS" }, _glossaryStore.Load().Terms);
    }

    [Fact]
    public void TrySave_StoreThrows_LogsReturnsFalseAndSuppressesEvent()
    {
        // Root the stores at a directory that was never created, so the underlying File.WriteAllText
        // throws — exercising the catch tail without a live window.
        var missing = new AppPaths(
            Path.Combine(_root, "does-not-exist"), Path.Combine(_root, "does-not-exist"));
        var failingStore = new SettingsStore(missing);
        var failingGlossaryStore = new GlossaryStore(missing);

        var vm = new SettingsViewModel(Settings(), failingStore, failingGlossaryStore);
        bool raised = false;
        vm.SettingsSaved += (_, _) => raised = true;

        bool ok = vm.TrySave();

        Assert.False(ok);
        Assert.False(raised);
    }

    private static AppSettings Settings(int pttKey = 0x5C) => new() { PushToTalkKey = pttKey };

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
