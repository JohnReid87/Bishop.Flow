using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Bishop.Flow.Audio;
using Bishop.Flow.Transcription;
using Serilog;

namespace Bishop.Flow.Settings;

/// <summary>
/// Tray "Settings…" window. Edits an in-memory copy of <see cref="AppSettings"/> and writes it
/// through <see cref="SettingsStore"/> on Save. Changes are persisted, not applied live — the
/// hook, capture gate, and model are all wired at startup, so a restart picks up the new values.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsStore _store;
    private readonly GlossaryStore _glossaryStore;

    private int _pttKey;
    private bool _capturingHotkey;
    private readonly bool _discordModeEnabled;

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
        _store = store;
        _glossaryStore = glossaryStore;

        InitializeComponent();

        _pttKey = settings.PushToTalkKey;
        UpdateHotkeyButton();

        // Discord mode is toggled from the tray, not this window; carry the current value through Save
        // so a settings save doesn't reset it to false and lose it on the next launch.
        _discordModeEnabled = settings.DiscordModeEnabled;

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
            ResolveAudioDeviceSelection(AudioDeviceEnumerator.EnumerateOptions(), savedDevice);

        AudioDeviceCombo.ItemsSource = options;
        AudioDeviceCombo.SelectedItem = selected;
    }

    /// <summary>
    /// Testable core of <see cref="PopulateAudioDevices"/>: starts from the connected device options and
    /// picks the one matching <paramref name="savedDevice"/> (case-insensitively). When the saved device
    /// is absent, appends a "(not connected)" entry and selects it so the name round-trips through Save
    /// unchanged; an empty saved device selects the leading "system default" entry.
    /// </summary>
    internal static (List<AudioDeviceOption> Options, AudioDeviceOption Selected) ResolveAudioDeviceSelection(
        IEnumerable<AudioDeviceOption> connected, string savedDevice)
    {
        var options = new List<AudioDeviceOption>(connected);
        AudioDeviceOption? selected = options.FirstOrDefault(
            o => string.Equals(o.DeviceName, savedDevice, StringComparison.OrdinalIgnoreCase));

        if (selected is null && !string.IsNullOrEmpty(savedDevice))
        {
            selected = new AudioDeviceOption($"{savedDevice} (not connected)", savedDevice);
            options.Add(selected);
        }

        return (options, selected ?? options[0]);
    }

    private void GlossaryBox_TextChanged(object sender, TextChangedEventArgs e) =>
        GlossaryHint.Text = DescribeGlossaryBudget(GlossaryBox.Text);

    private void HotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        _capturingHotkey = true;
        HotkeyButton.Content = "Press a key…";
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_capturingHotkey)
        {
            return;
        }

        // System keys (Alt-combinations) surface through SystemKey; unwrap so they bind too.
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Escape abandons the capture rather than rebinding, leaving the prior key in place.
        if (key == Key.Escape)
        {
            _capturingHotkey = false;
            UpdateHotkeyButton();
            e.Handled = true;
            return;
        }

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk != 0)
        {
            _pttKey = vk;
        }

        _capturingHotkey = false;
        UpdateHotkeyButton();
        e.Handled = true;
    }

    private void UpdateHotkeyButton() => HotkeyButton.Content = DescribeKey(_pttKey);

    /// <summary>Renders a virtual-key code as a readable label for the bind button.</summary>
    internal static string DescribeKey(int vk) => vk switch
    {
        0x5C => "Right Windows",
        0x5B => "Left Windows",
        _ => KeyInterop.KeyFromVirtualKey(vk) is var key && key != Key.None
            ? key.ToString()
            : $"Key 0x{vk:X2}",
    };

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
    /// Persists the current form values through the settings and glossary stores. Returns
    /// <c>true</c> on success; on failure logs, shows a warning, and returns <c>false</c> so the
    /// caller leaves the window open.
    /// </summary>
    private bool TrySave()
    {
        var settings = BuildSettings(
            _pttKey,
            ModelCombo.SelectedItem as WhisperModel,
            MinClipBox.Text,
            ShowIndicatorCheck.IsChecked,
            AudioDeviceCombo.SelectedItem as AudioDeviceOption,
            _discordModeEnabled);

        var glossary = new Glossary { Terms = ParseGlossary(GlossaryBox.Text) };

        try
        {
            _store.Save(settings);
            _glossaryStore.Save(glossary);
            Log.Information(
                "Settings saved (key {Key}, model {Model}, device {Device}, minClip {MinClip} ms, {GlossaryCount} glossary terms)",
                settings.PushToTalkKey, settings.Model,
                settings.AudioDevice.Length == 0 ? "system default" : settings.AudioDevice,
                settings.MinimumClipDurationMs, glossary.Terms.Count);
            SettingsSaved?.Invoke(this, new SettingsSavedEventArgs(settings, glossary));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save settings");
            MessageBox.Show(this, "Could not save settings. See the log for details.", "Bishop Flow",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    // IsCancel only auto-closes a window opened with ShowDialog(); this window is modeless (Show()),
    // so closing on Cancel needs an explicit handler, mirroring SaveButton_Click. Escape still works
    // because IsCancel routes the Escape key to this button, which now also closes the window.
    private void CancelButton_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Testable core of <see cref="TrySave"/>: turns the raw form values into a persisted
    /// <see cref="AppSettings"/>. A null model or device falls back to the documented defaults, and a
    /// non-numeric, blank, or negative minimum-clip entry falls back to the default gate rather than
    /// rejecting the save.
    /// </summary>
    internal static AppSettings BuildSettings(
        int pttKey, WhisperModel? model, string minClipText, bool? showIndicator,
        AudioDeviceOption? audioDevice, bool discordModeEnabled)
    {
        int minClipMs = int.TryParse(minClipText, out int parsed) && parsed >= 0
            ? parsed
            : AppSettings.DefaultMinimumClipDurationMs;

        return new AppSettings
        {
            PushToTalkKey = pttKey,
            MinimumClipDurationMs = minClipMs,
            Model = (model ?? WhisperModel.Default).Id,
            ShowRecordingIndicator = showIndicator ?? AppSettings.DefaultShowRecordingIndicator,
            AudioDevice = audioDevice?.DeviceName ?? AppSettings.DefaultAudioDevice,
            DiscordModeEnabled = discordModeEnabled,
        };
    }

    /// <summary>
    /// Turns the glossary text box (one term per line) into a clean term list: trims each line,
    /// drops blanks, and removes case-insensitive duplicates while preserving the first occurrence's
    /// order and casing.
    /// </summary>
    internal static List<string> ParseGlossary(string text)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var terms = new List<string>();
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
            {
                terms.Add(trimmed);
            }
        }

        return terms;
    }

    /// <summary>
    /// Describes the glossary box's term count against the prompt budget for the live hint. Reuses
    /// <see cref="GlossaryPrompt.Curate"/> so the UI and the transcriber agree on what "fits": when
    /// every term survives curation the hint reassures, and when the tail would be dropped it names
    /// how many terms will actually prime decoding.
    /// </summary>
    internal static string DescribeGlossaryBudget(string text)
    {
        List<string> terms = ParseGlossary(text);
        if (terms.Count == 0)
        {
            return "No glossary terms.";
        }

        int kept = GlossaryPrompt.Curate(terms).Count;
        string plural = terms.Count == 1 ? "term" : "terms";
        return kept < terms.Count
            ? $"{terms.Count} {plural} — only the first {kept} will be used."
            : $"{terms.Count} {plural} — well within budget.";
    }
}
