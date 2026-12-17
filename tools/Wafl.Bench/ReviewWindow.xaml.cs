using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Wafl.Clips;
using Wafl.Infrastructure;
using Wafl.Settings;
using Wafl.Status;
using Wafl.Transcription;
using Wafl.Tray;

namespace Wafl.Bench;

/// <summary>
/// The review window <c>bench.ps1 review</c> opens: every saved clip down the left, and for the selected
/// one its audio (played on selection), the model's text with the words it was unsure of highlighted, and
/// an edit box holding the text to save as the clip's reference. A developer tool: it isn't part of the
/// app, and only reads the app's clips folder and speech model.
/// </summary>
/// <remarks>The list and saving live in <see cref="ReviewSession"/>; this is the WPF glue around it.</remarks>
[ExcludeFromCodeCoverage]
internal partial class ReviewWindow : Window
{
    private static readonly Brush UnsureBackground = new SolidColorBrush(Color.FromRgb(0x5C, 0x45, 0x10));
    private static readonly Brush UnsureForeground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD5, 0x80));
    private static readonly Brush DifferBackground = new SolidColorBrush(Color.FromRgb(0x1B, 0x3A, 0x5C));
    private static readonly Brush DifferForeground = new SolidColorBrush(Color.FromRgb(0x90, 0xCA, 0xF9));

    private readonly ReviewSession _session;
    private readonly ClipLibrary _library;
    private readonly AppPaths _paths;
    private readonly BenchOptions _options;
    private readonly double _below;

    // Each clip is scored once, when first shown; the model loads in the background meanwhile.
    private readonly Dictionary<string, IReadOnlyList<ScoredWord>> _scores = [];
    private ParakeetTranscriptionService? _service;
    private string _modelStatus = "Loading the speech model…";

    private ClipPlayer? _player;
    private ReviewItem? _current;

    public ReviewWindow(ClipLibrary library, AppPaths paths, BenchOptions options)
    {
        _library = library;
        _paths = paths;
        _options = options;
        _below = options.Below / 100.0;
        var opinions = new SecondOpinions(Path.Combine(paths.LocalRoot, "bench", "compare"));
        _session = new ReviewSession(library, opinions.Any ? opinions : null, options.Disagreements);

        InitializeComponent();
        Mark.Source = TrayIconImageFactory.CreateFrames(AppStatus.Idle)[0];
        HeardLabel.Text = $"WHAT THE MODEL HEARD · UNDER {options.Below}% SURE HIGHLIGHTED";
        ClipList.ItemsSource = _session.Items;
        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _player?.Dispose();
            _service?.Dispose();
        };
        UpdateProgress();
        if (options.Disagreements && _session.Opinions is null)
        {
            StatusText.Text = "No other engines' versions yet: run bench.ps1 compare first.";
        }
    }

    // Wafl's dark caption, as on its Settings window.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ClipList.SelectedItem = _session.NextUnreviewed() ?? _session.Items.FirstOrDefault();
        ClipList.ScrollIntoView(ClipList.SelectedItem);

        try
        {
            (_service, _, _) = await RunCommand.LoadAsync(_paths, _options);
            _modelStatus = _service is null ? "The speech model didn't load; see the console." : "";
        }
        catch (Exception ex)
        {
            _modelStatus = $"The speech model didn't load: {ex.Message}";
        }

        await ShowHeardAsync();
    }

    private async void ClipList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        _player?.Dispose();
        _player = null;
        _current = ClipList.SelectedItem as ReviewItem;
        if (_current is null)
        {
            ClipDetails.Text = "";
            HeardText.Inlines.Clear();
            EditBox.Text = "";
            ShowOpinions(null);
            return;
        }

        SavedClip clip = _current.Clip;
        ClipDetails.Text =
            $"{clip.RecordedAt.ToLocalTime():dddd d MMMM, HH:mm:ss} · {clip.AudioSeconds:F1} s · {clip.Model}" +
            (clip.GlossaryEnabled ? " + glossary" : "");
        EditBox.Text = ReviewSession.StartingText(clip);
        StatusText.Text = "";
        EditBox.Focus();
        EditBox.CaretIndex = EditBox.Text.Length;
        ShowOpinions(_current);

        try
        {
            _player = new ClipPlayer(_library.ReadAudio(_current.Id));
        }
        catch (Exception ex) when (ex is IOException or FormatException or InvalidOperationException)
        {
            StatusText.Text = $"Couldn't play this clip: {ex.Message}";
        }

        await ShowHeardAsync();
    }

    /// <summary>
    /// Shows the model's text for the selected clip with its unsure words highlighted, scoring the clip
    /// first if it hasn't been. Until the model has loaded, it shows the text saved with the clip.
    /// </summary>
    private async Task ShowHeardAsync()
    {
        ReviewItem? item = _current;
        if (item is null)
        {
            return;
        }

        if (!_scores.ContainsKey(item.Id) && _service is not null)
        {
            ShowPlain(item.Clip.Transcript, "Scoring…");
            if (await _service.TranscribeScoredAsync(_library.ReadAudio(item.Id)) is { } scored)
            {
                _scores[item.Id] = scored.Words;
            }

            // The selection may have moved on while it scored.
            if (!ReferenceEquals(item, _current))
            {
                return;
            }
        }

        if (!_scores.TryGetValue(item.Id, out IReadOnlyList<ScoredWord>? words))
        {
            ShowPlain(item.Clip.Transcript, _modelStatus);
            return;
        }

        HeardText.Inlines.Clear();
        foreach (ScoredWord word in words)
        {
            var run = new Run(word.Text) { ToolTip = $"{word.Confidence:P0} sure" };
            if (word.Confidence < _below)
            {
                run.Background = UnsureBackground;
                run.Foreground = UnsureForeground;
                run.Cursor = Cursors.Hand;
                run.MouseLeftButtonDown += (_, e) =>
                {
                    SelectInEditBox(word.Text);
                    e.Handled = true;
                };
            }

            HeardText.Inlines.Add(run);
            HeardText.Inlines.Add(new Run(" "));
        }

        if (words.Count == 0)
        {
            ShowPlain(null, "");
        }
    }

    /// <summary>
    /// Lists the other engines' versions of <paramref name="item"/>, the words that differ from its saved
    /// text highlighted, each with a button to put that version in the edit box.
    /// </summary>
    private void ShowOpinions(ReviewItem? item)
    {
        OpinionsList.Items.Clear();
        IReadOnlyList<SecondOpinion> opinions = item is null ? [] : _session.OpinionsOf(item);
        OpinionsPanel.Visibility = opinions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var muted = (Brush)FindResource("MutedBrush");
        foreach (SecondOpinion opinion in opinions)
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 22 };
            for (int i = 0; i < opinion.Words.Count; i++)
            {
                var run = new Run(opinion.Words[i]);
                if (opinion.Wrong[i])
                {
                    run.Background = DifferBackground;
                    run.Foreground = DifferForeground;
                }

                text.Inlines.Add(run);
                text.Inlines.Add(new Run(" "));
            }

            if (!opinion.Differs)
            {
                text.Inlines.Add(new Run("   agrees") { Foreground = muted });
            }
            else if (!opinion.Wrong.Any(wrong => wrong))
            {
                text.Inlines.Add(new Run("   leaves words out") { Foreground = muted });
            }

            var use = new Button { Content = "Use", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
            use.Click += (_, _) =>
            {
                EditBox.Text = opinion.Text;
                EditBox.Focus();
                EditBox.CaretIndex = EditBox.Text.Length;
            };

            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(use, Dock.Right);
            row.Children.Add(use);
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = opinion.Engine, Foreground = muted, FontSize = 11 });
            body.Children.Add(text);
            row.Children.Add(body);
            OpinionsList.Items.Add(row);
        }
    }

    private void ShowPlain(string? text, string note)
    {
        HeardText.Inlines.Clear();
        HeardText.Inlines.Add(new Run(string.IsNullOrEmpty(text) ? "(nothing heard)" : text));
        if (note.Length > 0)
        {
            HeardText.Inlines.Add(new Run($"   {note}") { Foreground = (Brush)FindResource("MutedBrush") });
        }
    }

    /// <summary>Selects the first occurrence of <paramref name="word"/> (punctuation aside) in the edit box.</summary>
    private void SelectInEditBox(string word)
    {
        string target = UncertainWords.Key(word);
        int at = EditBox.Text.IndexOf(target, StringComparison.OrdinalIgnoreCase);
        EditBox.Focus();
        if (at >= 0)
        {
            EditBox.Select(at, target.Length);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Enter when !ctrl:
                SaveAndNext();
                break;
            case Key.R when ctrl:
                _player?.Replay();
                break;
            case Key.U when ctrl:
                MarkUnclearAndNext();
                break;
            case Key.Down when ctrl:
                Move(+1);
                break;
            case Key.Up when ctrl:
                Move(-1);
                break;
            case Key.Escape:
                Revert();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void SaveAndNext()
    {
        if (_current is not { } item)
        {
            return;
        }

        _session.Save(item, EditBox.Text);
        GoToNext(item, "Saved.");
    }

    private void MarkUnclearAndNext()
    {
        if (_current is not { } item)
        {
            return;
        }

        _session.MarkUnclear(item);
        GoToNext(item, "Marked unclear.");
    }

    private void GoToNext(ReviewItem after, string done)
    {
        UpdateProgress();
        ShowOpinions(after);
        ReviewItem? next = _session.NextUnreviewed(after);
        if (next is null)
        {
            StatusText.Text = _session.DisagreementsOnly
                ? $"{done} Every disagreement is checked."
                : $"{done} Every clip is reviewed.";
            return;
        }

        Select(next);
    }

    private void Move(int step)
    {
        int index = ClipList.SelectedIndex + step;
        if (index >= 0 && index < _session.Items.Count)
        {
            Select(_session.Items[index]);
        }
    }

    private void Select(ReviewItem item)
    {
        ClipList.SelectedItem = item;
        ClipList.ScrollIntoView(item);
    }

    private void Revert()
    {
        if (_current is not null)
        {
            EditBox.Text = ReviewSession.StartingText(_current.Clip);
            EditBox.CaretIndex = EditBox.Text.Length;
        }
    }

    private void UpdateProgress() => ProgressText.Text = _session.Progress;

    private void Save_Click(object sender, RoutedEventArgs e) => SaveAndNext();

    private void Replay_Click(object sender, RoutedEventArgs e)
    {
        _player?.Replay();
        EditBox.Focus();
    }

    private void Next_Click(object sender, RoutedEventArgs e) => Move(+1);

    private void Revert_Click(object sender, RoutedEventArgs e) => Revert();

    private void Unclear_Click(object sender, RoutedEventArgs e) => MarkUnclearAndNext();

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_current is not { } item)
        {
            return;
        }

        if (MessageBox.Show(this, "Delete this clip's audio and text? This can't be undone.", "Wafl clip review",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
        {
            return;
        }

        int index = _session.Items.IndexOf(item);
        _player?.Dispose();
        _player = null;
        _session.Delete(item);
        UpdateProgress();
        if (_session.Items.Count > 0)
        {
            Select(_session.Items[Math.Min(index, _session.Items.Count - 1)]);
        }
    }
}
