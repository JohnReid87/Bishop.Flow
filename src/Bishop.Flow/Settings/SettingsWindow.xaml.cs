using System.Windows;
using System.Windows.Input;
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

    private int _pttKey;
    private bool _capturingHotkey;

    public SettingsWindow(AppSettings settings, SettingsStore store)
    {
        _store = store;

        InitializeComponent();

        _pttKey = settings.PushToTalkKey;
        UpdateHotkeyButton();

        ModelCombo.ItemsSource = WhisperModel.All;
        ModelCombo.SelectedItem = WhisperModel.FromId(settings.Model);

        MinClipBox.Text = settings.MinimumClipDurationMs.ToString();

        PreviewKeyDown += OnPreviewKeyDown;
    }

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
    private static string DescribeKey(int vk) => vk switch
    {
        0x5C => "Right Windows",
        0x5B => "Left Windows",
        _ => KeyInterop.KeyFromVirtualKey(vk) is var key && key != Key.None
            ? key.ToString()
            : $"Key 0x{vk:X2}",
    };

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var model = ModelCombo.SelectedItem as WhisperModel ?? WhisperModel.Default;

        // A non-numeric or blank entry falls back to the default gate rather than rejecting Save.
        int minClipMs = int.TryParse(MinClipBox.Text, out int parsed) && parsed >= 0
            ? parsed
            : AppSettings.DefaultMinimumClipDurationMs;

        var settings = new AppSettings
        {
            PushToTalkKey = _pttKey,
            MinimumClipDurationMs = minClipMs,
            Model = model.Id,
        };

        try
        {
            _store.Save(settings);
            Log.Information("Settings saved (key {Key}, model {Model}, minClip {MinClip} ms)", _pttKey, model.Id, minClipMs);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save settings.json");
            MessageBox.Show(this, "Could not save settings. See the log for details.", "Bishop Flow",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Close();
    }
}
