using System.IO;
using System.Windows.Input;
using Bishop.Flow.Audio;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Input;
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

        vm.PttKey.Should().Be(0x42);
        vm.IsCapturingHotkey.Should().BeFalse();
    }

    [Fact]
    public void Constructor_LeavesFreeTextFieldsEmpty()
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore);

        vm.MinClipText.Should().Be(string.Empty);
        vm.CpuThreadsText.Should().Be(string.Empty);
        vm.GlossaryText.Should().Be(string.Empty);
    }

    [Fact]
    public void HotkeyButtonLabel_NotCapturing_DescribesBoundKey()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);

        vm.HotkeyButtonLabel.Should().Be("Right Windows");
    }

    [Fact]
    public void BeginHotkeyCapture_EntersCaptureAndPromptsForAKey()
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore);

        vm.BeginHotkeyCapture();

        vm.IsCapturingHotkey.Should().BeTrue();
        vm.HotkeyButtonLabel.Should().Be("Press a key…");
    }

    [Fact]
    public void CaptureHotkey_NotCapturing_IgnoresKeyAndReportsUnhandled()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);

        bool handled = vm.CaptureHotkey(Key.A, Key.None);

        handled.Should().BeFalse();
        vm.PttKey.Should().Be(0x5C);
    }

    [Fact]
    public void CaptureHotkey_PrintableKey_RebindsAndEndsCapture()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);
        vm.BeginHotkeyCapture();

        bool handled = vm.CaptureHotkey(Key.A, Key.None);

        handled.Should().BeTrue();
        vm.PttKey.Should().Be(KeyInterop.VirtualKeyFromKey(Key.A));
        vm.IsCapturingHotkey.Should().BeFalse();
    }

    [Fact]
    public void CaptureHotkey_SystemKey_UnwrapsAndBindsTheRealKey()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);
        vm.BeginHotkeyCapture();

        // Alt-combinations arrive as Key.System with the real key on SystemKey.
        bool handled = vm.CaptureHotkey(Key.System, Key.F10);

        handled.Should().BeTrue();
        vm.PttKey.Should().Be(KeyInterop.VirtualKeyFromKey(Key.F10));
    }

    [Fact]
    public void CaptureHotkey_Escape_AbandonsCaptureKeepingPriorKey()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);
        vm.BeginHotkeyCapture();

        bool handled = vm.CaptureHotkey(Key.Escape, Key.None);

        handled.Should().BeTrue();
        vm.PttKey.Should().Be(0x5C);
        vm.IsCapturingHotkey.Should().BeFalse();
    }

    [Fact]
    public void CaptureHotkey_UnmappedKey_KeepsPriorKeyButEndsCapture()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);
        vm.BeginHotkeyCapture();

        // Key.None has no virtual-key code, so the prior binding must survive the guard.
        bool handled = vm.CaptureHotkey(Key.None, Key.None);

        handled.Should().BeTrue();
        vm.PttKey.Should().Be(0x5C);
        vm.IsCapturingHotkey.Should().BeFalse();
    }

    [Fact]
    public void TrySave_PersistsFormValuesAndRaisesSettingsSaved()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x41), _store, _glossaryStore)
        {
            Model = WhisperModel.LargeV3Turbo,
            MinClipText = "500",
            CpuThreadsText = "6",
            ShowIndicator = false,
            AudioDevice = new AudioDeviceOption("Headset", "Headset Microphone"),
            GlossaryText = "MediatR\nCQRS",
        };

        SettingsSavedEventArgs? raised = null;
        vm.SettingsSaved += (_, e) => raised = e;

        bool ok = vm.TrySave();

        ok.Should().BeTrue();
        raised.Should().NotBeNull();
        raised!.Settings.PushToTalkKey.Should().Be(0x41);
        raised.Settings.Model.Should().Be("large-v3-turbo");
        raised.Settings.MinimumClipDurationMs.Should().Be(500);
        raised.Settings.CpuInferenceThreads.Should().Be(6);
        raised.Settings.ShowRecordingIndicator.Should().BeFalse();
        raised.Settings.GlossaryEnabled.Should().BeTrue();
        raised.RequiresRestart.Should().BeTrue(); // the model changed
        raised.Settings.AudioDevice.Should().Be("Headset Microphone");
        raised.Glossary.Terms.Should().Equal(new[] { "MediatR", "CQRS" });

        // The values must round-trip back through the stores, not just the event.
        _store.Load().Value.PushToTalkKey.Should().Be(0x41);
        _glossaryStore.Load().Terms.Should().Equal(new[] { "MediatR", "CQRS" });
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

        ok.Should().BeFalse();
        raised.Should().BeFalse();
    }

    [Theory]
    [InlineData("", "system default")]
    [InlineData("Headset Microphone", "Headset Microphone")]
    public void DescribeAudioDevice_ReturnsDeviceNameOrDefaultLabel(string device, string expected)
        => SettingsViewModel.DescribeAudioDevice(device).Should().Be(expected);

    [Fact]
    public void PasteHotkey_StartsAtTheSavedChord()
    {
        var vm = new SettingsViewModel(Settings() with { PasteLastTranscriptHotkey = "Ctrl+Shift+F9" }, _store, _glossaryStore);

        vm.PasteHotkeyButtonLabel.Should().Be("Ctrl+Shift+F9");
    }

    [Fact]
    public void CapturePasteHotkey_NotCapturing_LeavesTheEventAlone()
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore);

        vm.CapturePasteHotkey(Key.V, Key.None, ModifierKeys.Control).Should().BeFalse();
        vm.PasteHotkey.Should().Be(HotkeyChord.DefaultPasteLastTranscript);
    }

    [Fact]
    public void CapturePasteHotkey_WaitsThroughModifiers_ThenBindsTheChord()
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore);
        vm.BeginPasteHotkeyCapture();
        vm.PasteHotkeyButtonLabel.Should().Be("Press a key combination…");

        vm.CapturePasteHotkey(Key.LeftCtrl, Key.None, ModifierKeys.Control).Should().BeTrue();
        vm.IsCapturingPasteHotkey.Should().BeTrue();

        vm.CapturePasteHotkey(Key.System, Key.F9, ModifierKeys.Control | ModifierKeys.Alt).Should().BeTrue();

        vm.IsCapturingPasteHotkey.Should().BeFalse();
        vm.PasteHotkeyButtonLabel.Should().Be("Ctrl+Alt+F9");
    }

    [Fact]
    public void CapturePasteHotkey_KeyWithoutModifier_KeepsWaiting()
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore);
        vm.BeginPasteHotkeyCapture();

        vm.CapturePasteHotkey(Key.V, Key.None, ModifierKeys.None).Should().BeTrue();

        vm.IsCapturingPasteHotkey.Should().BeTrue();
        vm.PasteHotkey.Should().Be(HotkeyChord.DefaultPasteLastTranscript);
    }

    [Fact]
    public void CapturePasteHotkey_Escape_KeepsThePriorChord()
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore);
        vm.BeginPasteHotkeyCapture();

        vm.CapturePasteHotkey(Key.Escape, Key.None, ModifierKeys.None).Should().BeTrue();

        vm.IsCapturingPasteHotkey.Should().BeFalse();
        vm.PasteHotkey.Should().Be(HotkeyChord.DefaultPasteLastTranscript);
    }

    [Theory]
    [InlineData(Key.Back)]
    [InlineData(Key.Delete)]
    public void CapturePasteHotkey_BackspaceOrDelete_ClearsIt_AndSavesNone(Key key)
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore);
        vm.BeginPasteHotkeyCapture();

        vm.CapturePasteHotkey(key, Key.None, ModifierKeys.None);

        vm.PasteHotkeyButtonLabel.Should().Be("None");
        vm.RequiresRestart().Should().BeTrue();
        vm.TrySave().Should().BeTrue();
        _store.Load().Value.PasteLastTranscriptHotkey.Should().BeEmpty();
    }

    [Fact]
    public void TrySave_KeepsTheTrayGlossaryToggle_AndGlossaryEditsNeedNoRestart()
    {
        var vm = new SettingsViewModel(Settings() with { GlossaryEnabled = false }, _store, _glossaryStore)
        {
            GlossaryText = "MediatR",
        };
        SettingsSavedEventArgs? raised = null;
        vm.SettingsSaved += (_, e) => raised = e;

        vm.RequiresRestart().Should().BeFalse();
        vm.TrySave().Should().BeTrue();

        raised!.Settings.GlossaryEnabled.Should().BeFalse();
        raised.RequiresRestart.Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_UntouchedForm_IsFalse()
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore);

        vm.RequiresRestart().Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_OnlyTheMicrophoneChanged_IsFalse()
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore)
        {
            AudioDevice = new AudioDeviceOption("Headset", "Headset Microphone"),
        };

        vm.RequiresRestart().Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_ModelChanged_IsTrue()
    {
        var vm = new SettingsViewModel(Settings(), _store, _glossaryStore) { Model = WhisperModel.LargeV3Turbo };

        vm.RequiresRestart().Should().BeTrue();
    }

    [Fact]
    public void RequiresRestart_CapturedNewHotkey_IsTrue()
    {
        var vm = new SettingsViewModel(Settings(pttKey: 0x5C), _store, _glossaryStore);
        vm.BeginHotkeyCapture();
        vm.CaptureHotkey(Key.F9, Key.None);

        vm.RequiresRestart().Should().BeTrue();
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
