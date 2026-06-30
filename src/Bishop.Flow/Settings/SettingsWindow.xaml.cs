using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Bishop.Flow.Audio;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Settings;

/// <summary>
/// Tray "Settings…" window. Edits an in-memory copy of <see cref="AppSettings"/> and writes it
/// through <see cref="SettingsStore"/> on Save. Changes are persisted, not applied live — the
/// hook, capture gate, and model are all wired at startup, so a restart picks up the new values.
/// </summary>
/// <remarks>
/// This code-behind is pure view glue over <see cref="SettingsViewModel"/>: it binds controls to the
/// view-model and forwards events. The testable behaviour (hotkey capture, save orchestration) lives
/// in the view-model, so this class is excluded from coverage like the app's other WPF shell parts.
/// </remarks>
[ExcludeFromCodeCoverage]
public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm;

    /// <summary>
    /// Raised after a successful "Save &amp; Restart" so the host can relaunch the app to apply the
    /// just-saved settings. The host owns the restart mechanics; this window only signals intent.
    /// </summary>
    public event EventHandler? RestartRequested;

    /// <summary>
    /// Raised after any successful save (with or without restart) carrying the persisted values, so
    /// the host can refresh its in-memory copies. Without this the host's cached settings go stale
    /// and reopening the window rebuilds it from pre-save values.
    /// </summary>
    public event EventHandler<SettingsSavedEventArgs>? SettingsSaved;

    public SettingsWindow(AppSettings settings, SettingsStore store, Glossary glossary, GlossaryStore glossaryStore)
    {
        _vm = new SettingsViewModel(settings, store, glossaryStore);
        _vm.SettingsSaved += (_, e) => SettingsSaved?.Invoke(this, e);

        InitializeComponent();

        UpdateHotkeyButton();

        ModelCombo.ItemsSource = WhisperModel.All;
        ModelCombo.SelectedItem = WhisperModel.FromId(settings.Model);

        PopulateAudioDevices(settings.AudioDevice);

        MinClipBox.Text = settings.MinimumClipDurationMs.ToString();

        ShowIndicatorCheck.IsChecked = settings.ShowRecordingIndicator;

        // The glossary edits as plain text, one term per line — no extra collection plumbing.
        GlossaryBox.Text = string.Join(Environment.NewLine, glossary.Terms);

        PreviewKeyDown += OnPreviewKeyDown;
    }

    // The native caption isn't reached by the XAML theme, so flip it to dark once the HWND exists.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this);
    }

    /// <summary>
    /// Fills the device dropdown with "system default" plus the connected inputs, and selects the saved
    /// device. When the saved device is currently absent (e.g. unplugged), a "(not connected)" entry is
    /// added and selected so the name round-trips through Save unchanged rather than silently resetting.
    /// </summary>
    private void PopulateAudioDevices(string savedDevice)
    {
        (List<AudioDeviceOption> options, AudioDeviceOption selected) =
            SettingsFormLogic.ResolveAudioDeviceSelection(AudioDeviceEnumerator.EnumerateOptions(), savedDevice);

        AudioDeviceCombo.ItemsSource = options;
        AudioDeviceCombo.SelectedItem = selected;
    }

    private void GlossaryBox_TextChanged(object sender, TextChangedEventArgs e) =>
        GlossaryHint.Text = SettingsFormLogic.DescribeGlossaryBudget(GlossaryBox.Text);

    private void HotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        _vm.BeginHotkeyCapture();
        UpdateHotkeyButton();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm.CaptureHotkey(e.Key, e.SystemKey))
        {
            UpdateHotkeyButton();
            e.Handled = true;
        }
    }

    private void UpdateHotkeyButton() => HotkeyButton.Content = _vm.HotkeyButtonLabel;

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (TrySave())
        {
            Close();
        }
    }

    // Saves like the plain Save button, then asks the host to relaunch so settings that only bind at
    // startup (hotkey, capture gate, model) take effect now rather than on the next manual restart.
    // Only restarts on a successful save; a failed save keeps the window open with its error shown.
    private void SaveAndRestartButton_Click(object sender, RoutedEventArgs e)
    {
        if (TrySave())
        {
            RestartRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Pushes the live control values into the view-model and persists them. On failure shows a
    /// warning and returns <c>false</c> so the caller leaves the window open.
    /// </summary>
    private bool TrySave()
    {
        _vm.Model = ModelCombo.SelectedItem as WhisperModel;
        _vm.MinClipText = MinClipBox.Text;
        _vm.ShowIndicator = ShowIndicatorCheck.IsChecked;
        _vm.AudioDevice = AudioDeviceCombo.SelectedItem as AudioDeviceOption;
        _vm.GlossaryText = GlossaryBox.Text;

        if (_vm.TrySave())
        {
            return true;
        }

        MessageBox.Show(this, "Could not save settings. See the log for details.", "Bishop Flow",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    // IsCancel only auto-closes a window opened with ShowDialog(); this window is modeless (Show()),
    // so closing on Cancel needs an explicit handler, mirroring SaveButton_Click. Escape still works
    // because IsCancel routes the Escape key to this button, which now also closes the window.
    private void CancelButton_Click(object sender, RoutedEventArgs e) => Close();
}
