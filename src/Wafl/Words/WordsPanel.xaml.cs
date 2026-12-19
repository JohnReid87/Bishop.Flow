using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Wafl.Suggestions;
using Wafl.Sync;

namespace Wafl.Words;

/// <summary>
/// The Settings window's Words tab: the glossary and replacements, each with a Use checkbox kept in step
/// with the tray, the selected dictation's words to click into a replacement, and replacement suggestions.
/// The window reads the tab's values when it saves; the logic lives in <see cref="GlossaryFormLogic"/>,
/// <see cref="ReplacementsFormLogic"/> and <see cref="ReplacementWordPicker"/>.
/// </summary>
[ExcludeFromCodeCoverage]
internal partial class WordsPanel : UserControl
{
    // The replacements table's rows, edited in place by the row text boxes' bindings.
    private readonly ObservableCollection<ReplacementRow> _replacementRows = [];

    private readonly ObservableCollection<ReplacementSuggestion> _suggestionRows = [];

    // Replacement suggestions, or null when the dictation graph isn't up (the section shows none).
    private ReplacementSuggestions? _suggestions;

    // The selected dictation's words offered by the tray's "Add replacement…", and the row being filled
    // from them; null until the tab is asked to show them.
    private ReplacementWordPicker? _wordPicker;
    private ReplacementRow? _pickedRow;

    // The lists as they were when the window opened, or last came in from a sync: a sync that finds the
    // form untouched since then refreshes it.
    private SharedWords _openedWords = new([], []);

    public WordsPanel()
    {
        InitializeComponent();
    }

    /// <summary>Raised when any field changes, so the window can refresh what depends on it.</summary>
    public event EventHandler? Changed;

    /// <summary>The glossary box's text, one term per line.</summary>
    public string GlossaryText => GlossaryBox.Text;

    public bool GlossaryEnabled => UseGlossaryCheck.IsChecked == true;

    public bool ReplacementsEnabled => UseReplacementsCheck.IsChecked == true;

    public bool SuggestReplacements => SuggestReplacementsCheck.IsChecked == true;

    /// <summary>The replacements table as typed, blank and half-filled rows included.</summary>
    public IReadOnlyList<ReplacementRule> ReplacementRows =>
        [.. _replacementRows.Select(row => new ReplacementRule(row.Replace, row.With, row.Join))];

    /// <summary>
    /// The words a sync brought to this PC after the tab had been edited, or <c>null</c>. Save keeps their
    /// additions alongside the form's.
    /// </summary>
    public SharedWords? ArrivedWhileOpen { get; private set; }

    /// <summary>
    /// Fills the tab. Call once, after the window's <c>InitializeComponent</c>; the window ignores
    /// <see cref="Changed"/> until it has finished.
    /// </summary>
    public void Initialise(
        Glossary glossary,
        Replacements replacements,
        bool glossaryEnabled,
        bool replacementsEnabled,
        bool suggestReplacements,
        ReplacementSuggestions? suggestions)
    {
        _suggestions = suggestions;
        _openedWords = new SharedWords([.. glossary.Terms], [.. replacements.Rules]);

        // The glossary edits as plain text, one term per line — no extra collection plumbing.
        GlossaryBox.Text = string.Join(Environment.NewLine, glossary.Terms);
        UseGlossaryCheck.IsChecked = glossaryEnabled;

        foreach (ReplacementRule rule in replacements.Rules)
        {
            _replacementRows.Add(new ReplacementRow { Replace = rule.Replace, With = rule.With, Join = rule.Join });
        }

        ReplacementsList.ItemsSource = _replacementRows;
        UseReplacementsCheck.IsChecked = replacementsEnabled;

        SuggestReplacementsCheck.IsChecked = suggestReplacements;
        SuggestionsList.ItemsSource = _suggestionRows;
        LoadSuggestions();
    }

    /// <summary>Re-derives the hints and what's shown, from the tab's fields.</summary>
    /// <param name="gpu">Whether the model chosen on the General tab runs on the GPU, which makes the
    /// glossary costlier.</param>
    public void Refresh(bool gpu)
    {
        GlossaryHint.Text = GlossaryFormLogic.DescribeHint(GlossaryBox.Text, gpu, GlossaryEnabled);
        ReplacementsHint.Text = ReplacementsFormLogic.DescribeHint(ReplacementRows, ReplacementsEnabled);
        ReplacementsHeader.Visibility = _replacementRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SuggestionsHint.Text = ReplacementsFormLogic.DescribeSuggestions(_suggestionRows.Count, SuggestReplacements);
        SuggestionsBox.Visibility = SuggestReplacements && _suggestionRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Brings the Use glossary and Use replacements checkboxes in line with a tray toggle made while
    /// the window is open, so saving the window doesn't undo it.
    /// </summary>
    public void SetWordToggles(bool glossaryEnabled, bool replacementsEnabled)
    {
        UseGlossaryCheck.IsChecked = glossaryEnabled;
        UseReplacementsCheck.IsChecked = replacementsEnabled;
    }

    /// <summary>
    /// Offers the words of <paramref name="transcript"/> (the selected dictation, as the model wrote it) to
    /// click into a new replacement.
    /// </summary>
    public void ShowWordsToReplace(string? transcript)
    {
        _wordPicker = new ReplacementWordPicker(transcript);
        _pickedRow = null;
        PickWordsList.ItemsSource = _wordPicker.Words.Select((word, index) => new PickableWord(index, word)).ToList();
        PickWordsPanel.Visibility = _wordPicker.Words.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// A sync replaced this PC's words while the window is open. If the lists haven't been touched, they
    /// show the new words; otherwise the edits stay, and Save keeps what arrived alongside them.
    /// </summary>
    public void ShowSyncedWords(SharedWords words)
    {
        var form = new SharedWords(GlossaryFormLogic.Parse(GlossaryBox.Text), ReplacementsFormLogic.Parse(ReplacementRows));
        if (!WordsSync.Same(form, _openedWords))
        {
            ArrivedWhileOpen = words;
            return;
        }

        _openedWords = words;
        ArrivedWhileOpen = null;
        GlossaryBox.Text = string.Join(Environment.NewLine, words.Glossary ?? []);
        _replacementRows.Clear();
        foreach (ReplacementRule rule in words.Replacements ?? [])
        {
            _replacementRows.Add(new ReplacementRow { Replace = rule.Replace, With = rule.With, Join = rule.Join });
        }

        OnChanged();
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private void OnFormChanged(object sender, RoutedEventArgs e) => OnChanged();

    private void GlossaryBox_TextChanged(object sender, TextChangedEventArgs e) => OnChanged();

    private void ReplacementText_Changed(object sender, TextChangedEventArgs e) => OnChanged();

    /// <summary>Adds an empty row and puts the cursor in its Replace box.</summary>
    private void AddReplacement_Click(object sender, RoutedEventArgs e)
    {
        var row = new ReplacementRow();
        _replacementRows.Add(row);
        OnChanged();
        FocusRowBox(row, with: false);
    }

    /// <summary>
    /// A word from the selected dictation was clicked: it starts a replacement (reusing an empty last row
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
            current = EmptyLastRowOrNew();
        }

        current.Replace = replace;
        _pickedRow = current;
        OnChanged();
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

        ReplacementRow row = EmptyLastRowOrNew();
        row.Replace = suggestion.Spelling;
        _suggestionRows.Remove(suggestion);
        OnChanged();
        FocusRowBox(row, with: true);
    }

    private void DismissSuggestion_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ReplacementSuggestion suggestion)
        {
            _suggestions?.Dismiss(suggestion.Key);
            _suggestionRows.Remove(suggestion);
            OnChanged();
        }
    }

    private void ForgetUnsureWords_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult answer = MessageBox.Show(
            Window.GetWindow(this),
            "Forget every word Wafl has kept count of, including suggestions you've dismissed? This can't be undone.",
            "Wafl",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (answer == MessageBoxResult.OK)
        {
            _suggestions?.Clear();
            LoadSuggestions();
            OnChanged();
        }
    }

    private void RemoveReplacement_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ReplacementRow row)
        {
            _replacementRows.Remove(row);
            OnChanged();
        }
    }

    /// <summary>The last row when it's still empty, else a new one at the end.</summary>
    private ReplacementRow EmptyLastRowOrNew()
    {
        if (_replacementRows.LastOrDefault() is { Replace.Length: 0, With.Length: 0 } empty)
        {
            return empty;
        }

        var row = new ReplacementRow();
        _replacementRows.Add(row);
        return row;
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
}
