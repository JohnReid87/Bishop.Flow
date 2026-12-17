using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Wafl.Audio;
using Wafl.Clips;
using Wafl.Infrastructure;
using Wafl.Transcription;

namespace Wafl.Settings;

/// <summary>
/// The Settings window's General tab: push-to-talk, microphone, the speech model and GPU support, startup
/// and updates, and the advanced options. Pure view glue over the window's <see cref="SettingsViewModel"/>,
/// like the window itself.
/// </summary>
[ExcludeFromCodeCoverage]
internal partial class GeneralPanel : UserControl
{
    private static readonly Brush ReadyBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
    private static readonly Brush FailedBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x73, 0x73));

    private SettingsViewModel _vm = null!;

    // The saved-clips folder, or null when the dictation graph isn't up (the delete row is hidden).
    private ClipLibrary? _clips;

    // GPU acceleration on offer, or null before the app has set it up (the GPU row stays hidden).
    private GpuSupport? _gpu;

    // The model the running app loaded (the open-time setting), so the status line can say when the
    // dropdown has moved to a different model that only loads after a restart.
    private ParakeetModel _runningModel = null!;
    private string _runningStatus = "Loading…";
    private Brush _runningStatusBrush = null!;

    public GeneralPanel()
    {
        InitializeComponent();
    }

    /// <summary>Raised when any field changes, so the window can refresh what depends on it.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised by "Restart now" once GPU support has downloaded: restart onto the GPU model.</summary>
    public event EventHandler? GpuRestartRequested;

    /// <summary>
    /// Fills the fields from <paramref name="settings"/>. Call once, after the window's
    /// <c>InitializeComponent</c>; the window ignores <see cref="Changed"/> until it has finished.
    /// </summary>
    public void Initialise(
        SettingsViewModel vm,
        AppSettings settings,
        Task<string> backendResolved,
        ClipLibrary? clips,
        GpuSupport? gpu,
        bool updatesSupported)
    {
        _vm = vm;
        _clips = clips;
        _gpu = gpu;
        _runningModel = SpeechModels.FromId(settings.Model);
        _runningStatusBrush = StatusDot.Fill;

        // The status starts at "Loading…" (set in XAML) and updates in place once warm-up resolves, so
        // opening the window mid-warm-up still lands on the real value without reopening.
        _ = ShowBackendAsync(backendResolved);

        UpdateHotkeyButton();
        UpdatePasteHotkeyButton();

        (List<PttTriggerOption> triggerOptions, PttTriggerOption selectedTrigger) =
            SettingsFormLogic.ResolveTriggerSelection(settings.PushToTalkTrigger.MouseButton);
        TriggerCombo.ItemsSource = triggerOptions;
        TriggerCombo.SelectedItem = selectedTrigger;

        ModelCombo.ItemsSource = SpeechModels.All;
        ModelCombo.SelectedItem = SpeechModels.FromId(settings.Model);

        PopulateAudioDevices(settings.AudioDevice);

        MinClipBox.Text = settings.MinimumClipDurationMs.ToString();

        (List<CpuThreadsOption> threadOptions, CpuThreadsOption selectedThreads) =
            SettingsFormLogic.ResolveCpuThreadsSelection(
                settings.CpuInferenceThreads, Environment.ProcessorCount, ProcessorTopology.PerformanceCoreCount());
        CpuThreadsCombo.ItemsSource = threadOptions;
        CpuThreadsCombo.SelectedItem = selectedThreads;

        ShowIndicatorCheck.IsChecked = settings.ShowRecordingIndicator;
        PlaySoundsCheck.IsChecked = settings.PlaySounds;
        StartWithWindowsCheck.IsChecked = settings.StartWithWindows;
        CheckForUpdatesCheck.IsChecked = settings.CheckForUpdates;
        CheckForUpdatesCheck.Visibility = updatesSupported ? Visibility.Visible : Visibility.Collapsed;
        SaveClipsCheck.IsChecked = settings.SaveClips;
        UpdateClipsSummary();

        if (_gpu is not null)
        {
            _gpu.Changed += OnGpuChanged;
            UpdateGpuRow();
        }
    }

    /// <summary>Stops listening to the app's services; the window calls it when it closes.</summary>
    public void Release()
    {
        if (_gpu is not null)
        {
            _gpu.Changed -= OnGpuChanged;
        }
    }

    /// <summary>Copies the tab's fields into the view-model.</summary>
    public void PushInto(SettingsViewModel vm)
    {
        vm.Model = ModelCombo.SelectedItem as ParakeetModel;
        vm.MouseButton = (TriggerCombo.SelectedItem as PttTriggerOption)?.MouseButton;
        vm.MinClipText = MinClipBox.Text;
        vm.CpuThreadsText = (CpuThreadsCombo.SelectedItem as CpuThreadsOption)?.Value.ToString() ?? "0";
        vm.ShowIndicator = ShowIndicatorCheck.IsChecked;
        vm.PlaySounds = PlaySoundsCheck.IsChecked;
        vm.StartWithWindows = StartWithWindowsCheck.IsChecked;
        vm.CheckForUpdates = CheckForUpdatesCheck.IsChecked;
        vm.SaveClips = SaveClipsCheck.IsChecked;
        vm.AudioDevice = AudioDeviceCombo.SelectedItem as AudioDeviceOption;
    }

    /// <summary>Re-derives what depends on other fields: the key row (keyboard trigger only), the model
    /// description, and the running model's status.</summary>
    public void Refresh()
    {
        KeyRow.Visibility = _vm.MouseButton is null ? Visibility.Visible : Visibility.Collapsed;
        ModelDescription.Text = _vm.Model is { } model ? SettingsFormLogic.DescribeModel(model) : string.Empty;
        ShowStatus();
    }

    /// <summary>
    /// Feeds a key press to a hotkey capture in progress. Returns whether it was used, so the window marks
    /// it handled. The window sends every key, wherever the focus is.
    /// </summary>
    public bool HandleKey(KeyEventArgs e)
    {
        if (_vm.CaptureHotkey(e.Key, e.SystemKey))
        {
            UpdateHotkeyButton();
            return true;
        }

        if (_vm.CapturePasteHotkey(e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            UpdatePasteHotkeyButton();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Awaits the transcription service's resolved backend and shows it as the model's live status: a
    /// green "Ready" line on success, a red "Failed to load" if warm-up faulted. Called on the UI thread,
    /// so the continuation resumes there and updates the label in place.
    /// </summary>
    private async Task ShowBackendAsync(Task<string> backendResolved)
    {
        try
        {
            _runningStatus = SettingsFormLogic.DescribeRunningStatus(await backendResolved);
            _runningStatusBrush = ReadyBrush;
        }
        catch
        {
            _runningStatus = "Failed to load — see the log";
            _runningStatusBrush = FailedBrush;
        }

        ShowStatus();
    }

    /// <summary>
    /// Shows the running model's status — or, when the dropdown has moved to another model, that the
    /// new one loads (downloading first if needed) after the restart.
    /// </summary>
    private void ShowStatus()
    {
        if (_vm.Model is { } selected && !ReferenceEquals(selected, _runningModel))
        {
            BackendLabel.Text = "Loads after restart";
            StatusDot.Fill = (Brush)FindResource("MutedBrush");
            return;
        }

        BackendLabel.Text = _runningStatus;
        StatusDot.Fill = _runningStatusBrush;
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

    private void OnFormChanged(object sender, RoutedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    // GpuSupport raises Changed on a background thread.
    // The window refreshes too: once the download finishes, Save turns into "Save & restart".
    private void OnGpuChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        UpdateGpuRow();
        Changed?.Invoke(this, EventArgs.Empty);
    });

    private void UpdateGpuRow()
    {
        GpuRowView? view = _gpu is null
            ? null
            : SettingsFormLogic.DescribeGpuSupport(
                _gpu.State, _gpu.BytesDownloaded, _gpu.DownloadBytes, _gpu.Error, _gpu.BytesPerSecond, _gpu.Installing);
        if (view is null)
        {
            GpuRow.Visibility = Visibility.Collapsed;
            return;
        }

        GpuRow.Visibility = Visibility.Visible;
        GpuText.Text = view.Text;
        GpuButton.Content = view.Button;
        GpuProgress.Visibility = view.Percent is null ? Visibility.Collapsed : Visibility.Visible;
        GpuProgress.Value = view.Percent ?? 0;
    }

    private void GpuButton_Click(object sender, RoutedEventArgs e)
    {
        switch (_gpu?.State)
        {
            case GpuSupportState.Available or GpuSupportState.Failed:
                _ = _gpu.DownloadAsync();
                break;
            case GpuSupportState.Downloading:
                _gpu.Cancel();
                break;
            case GpuSupportState.Downloaded:
                GpuRestartRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private void UpdateClipsSummary()
    {
        if (_clips is null)
        {
            ClipsRow.Visibility = Visibility.Collapsed;
            return;
        }

        (int count, long bytes) = _clips.Measure();
        ClipsSummary.Text = count == 0
            ? "No clips saved"
            : $"{count} {(count == 1 ? "clip" : "clips")} saved ({bytes / (1024.0 * 1024.0):F1} MB)";
        DeleteClipsButton.IsEnabled = count > 0;
    }

    private void DeleteClipsButton_Click(object sender, RoutedEventArgs e)
    {
        (int count, _) = _clips!.Measure();
        MessageBoxResult answer = MessageBox.Show(
            Window.GetWindow(this),
            $"Delete all {count} saved {(count == 1 ? "clip" : "clips")}, including any you've reviewed? This can't be undone.",
            "Wafl",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (answer == MessageBoxResult.OK)
        {
            _clips.DeleteAll();
        }

        UpdateClipsSummary();
    }

    private void HotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        _vm.BeginHotkeyCapture();
        UpdateHotkeyButton();
    }

    private void PasteHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        _vm.BeginPasteHotkeyCapture();
        UpdatePasteHotkeyButton();
    }

    private void UpdateHotkeyButton() => HotkeyButton.Content = _vm.HotkeyButtonLabel;

    private void UpdatePasteHotkeyButton() => PasteHotkeyButton.Content = _vm.PasteHotkeyButtonLabel;
}
