using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wafl.Audio;
using Wafl.Clips;
using Wafl.Infrastructure;
using Wafl.Suggestions;
using Wafl.Sync;
using Wafl.Transcription;

namespace Wafl.Settings;

/// <summary>
/// Tray "Settings…" window. Edits an in-memory copy of <see cref="AppSettings"/> and writes it through
/// <see cref="SettingsStore"/> on Save. Two tabs: General, and Words (the glossary and replacements,
/// each with a Use checkbox kept in step with the tray). Settings that are wired at startup need a
/// restart, so when one changes the Save button reads "Save &amp; restart" and relaunches the app.
/// </summary>
/// <remarks>
/// This code-behind is pure view glue over <see cref="SettingsViewModel"/>: it binds controls to the
/// view-model and forwards events. The testable behaviour (hotkey capture, save orchestration, the
/// restart rule, model descriptions) lives in the view-model and <see cref="SettingsFormLogic"/>, so
/// this class is excluded from coverage like the app's other WPF shell parts.
/// </remarks>
[ExcludeFromCodeCoverage]
internal partial class SettingsWindow : Window
{
    private static readonly Brush ReadyBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
    private static readonly Brush FailedBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x73, 0x73));

    private readonly SettingsViewModel _vm;

    // The replacements table's rows, edited in place by the row text boxes' bindings.
    private readonly ObservableCollection<ReplacementRow> _replacementRows = [];

    // The last dictation's words offered by the tray's "Add replacement…", and the row being filled
    // from them; null until the window is asked to show them.
    private ReplacementWordPicker? _wordPicker;
    private ReplacementRow? _pickedRow;

    // A chosen file's words, compared with the form, while the import choices are showing.
    private WordsImport? _pendingImport;

    // The saved-clips folder, or null when the dictation graph isn't up (the delete row is hidden).
    private readonly ClipLibrary? _clips;

    // GPU acceleration on offer, or null before the app has set it up (the GPU row stays hidden).
    private readonly GpuSupport? _gpu;

    // Replacement suggestions, or null when the dictation graph isn't up (the section shows none).
    private readonly ReplacementSuggestions? _suggestions;
    private readonly ObservableCollection<ReplacementSuggestion> _suggestionRows = [];

    // Syncing the words with an account, or null when the app hasn't set it up (the section is hidden).
    private readonly WordsSync? _sync;

    // The Words lists as they were when the window opened, or last came in from a sync: a sync that
    // finds the form untouched since then refreshes it.
    private SharedWords _openedWords;

    // Cancels a sign-in waiting on the browser.
    private CancellationTokenSource? _signIn;

    // The passphrase panel: Change passphrase… or Forgot it? when one was clicked, what it's showing,
    // why the last passphrase wasn't used, and whether one is being worked on (a key takes about a second).
    private PassphraseMode? _askedPassphrase;
    private PassphraseMode? _shownPassphrase;
    private string? _passphraseProblem;
    private bool _passphraseBusy;

    // The model the running app loaded (the open-time setting), so the status line can say when the
    // dropdown has moved to a different model that only loads after a restart.
    private readonly ParakeetModel _runningModel;
    private string _runningStatus = "Loading…";
    private Brush _runningStatusBrush;

    // Set once the constructor has populated every control, so the change handlers that fire while
    // the controls are being filled don't push half-initialised values into the view-model.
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
        Glossary glossary,
        GlossaryStore glossaryStore,
        Replacements replacements,
        ReplacementsStore replacementsStore,
        Task<string> backendResolved,
        ClipLibrary? clips,
        GpuSupport? gpu,
        ReplacementSuggestions? suggestions,
        bool updatesSupported,
        WordsSync? sync)
    {
        _sync = sync;
        _openedWords = new SharedWords([.. glossary.Terms], [.. replacements.Rules]);
        _suggestions = suggestions;
        _vm = new SettingsViewModel(settings, store, glossaryStore, replacementsStore);
        _clips = clips;
        _gpu = gpu;
        _runningModel = SpeechModels.FromId(settings.Model);
        _vm.SettingsSaved += (_, e) => SettingsSaved?.Invoke(this, e);

        InitializeComponent();
        // Opens at its designed height, or the screen's working area on a smaller display; it's
        // resizable, and the page scrolls when it doesn't all fit.
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 40);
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
            Closed += (_, _) => _gpu.Changed -= OnGpuChanged;
            UpdateGpuRow();
        }

        // The glossary edits as plain text, one term per line — no extra collection plumbing.
        GlossaryBox.Text = string.Join(Environment.NewLine, glossary.Terms);
        UseGlossaryCheck.IsChecked = settings.GlossaryEnabled;

        foreach (ReplacementRule rule in replacements.Rules)
        {
            _replacementRows.Add(new ReplacementRow { Replace = rule.Replace, With = rule.With, Join = rule.Join });
        }

        ReplacementsList.ItemsSource = _replacementRows;
        UseReplacementsCheck.IsChecked = settings.ReplacementsEnabled;

        SuggestReplacementsCheck.IsChecked = settings.SuggestReplacements;
        SuggestionsList.ItemsSource = _suggestionRows;
        LoadSuggestions();

        SyncServerBox.Text = settings.SyncServer == AppSettings.DefaultSyncServer ? string.Empty : settings.SyncServer;
        SyncServerRow.Visibility = SyncServerBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_sync is not null)
        {
            _sync.Changed += OnSyncChanged;
            Closed += (_, _) =>
            {
                _sync.Changed -= OnSyncChanged;
                _signIn?.Cancel();
            };
        }

        UpdateSyncSection();

        GeneralTab.IsChecked = true;

        PreviewKeyDown += OnPreviewKeyDown;

        _initialised = true;
        Refresh();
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

    /// <summary>Any control changed: push the form into the view-model and refresh the dependent UI.</summary>
    private void OnFormChanged(object sender, RoutedEventArgs e) => Refresh();

    private void GlossaryBox_TextChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void ReplacementText_Changed(object sender, TextChangedEventArgs e) => Refresh();

    /// <summary>
    /// Brings the Use glossary and Use replacements checkboxes in line with a tray toggle made while
    /// the window is open, so saving the window doesn't undo it.
    /// </summary>
    public void SetWordToggles(bool glossaryEnabled, bool replacementsEnabled)
    {
        UseGlossaryCheck.IsChecked = glossaryEnabled;
        UseReplacementsCheck.IsChecked = replacementsEnabled;
    }

    // Raised while InitializeComponent is still building the window, before the pages exist.
    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (GeneralPage is null || WordsPage is null)
        {
            return;
        }

        bool words = WordsTab.IsChecked == true;
        GeneralPage.Visibility = words ? Visibility.Collapsed : Visibility.Visible;
        WordsPage.Visibility = words ? Visibility.Visible : Visibility.Collapsed;
        PageScroll.ScrollToTop();
    }

    /// <summary>Adds an empty row and puts the cursor in its Replace box.</summary>
    private void AddReplacement_Click(object sender, RoutedEventArgs e)
    {
        var row = new ReplacementRow();
        _replacementRows.Add(row);
        Refresh();
        FocusRowBox(row, with: false);
    }

    /// <summary>
    /// Switches to the Words tab and offers the words of <paramref name="transcript"/> (the last
    /// dictation, as the model wrote it) to click into a new replacement. Called by the tray's
    /// <c>Add replacement…</c>, on a fresh or an already-open window.
    /// </summary>
    public void ShowWordsToReplace(string? transcript)
    {
        _wordPicker = new ReplacementWordPicker(transcript);
        _pickedRow = null;
        PickWordsList.ItemsSource = _wordPicker.Words.Select((word, index) => new PickableWord(index, word)).ToList();
        PickWordsPanel.Visibility = _wordPicker.Words.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        WordsTab.IsChecked = true;
    }

    /// <summary>
    /// A word from the last dictation was clicked: it starts a replacement (reusing an empty last row
    /// rather than piling up blanks) or, for the next word along, extends the phrase in the same row.
    /// The cursor goes to the With box, ready to type the fix.
    /// </summary>
    private void PickWord_Click(object sender, RoutedEventArgs e)
    {
        if (_wordPicker is null || ((FrameworkElement)sender).DataContext is not PickableWord word)
        {
            return;
        }

        ReplacementRow? current = _pickedRow is not null && _replacementRows.Contains(_pickedRow) ? _pickedRow : null;
        (string replace, bool extends) = _wordPicker.Pick(word.Index, current?.Replace);

        if (!extends || current is null)
        {
            current = _replacementRows.LastOrDefault() is { Replace.Length: 0, With.Length: 0 } empty
                ? empty
                : new ReplacementRow();
            if (!_replacementRows.Contains(current))
            {
                _replacementRows.Add(current);
            }
        }

        current.Replace = replace;
        _pickedRow = current;
        Refresh();
        FocusRowBox(current, with: true);
    }

    private void LoadSuggestions()
    {
        _suggestionRows.Clear();
        foreach (ReplacementSuggestion suggestion in _suggestions?.Current() ?? [])
        {
            _suggestionRows.Add(suggestion);
        }

        ForgetUnsureWordsButton.IsEnabled = _suggestions is not null;
    }

    /// <summary>
    /// Adds a replacement row for the suggested word (reusing an empty last row) with the cursor in its
    /// With box. Once saved, the replacement covers the word and it isn't suggested again.
    /// </summary>
    private void AddSuggestion_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ReplacementSuggestion suggestion)
        {
            return;
        }

        ReplacementRow row = _replacementRows.LastOrDefault() is { Replace.Length: 0, With.Length: 0 } empty
            ? empty
            : new ReplacementRow();
        if (!_replacementRows.Contains(row))
        {
            _replacementRows.Add(row);
        }

        row.Replace = suggestion.Spelling;
        _suggestionRows.Remove(suggestion);
        Refresh();
        FocusRowBox(row, with: true);
    }

    private void DismissSuggestion_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ReplacementSuggestion suggestion)
        {
            _suggestions?.Dismiss(suggestion.Key);
            _suggestionRows.Remove(suggestion);
            Refresh();
        }
    }

    private void ForgetUnsureWords_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult answer = MessageBox.Show(
            this,
            "Forget every word Wafl has kept count of, including suggestions you've dismissed? This can't be undone.",
            "Wafl",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (answer == MessageBoxResult.OK)
        {
            _suggestions?.Clear();
            LoadSuggestions();
            Refresh();
        }
    }

    /// <summary>Puts the cursor in <paramref name="row"/>'s Replace or With box, once it's laid out.</summary>
    private void FocusRowBox(ReplacementRow row, bool with) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (ReplacementsList.ItemContainerGenerator.ContainerFromItem(row) is FrameworkElement container
                && FindDescendants<TextBox>(container).ElementAtOrDefault(with ? 1 : 0) is { } box)
            {
                box.BringIntoView();
                box.Focus();
                box.SelectAll();
            }
        });
    private void RemoveReplacement_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ReplacementRow row)
        {
            _replacementRows.Remove(row);
            Refresh();
        }
    }

    /// <summary>
    /// A sync replaced this PC's words while the window is open. If the Words lists haven't been touched,
    /// they show the new words; otherwise the edits stay, and Save keeps what arrived alongside them.
    /// </summary>
    public void ShowSyncedWords(SharedWords words)
    {
        PushFormIntoViewModel();
        var form = new SharedWords(GlossaryFormLogic.Parse(GlossaryBox.Text), ReplacementsFormLogic.Parse(_vm.ReplacementRows));
        if (!WordsSync.Same(form, _openedWords))
        {
            _vm.ArrivedWhileOpen = words;
            return;
        }

        _openedWords = words;
        _vm.ArrivedWhileOpen = null;
        GlossaryBox.Text = string.Join(Environment.NewLine, words.Glossary ?? []);
        _replacementRows.Clear();
        foreach (ReplacementRule rule in words.Replacements ?? [])
        {
            _replacementRows.Add(new ReplacementRow { Replace = rule.Replace, With = rule.With, Join = rule.Join });
        }

        Refresh();
    }

    // WordsSync raises Changed on any thread.
    private void OnSyncChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(UpdateSyncSection);

    private void UpdateSyncSection()
    {
        if (_sync is null)
        {
            SyncSignedOutPanel.IsEnabled = false;
            SyncSignedInPanel.Visibility = Visibility.Collapsed;
            SyncHint.Text = "Sync isn't available until Wafl has finished starting.";
            return;
        }

        SyncStatus status = _sync.Status;
        bool signingIn = _signIn is not null;
        SyncSignedOutPanel.Visibility = status.SignedIn ? Visibility.Collapsed : Visibility.Visible;
        SyncSignedInPanel.Visibility = status.SignedIn ? Visibility.Visible : Visibility.Collapsed;
        SyncSignInButton.IsEnabled = !signingIn;
        SyncServerBox.IsEnabled = !signingIn;
        SyncCancelSignInButton.Visibility = signingIn ? Visibility.Visible : Visibility.Collapsed;
        SyncAccountText.Text = status.SignedIn ? SyncFormLogic.DescribeAccount(status) : string.Empty;
        SyncHint.Text = signingIn
            ? "Finish signing in in your browser."
            : SyncFormLogic.DescribeSync(status, DateTime.Now);
        SyncChangePassphraseButton.Visibility = status.HasKey ? Visibility.Visible : Visibility.Collapsed;
        UpdatePassphrasePanel(status);
    }

    private void UpdatePassphrasePanel(SyncStatus status)
    {
        // Change needs the key, and Forgot it? is only for a PC waiting to enter the passphrase; either
        // can stop applying under it (a change on another PC, a sign-out).
        if ((_askedPassphrase == PassphraseMode.Change && !status.HasKey)
            || (_askedPassphrase == PassphraseMode.Reset && status.Passphrase != PassphraseNeed.Enter))
        {
            _askedPassphrase = null;
        }

        PassphraseMode? mode = SyncFormLogic.PanelMode(status, _askedPassphrase);
        if (mode != _shownPassphrase)
        {
            _shownPassphrase = mode;
            SyncPassphraseBox.Clear();
            SyncPassphraseAgainBox.Clear();
            SyncSuggestionBox.Clear();
            SyncSuggestionRow.Visibility = Visibility.Collapsed;
        }

        SyncPassphrasePanel.Visibility = mode is null ? Visibility.Collapsed : Visibility.Visible;
        if (mode is not { } shown)
        {
            return;
        }

        bool choosing = shown != PassphraseMode.Enter;
        SyncPassphraseTitle.Text = SyncFormLogic.PanelTitle(shown);
        SyncPassphraseAgainLabel.Visibility = choosing ? Visibility.Visible : Visibility.Collapsed;
        SyncPassphraseAgainBox.Visibility = choosing ? Visibility.Visible : Visibility.Collapsed;
        SyncSuggestButton.Visibility = choosing ? Visibility.Visible : Visibility.Collapsed;
        SyncPassphraseCancelButton.Visibility = shown is PassphraseMode.Change or PassphraseMode.Reset ? Visibility.Visible : Visibility.Collapsed;
        SyncForgotLinkText.Visibility = shown == PassphraseMode.Enter ? Visibility.Visible : Visibility.Collapsed;
        SyncPassphraseButton.Content = SyncFormLogic.PanelButton(shown);
        SyncPassphrasePanel.IsEnabled = !_passphraseBusy;
        SyncPassphraseNote.Text = _passphraseBusy
            ? (choosing ? "Encrypting your words…" : "Checking the passphrase…")
            : _passphraseProblem ?? SyncFormLogic.PassphraseNote;
    }

    /// <summary>Chooses, enters, changes or resets the passphrase, as the panel is showing.</summary>
    private async void SyncPassphrase_Click(object sender, RoutedEventArgs e)
    {
        if (_sync is null || _passphraseBusy || _shownPassphrase is not { } mode)
        {
            return;
        }

        string passphrase = SyncPassphraseBox.Password;
        string? problem = mode == PassphraseMode.Enter
            ? (WordsCipher.Prepare(passphrase).Length == 0 ? "Type your passphrase first." : null)
            : SyncFormLogic.CheckNewPassphrase(passphrase, SyncPassphraseAgainBox.Password);
        if (problem is null)
        {
            _passphraseBusy = true;
            _passphraseProblem = null;
            UpdateSyncSection();
            try
            {
                problem = mode switch
                {
                    PassphraseMode.Choose => await _sync.ChoosePassphraseAsync(passphrase),
                    PassphraseMode.Enter => await _sync.EnterPassphraseAsync(passphrase),
                    PassphraseMode.Change => await _sync.ChangePassphraseAsync(passphrase),
                    _ => await _sync.ResetPassphraseAsync(passphrase),
                };
            }
            catch (Exception ex)
            {
                // async void: log rather than let it reach the dispatcher.
                Serilog.Log.Error(ex, "Using the passphrase failed");
                problem = "Couldn't use the passphrase. See the log for details.";
            }
            finally
            {
                _passphraseBusy = false;
            }

            if (!IsLoaded)
            {
                return;
            }

            if (problem is null)
            {
                _askedPassphrase = null;
            }
        }

        _passphraseProblem = problem;
        UpdateSyncSection();
    }

    private void SyncSuggest_Click(object sender, RoutedEventArgs e)
    {
        string suggestion = PassphraseSuggestion.Next();
        SyncPassphraseBox.Password = suggestion;
        SyncPassphraseAgainBox.Password = suggestion;
        SyncSuggestionBox.Text = suggestion;
        SyncSuggestionRow.Visibility = Visibility.Visible;
    }

    private void SyncCopySuggestion_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // Kept out of clipboard history and cloud clipboard, as transcripts are.
            var data = new DataObject();
            data.SetText(SyncSuggestionBox.Text, TextDataFormat.UnicodeText);
            Clipboard.SetDataObject(Injection.TextInjector.ExcludeFromClipboardHistory(data), copy: true);
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            // Another app holding the clipboard; the words are still there to select and copy.
            Serilog.Log.Warning(ex, "Couldn't copy the suggested passphrase");
        }
    }

    private void SyncChangePassphrase_Click(object sender, RoutedEventArgs e) => AskPassphrase(PassphraseMode.Change);

    private void SyncPassphraseCancel_Click(object sender, RoutedEventArgs e) => AskPassphrase(null);

    private void SyncForgot_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult answer = MessageBox.Show(
            this,
            "Replace the words in your account with this PC's, under a new passphrase? Words that only your other PCs have come back when you enter the new passphrase on them.",
            "Wafl",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK)
        {
            AskPassphrase(PassphraseMode.Reset);
        }
    }

    private void AskPassphrase(PassphraseMode? mode)
    {
        _askedPassphrase = mode;
        _passphraseProblem = null;
        UpdateSyncSection();
        if (mode is not null)
        {
            SyncPassphraseBox.Focus();
        }
    }

    private void SyncServerLink_Click(object sender, RoutedEventArgs e)
    {
        SyncServerRow.Visibility = Visibility.Visible;
        SyncServerBox.Focus();
    }

    private void SyncServerBox_TextChanged(object sender, TextChangedEventArgs e) => Refresh();

    /// <summary>Signs in through the browser to the server in the field (the usual one when it's empty).</summary>
    private async void SyncSignIn_Click(object sender, RoutedEventArgs e)
    {
        if (_sync is null || _signIn is not null)
        {
            return;
        }

        if (SyncFormLogic.ParseServer(SyncServerBox.Text) is not { } server)
        {
            SyncHint.Text = "That isn't a server address. It should look like https://wafl.example.com.";
            return;
        }

        _signIn = new CancellationTokenSource();
        UpdateSyncSection();
        string? problem;
        try
        {
            problem = await _sync.SignInAsync(server, new LoopbackSignIn(), _signIn.Token);
        }
        catch (OperationCanceledException)
        {
            problem = null;
        }
        catch (Exception ex)
        {
            // async void: log rather than let it reach the dispatcher.
            Serilog.Log.Error(ex, "Signing in failed");
            problem = "Couldn't sign in. See the log for details.";
        }
        finally
        {
            _signIn.Dispose();
            _signIn = null;
        }

        if (!IsLoaded)
        {
            return;
        }

        UpdateSyncSection();
        if (problem is not null)
        {
            SyncHint.Text = problem;
        }
    }

    private void SyncCancelSignIn_Click(object sender, RoutedEventArgs e) => _signIn?.Cancel();

    private async void SyncSignOut_Click(object sender, RoutedEventArgs e)
    {
        if (_sync is null)
        {
            return;
        }

        SyncSignOutButton.IsEnabled = false;
        try
        {
            await _sync.SignOutAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Signing out failed");
        }
        finally
        {
            SyncSignOutButton.IsEnabled = true;
        }
    }

    private async void SyncDeleteAccount_Click(object sender, RoutedEventArgs e)
    {
        if (_sync is null)
        {
            return;
        }

        MessageBoxResult answer = MessageBox.Show(
            this,
            "Delete your Wafl account, and the glossary and replacements kept in it on the server? Every PC signed in to it is signed out. The words on this PC stay. This can't be undone.",
            "Wafl",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        SyncDeleteAccountButton.IsEnabled = false;
        string? problem;
        try
        {
            problem = await _sync.DeleteAccountAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Deleting the account failed");
            problem = "Couldn't delete the account. See the log for details.";
        }
        finally
        {
            SyncDeleteAccountButton.IsEnabled = true;
        }

        UpdateSyncSection();
        SyncHint.Text = problem ?? "Your account has been deleted.";
    }

    /// <summary>Saves the glossary and replacements, as the form has them now, to a file.</summary>
    private void ExportWords_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export glossary and replacements",
            FileName = "Wafl words.json",
            DefaultExt = ".json",
            Filter = "Wafl words (*.json)|*.json",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        PushFormIntoViewModel();
        try
        {
            File.WriteAllText(dialog.FileName, WordsDocument.Write(GlossaryFormLogic.Parse(GlossaryBox.Text), _vm.ReplacementRows));
            ShareHint.Text = $"Exported to {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShareHint.Text = $"Couldn't save that file: {ex.Message}";
        }
    }

    /// <summary>
    /// Reads a chosen file and shows what's in it, compared with the form, for the user to choose the
    /// glossary, the replacements or both. Nothing changes until Import.
    /// </summary>
    private void ImportWords_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import glossary and replacements",
            Filter = "Wafl words (*.json)|*.json|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        SharedWords? words;
        try
        {
            words = WordsDocument.Read(File.ReadAllText(dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShareHint.Text = $"Couldn't open that file: {ex.Message}";
            return;
        }

        if (words is null)
        {
            ShareHint.Text = "That file isn't a glossary and replacements exported from Wafl.";
            return;
        }

        PushFormIntoViewModel();
        _pendingImport = WordsDocument.Compare(words, GlossaryFormLogic.Parse(GlossaryBox.Text), _vm.ReplacementRows);
        ImportFileText.Text = $"In {Path.GetFileName(dialog.FileName)}. Choose what to import:";
        ImportGlossaryCheck.Content = WordsTransfer.DescribeGlossary(_pendingImport);
        ImportGlossaryCheck.IsEnabled = _pendingImport.NewTerms.Count > 0;
        ImportGlossaryCheck.IsChecked = _pendingImport.NewTerms.Count > 0;
        ImportReplacementsCheck.Content = WordsTransfer.DescribeReplacements(_pendingImport);
        ImportReplacementsCheck.IsEnabled = _pendingImport.NewRules.Count > 0;
        ImportReplacementsCheck.IsChecked = _pendingImport.NewRules.Count > 0;
        ShareHint.Text = string.Empty;
        ImportPanel.Visibility = Visibility.Visible;
        UpdateImportButton();
        ImportPanel.BringIntoView();
    }

    private void ImportChoice_Changed(object sender, RoutedEventArgs e) => UpdateImportButton();

    private void UpdateImportButton() =>
        ImportConfirmButton.IsEnabled = ImportGlossaryCheck.IsChecked == true || ImportReplacementsCheck.IsChecked == true;

    /// <summary>Adds the chosen lists' new entries to the form, for Save to keep or Cancel to drop.</summary>
    private void ImportConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingImport is not { } import)
        {
            return;
        }

        List<string> terms = ImportGlossaryCheck.IsChecked == true ? import.NewTerms : [];
        List<ReplacementRule> rules = ImportReplacementsCheck.IsChecked == true ? import.NewRules : [];
        if (terms.Count > 0)
        {
            string glossary = GlossaryBox.Text.TrimEnd();
            GlossaryBox.Text = string.Join(Environment.NewLine, glossary.Length > 0 ? [glossary, .. terms] : terms);
        }

        // An empty row left at the end would sit among the imported ones, so it goes (it's ignored on save).
        ReplacementRow? empty = _replacementRows.LastOrDefault() is { Replace.Length: 0, With.Length: 0 } last ? last : null;
        if (empty is not null && rules.Count > 0)
        {
            _replacementRows.Remove(empty);
        }

        foreach (ReplacementRule rule in rules)
        {
            _replacementRows.Add(new ReplacementRow { Replace = rule.Replace, With = rule.With, Join = rule.Join });
        }

        CloseImport();
        ShareHint.Text = WordsTransfer.DescribeImported(terms.Count, rules.Count);
        Refresh();
    }

    private void ImportCancel_Click(object sender, RoutedEventArgs e) => CloseImport();

    private void CloseImport()
    {
        _pendingImport = null;
        ImportPanel.Visibility = Visibility.Collapsed;
    }

    // Depth-first, in visual order: a replacement row's Replace box comes before its With box.
    private static IEnumerable<T> FindDescendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (T nested in FindDescendants<T>(child))
            {
                yield return nested;
            }
        }
    }

    /// <summary>
    /// Re-derives everything that depends on other fields: the key row (keyboard trigger only), the
    /// model description, the glossary hint, and the Save button's label.
    /// </summary>
    private void Refresh()
    {
        if (!_initialised)
        {
            return;
        }

        PushFormIntoViewModel();

        KeyRow.Visibility = _vm.MouseButton is null ? Visibility.Visible : Visibility.Collapsed;

        ModelDescription.Text = _vm.Model is { } model ? SettingsFormLogic.DescribeModel(model) : string.Empty;

        GlossaryHint.Text = GlossaryFormLogic.DescribeHint(
            GlossaryBox.Text, gpu: _vm.Model?.UsesGpu == true, enabled: _vm.GlossaryEnabled);
        ReplacementsHint.Text = ReplacementsFormLogic.DescribeHint(_vm.ReplacementRows, _vm.ReplacementsEnabled);
        ReplacementsHeader.Visibility = _replacementRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SuggestionsHint.Text = ReplacementsFormLogic.DescribeSuggestions(_suggestionRows.Count, _vm.SuggestReplacements);
        SuggestionsBox.Visibility = _vm.SuggestReplacements && _suggestionRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowStatus();

        SaveOutcome outcome = DecideSave();
        SaveButton.Content = outcome == SaveOutcome.Close ? "Save" : "Save & restart";
        RestartHint.Text = outcome == SaveOutcome.RestartOntoGpu
            ? "Wafl will restart on the GPU model."
            : "Wafl will restart to apply this.";
        RestartHint.Visibility = outcome == SaveOutcome.Close ? Visibility.Hidden : Visibility.Visible;
    }

    private SaveOutcome DecideSave() => SettingsFormLogic.DecideSave(_vm.RequiresRestart(), _gpu?.State);

    /// <summary>Copies the live control values into the view-model.</summary>
    private void PushFormIntoViewModel()
    {
        _vm.Model = ModelCombo.SelectedItem as ParakeetModel;
        _vm.MouseButton = (TriggerCombo.SelectedItem as PttTriggerOption)?.MouseButton;
        _vm.MinClipText = MinClipBox.Text;
        _vm.CpuThreadsText = (CpuThreadsCombo.SelectedItem as CpuThreadsOption)?.Value.ToString() ?? "0";
        _vm.ShowIndicator = ShowIndicatorCheck.IsChecked;
        _vm.PlaySounds = PlaySoundsCheck.IsChecked;
        _vm.StartWithWindows = StartWithWindowsCheck.IsChecked;
        _vm.CheckForUpdates = CheckForUpdatesCheck.IsChecked;
        _vm.SaveClips = SaveClipsCheck.IsChecked;
        _vm.AudioDevice = AudioDeviceCombo.SelectedItem as AudioDeviceOption;
        _vm.GlossaryText = GlossaryBox.Text;
        _vm.GlossaryEnabled = UseGlossaryCheck.IsChecked == true;
        _vm.ReplacementsEnabled = UseReplacementsCheck.IsChecked == true;
        _vm.SuggestReplacements = SuggestReplacementsCheck.IsChecked == true;
        _vm.ReplacementRows = [.. _replacementRows.Select(row => new ReplacementRule(row.Replace, row.With, row.Join))];
        // An address that doesn't parse is left as it was; Sign in says what's wrong with it.
        _vm.SyncServer = SyncFormLogic.ParseServer(SyncServerBox.Text) ?? _vm.SyncServer;
    }

    // GpuSupport raises Changed on a background thread.
    // Refresh too: once the download finishes, Save turns into "Save & restart".
    private void OnGpuChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        UpdateGpuRow();
        Refresh();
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
            this,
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

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm.CaptureHotkey(e.Key, e.SystemKey))
        {
            UpdateHotkeyButton();
            Refresh();
            e.Handled = true;
        }
        else if (_vm.CapturePasteHotkey(e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            UpdatePasteHotkeyButton();
            Refresh();
            e.Handled = true;
        }
    }

    private void UpdateHotkeyButton() => HotkeyButton.Content = _vm.HotkeyButtonLabel;

    private void UpdatePasteHotkeyButton() => PasteHotkeyButton.Content = _vm.PasteHotkeyButtonLabel;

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
