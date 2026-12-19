using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Input;
using Wafl.Clips;
using Wafl.Pipeline;
using Wafl.Suggestions;
using Wafl.Sync;
using Wafl.Transcription;

namespace Wafl.Settings;

/// <summary>
/// Tray "Settings…" window. Edits an in-memory copy of <see cref="AppSettings"/> and writes it through
/// <see cref="SettingsStore"/> on Save. Four tabs, each a panel from its own slice:
/// <see cref="GeneralPanel"/>; <see cref="WordsPanel"/> (the glossary and replacements, each with a Use
/// checkbox kept in step with the tray), <see cref="HistoryPanel"/> and <see cref="SyncPanel"/>, whose actions take effect at once
/// rather than on Save. Settings that are wired at startup need a restart, so when one changes the Save
/// button reads "Save &amp; restart" and relaunches the app.
/// </summary>
/// <remarks>
/// This code-behind is pure view glue over <see cref="SettingsViewModel"/>: it collects the tabs' values
/// into the view-model and forwards events. The testable behaviour (hotkey capture, save orchestration,
/// the restart rule, model descriptions) lives in the view-model and <see cref="SettingsFormLogic"/>, so
/// this class is excluded from coverage like the app's other WPF shell parts.
/// </remarks>
[ExcludeFromCodeCoverage]
internal partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm;
    private HistoryEntry? _pickedEntry;

    // GPU acceleration on offer, or null before the app has set it up; Save restarts onto the GPU model
    // once it has downloaded.
    private readonly GpuSupport? _gpu;

    // Set once the constructor has populated every tab, so the change events that fire while the tabs
    // are being filled don't push half-initialised values into the view-model.
    private bool _initialised;

    /// <summary>
    /// Raised after a save whose changes need a restart, so the host can relaunch the app to apply them.
    /// The host owns the restart mechanics; this window only signals intent.
    /// </summary>
    public event EventHandler? RestartRequested;

    /// <summary>Raised by "Restart now" once GPU support has downloaded: restart onto the GPU model.</summary>
    public event EventHandler? GpuRestartRequested;

    /// <summary>
    /// Raised after any successful save carrying the persisted values, so the host can refresh its
    /// in-memory copies. Without this the host's cached settings go stale and reopening the window
    /// rebuilds it from pre-save values.
    /// </summary>
    internal event EventHandler<SettingsSavedEventArgs>? SettingsSaved;

    internal SettingsWindow(
        AppSettings settings,
        SettingsStore store,
        WordsService words,
        Task<string> backendResolved,
        ClipLibrary? clips,
        GpuSupport? gpu,
        ReplacementSuggestions? suggestions,
        bool updatesSupported,
        WordsSync? sync,
        TranscriptionHistory history)
    {
        _gpu = gpu;
        _vm = new SettingsViewModel(settings, store, words.GlossaryStore, words.ReplacementsStore);
        _vm.SettingsSaved += (_, e) => SettingsSaved?.Invoke(this, e);

        InitializeComponent();
        // Opens at its designed height, or the screen's working area on a smaller display; it's
        // resizable, and the page scrolls when it doesn't all fit.
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 40);

        GeneralPage.Initialise(_vm, settings, backendResolved, clips, gpu, updatesSupported);
        WordsPage.Initialise(
            words.Glossary, words.Replacements, settings.GlossaryEnabled, settings.ReplacementsEnabled,
            settings.SuggestReplacements, suggestions);
        HistoryPage.Initialise(history, settings.HistoryEnabled, ShowWordsToReplace);
        HistoryPage.Changed += (_, _) => Refresh();
        SyncPage.Initialise(sync, settings.SyncAutomatically);

        GeneralPage.Changed += (_, _) => Refresh();
        GeneralPage.GpuRestartRequested += (_, _) => GpuRestartRequested?.Invoke(this, EventArgs.Empty);
        WordsPage.Changed += (_, _) => Refresh();
        SyncPage.Changed += (_, _) => Refresh();
        Closed += (_, _) =>
        {
            GeneralPage.Release();
            SyncPage.Release();
        };

        GeneralTab.IsChecked = true;

        PreviewKeyDown += OnPreviewKeyDown;

        _initialised = true;
        Refresh();
    }

    // The native caption isn't reached by the XAML theme, so flip it to dark once the HWND exists.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this);
    }

    /// <summary>
    /// Brings the Use glossary and Use replacements checkboxes in line with a tray toggle made while
    /// the window is open, so saving the window doesn't undo it.
    /// </summary>
    public void SetWordToggles(bool glossaryEnabled, bool replacementsEnabled) =>
        WordsPage.SetWordToggles(glossaryEnabled, replacementsEnabled);

    /// <summary>
    /// Brings Discord mode in line with a tray toggle made while the window is open, so saving the window
    /// doesn't undo it. The window has no control for it; the value is only carried through Save.
    /// </summary>
    public void SetDiscordMode(bool enabled) => _vm.DiscordModeEnabled = enabled;

    /// <summary>
    /// Offers the original words of the entry selected from History or the tray.
    /// </summary>
    public void ShowWordsToReplace(HistoryEntry? entry)
    {
        _pickedEntry = entry;
        WordsPage.ShowWordsToReplace(entry?.Raw);
        WordsTab.IsChecked = true;
    }

    public void ShowHistory()
    {
        HistoryTab.IsChecked = true;
        PageScroll.ScrollToTop();
    }

    public void RefreshHistory()
    {
        HistoryPage.Refresh();
        // Drop the word picker when its source is deleted or ages out. Leave edited rows alone.
        if (_pickedEntry is not null && !HistoryPage.ContainsEntry(_pickedEntry))
        {
            _pickedEntry = null;
            WordsPage.ShowWordsToReplace(null);
        }
    }

    /// <summary>A sync replaced this PC's words while the window is open (see <see cref="WordsPanel.ShowSyncedWords"/>).</summary>
    public void ShowSyncedWords(SharedWords words) => WordsPage.ShowSyncedWords(words);

    // Raised while InitializeComponent is still building the window, before the pages exist.
    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (GeneralPage is null || WordsPage is null || HistoryPage is null || SyncPage is null)
        {
            return;
        }

        GeneralPage.Visibility = GeneralTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        WordsPage.Visibility = WordsTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        HistoryPage.Visibility = HistoryTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SyncPage.Visibility = SyncTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageScroll.ScrollToTop();
    }

    /// <summary>
    /// Re-derives everything that depends on other fields: each tab's own (the General tab's key row and
    /// model description, the Words tab's hints, which depend on the chosen model too) and the Save
    /// button's label.
    /// </summary>
    private void Refresh()
    {
        if (!_initialised)
        {
            return;
        }

        PushFormIntoViewModel();
        GeneralPage.Refresh();
        WordsPage.Refresh(gpu: _vm.Model?.UsesGpu == true);

        SaveOutcome outcome = DecideSave();
        SaveButton.Content = outcome == SaveOutcome.Close ? "Save" : "Save & restart";
        RestartHint.Text = outcome == SaveOutcome.RestartOntoGpu
            ? "Wafl will restart on the GPU model."
            : "Wafl will restart to apply this.";
        RestartHint.Visibility = outcome == SaveOutcome.Close ? Visibility.Hidden : Visibility.Visible;
    }

    private SaveOutcome DecideSave() => SettingsFormLogic.DecideSave(_vm.RequiresRestart(), _gpu?.State);

    /// <summary>Copies every tab's values into the view-model.</summary>
    private void PushFormIntoViewModel()
    {
        GeneralPage.PushInto(_vm);
        _vm.GlossaryText = WordsPage.GlossaryText;
        _vm.GlossaryEnabled = WordsPage.GlossaryEnabled;
        _vm.ReplacementsEnabled = WordsPage.ReplacementsEnabled;
        _vm.SuggestReplacements = WordsPage.SuggestReplacements;
        _vm.ReplacementRows = WordsPage.ReplacementRows;
        _vm.ArrivedWhileOpen = WordsPage.ArrivedWhileOpen;
        _vm.HistoryEnabled = HistoryPage.HistoryEnabled;
        _vm.SyncAutomatically = SyncPage.SyncAutomatically;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (GeneralPage.HandleKey(e))
        {
            Refresh();
            e.Handled = true;
        }
    }

    /// <summary>
    /// Saves, then either relaunches the app (when a change needs it — see
    /// <see cref="SettingsViewModel.RequiresRestart"/>) or just closes. A failed save keeps the window
    /// open with a warning.
    /// </summary>
    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        PushFormIntoViewModel();
        SaveOutcome outcome = DecideSave();

        if (!_vm.TrySave())
        {
            MessageBox.Show(this, "Could not save settings. See the log for details.", "Wafl",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        switch (outcome)
        {
            case SaveOutcome.RestartOntoGpu:
                GpuRestartRequested?.Invoke(this, EventArgs.Empty);
                break;
            case SaveOutcome.Restart:
                RestartRequested?.Invoke(this, EventArgs.Empty);
                break;
            default:
                Close();
                break;
        }
    }

    // IsCancel only auto-closes a window opened with ShowDialog(); this window is modeless (Show()),
    // so closing on Cancel needs an explicit handler. Escape still works because IsCancel routes the
    // Escape key to this button.
    private void CancelButton_Click(object sender, RoutedEventArgs e) => Close();
}
