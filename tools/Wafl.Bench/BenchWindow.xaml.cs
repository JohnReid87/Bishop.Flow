using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Wafl.Clips;
using Wafl.Infrastructure;
using Wafl.Settings;
using Wafl.Status;
using Wafl.Tray;

namespace Wafl.Bench;

/// <summary>
/// The bench's home, opened by <c>bench.ps1</c> with no command: every command as a button, the review
/// windows opening beside it and the measuring commands printing to its output pane, so nothing needs
/// the command line. The command line still has every option (<c>bench.ps1 help</c>).
/// </summary>
[ExcludeFromCodeCoverage]
internal partial class BenchWindow : Window
{
    private readonly ClipLibrary _library;
    private readonly AppPaths _paths;
    private readonly string _benchFolder;
    private readonly BenchOptions _options;
    private bool _running;

    public BenchWindow(ClipLibrary library, AppPaths paths, string benchFolder, BenchOptions options)
    {
        _library = library;
        _paths = paths;
        _benchFolder = benchFolder;
        _options = options;

        InitializeComponent();
        Mark.Source = TrayIconImageFactory.CreateFrames(AppStatus.Idle)[0];
        UpdateSummary();
    }

    // Wafl's dark caption, as on its Settings window.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this);
    }

    /// <summary>"181 clips · 179 reviewed, 2 unclear · 78 disputed by another engine, 12 checked".</summary>
    private void UpdateSummary()
    {
        IReadOnlyList<(string Id, SavedClip Clip)> clips = _library.List();
        var opinions = new SecondOpinions(Path.Combine(_benchFolder, "compare"));
        var text = new StringBuilder($"{clips.Count} clips · {clips.Count(c => c.Clip.Reference is not null || c.Clip.Unclear)} reviewed");
        int unclear = clips.Count(c => c.Clip.Unclear);
        if (unclear > 0)
        {
            text.Append($", {unclear} unclear");
        }

        if (opinions.Any)
        {
            var disputed = clips.Where(c => !c.Clip.Unclear && opinions.Disagrees(c.Id, ReviewSession.StartingText(c.Clip))).ToList();
            text.Append($" · {disputed.Count} disputed by another engine, {clips.Count(c => opinions.IsChecked(c.Id))} checked");
        }
        else
        {
            text.Append(" · other engines not run yet");
        }

        Summary.Text = text.ToString();
    }

    private void Review_Click(object sender, RoutedEventArgs e) => OpenReview(_options with { Disagreements = false });

    private void SecondPass_Click(object sender, RoutedEventArgs e) => OpenReview(_options with { Disagreements = true });

    private void OpenReview(BenchOptions options)
    {
        if (_library.List().Count == 0)
        {
            Output.AppendText($"No clips in {_library.DirectoryPath}.{Environment.NewLine}");
            return;
        }

        var window = new ReviewWindow(_library, _paths, options) { Owner = null };
        window.Closed += (_, _) => UpdateSummary();
        window.Show();
    }

    private async void Compare_Click(object sender, RoutedEventArgs e) =>
        await RunAsync("Comparing engines", () => CompareCommand.RunAsync(_library, _benchFolder, _options));

    private async void Run_Click(object sender, RoutedEventArgs e) =>
        await RunAsync("Benchmarking Wafl's model", () => RunCommand.RunAsync(_library, _paths, _benchFolder, _options));

    private async void Uncertain_Click(object sender, RoutedEventArgs e) =>
        await RunAsync("Scoring unsure words", () => UncertainCommand.RunAsync(_library, _paths, _options));

    private async void Results_Click(object sender, RoutedEventArgs e) =>
        await RunAsync("Past runs", () => Task.FromResult(ResultsCommand.Run(_benchFolder)));

    private void Clear_Click(object sender, RoutedEventArgs e) => Output.Clear();

    /// <summary>
    /// Runs a measuring command on a worker thread with its console output shown in the output pane. One
    /// at a time: they share the console, and each keeps the CPU or GPU busy.
    /// </summary>
    private async Task RunAsync(string title, Func<Task<int>> command)
    {
        if (_running)
        {
            return;
        }

        _running = true;
        SetCommandsEnabled(false);
        RunningText.Text = $"{title}…";
        Output.AppendText($"── {title} ──{Environment.NewLine}");
        TextWriter console = Console.Out, errors = Console.Error;
        var pane = new PaneWriter(Output);
        Console.SetOut(pane);
        Console.SetError(pane);
        try
        {
            await Task.Run(command);
        }
        catch (Exception ex)
        {
            pane.WriteLine(ex is BenchUsageException ? ex.Message : ex.ToString());
        }
        finally
        {
            Console.SetOut(console);
            Console.SetError(errors);
            pane.WriteLine();
            _running = false;
            SetCommandsEnabled(true);
            RunningText.Text = "";
            UpdateSummary();
        }
    }

    private void SetCommandsEnabled(bool enabled)
    {
        foreach (Button button in new[] { CompareButton, RunButton, UncertainButton, ResultsButton })
        {
            button.IsEnabled = enabled;
        }
    }

    /// <summary>Console output, appended to the pane on the UI thread and kept scrolled to the end.</summary>
    private sealed class PaneWriter(TextBox pane) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value) => Write(value.ToString());

        public override void Write(string? value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            pane.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                pane.AppendText(value);
                pane.ScrollToEnd();
            });
        }
    }
}
