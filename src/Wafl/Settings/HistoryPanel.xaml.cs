using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Wafl.Injection;
using Wafl.Pipeline;

namespace Wafl.Settings;

[ExcludeFromCodeCoverage]
internal partial class HistoryPanel : UserControl
{
    private TranscriptionHistory _history = null!;
    private Action<HistoryEntry> _replace = null!;

    public HistoryPanel() => InitializeComponent();

    public event EventHandler? Changed;

    public bool HistoryEnabled => KeepHistory.IsChecked == true;

    public void Initialise(TranscriptionHistory history, bool enabled, Action<HistoryEntry> replace)
    {
        _history = history;
        _replace = replace;
        KeepHistory.IsChecked = enabled;
        Refresh();
    }

    public void Refresh()
    {
        HistoryEntry[] entries = _history.Snapshot();
        Entries.ItemsSource = entries;
        ClearButton.IsEnabled = entries.Length > 0;
        Summary.Text = entries.Length switch
        {
            0 => "No dictations yet",
            1 => "1 dictation",
            _ => $"{entries.Length} dictations",
        };
    }

    public bool ContainsEntry(HistoryEntry entry) => Entries.Items.Contains(entry);

    private void OnChanged(object sender, RoutedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    private static HistoryEntry Entry(object sender) => (HistoryEntry)((Button)sender).DataContext;

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            WindowsTextInjectionPlatform.CopyTranscript(Entry(sender).Text);
            ((Button)sender).Content = "Copied";
        }
        catch (ExternalException)
        {
            MessageBox.Show(Window.GetWindow(this), "The clipboard is busy. Try copying again.",
                "Wafl", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Copy_LostFocus(object sender, RoutedEventArgs e) => ((Button)sender).Content = "Copy";

    private void Replace_Click(object sender, RoutedEventArgs e) => _replace(Entry(sender));

    private void Delete_Click(object sender, RoutedEventArgs e) => _history.Delete(Entry(sender));

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this), "Clear all dictations, including the last one used by Paste last?",
                "Clear history", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
        {
            _history.Clear();
        }
    }
}
