using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Wafl.Sync;

/// <summary>
/// The Settings window's Sync tab: signing in, the account, and the passphrase. Its actions take effect
/// at once rather than on Save; the values Save takes from it are the server Sign in goes to and Sync
/// automatically. The logic
/// lives in <see cref="SyncFormLogic"/> and <see cref="WordsSync"/>.
/// </summary>
[ExcludeFromCodeCoverage]
internal partial class SyncPanel : UserControl
{
    // Syncing the words with an account, or null when the app hasn't set it up (the tab says so).
    private WordsSync? _sync;

    // Cancels a sign-in waiting on the browser.
    private CancellationTokenSource? _signIn;

    // The passphrase panel: Change passphrase… or Forgot it? when one was clicked, what it's showing,
    // why the last passphrase wasn't used, and whether one is being worked on (a key takes about a second).
    private PassphraseMode? _askedPassphrase;
    private PassphraseMode? _shownPassphrase;
    private string? _passphraseProblem;
    private bool _passphraseBusy;

    public SyncPanel()
    {
        InitializeComponent();
    }

    /// <summary>Raised when the server field or Sync automatically changes, so the window can refresh what depends on it.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// The server typed in the field (the usual one when it's empty), or <c>null</c> when it isn't an
    /// address; Sign in says what's wrong with it.
    /// </summary>
    public string? Server => SyncFormLogic.ParseServer(SyncServerBox.Text);

    /// <summary>The Sync automatically checkbox, saved with the other settings.</summary>
    public bool SyncAutomatically => SyncAutomaticCheck.IsChecked == true;

    /// <summary>
    /// Fills the tab. <paramref name="customServer"/> is the saved server when it isn't the usual one, or
    /// empty. Call once, after the window's <c>InitializeComponent</c>.
    /// </summary>
    public void Initialise(WordsSync? sync, string customServer, bool syncAutomatically)
    {
        _sync = sync;
        SyncServerBox.Text = customServer;
        SyncAutomaticCheck.IsChecked = syncAutomatically;
        SyncServerRow.Visibility = customServer.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_sync is not null)
        {
            _sync.Changed += OnSyncChanged;
        }

        UpdateSyncSection();
    }

    /// <summary>Stops listening to the sync and cancels a sign-in; the window calls it when it closes.</summary>
    public void Release()
    {
        if (_sync is not null)
        {
            _sync.Changed -= OnSyncChanged;
        }

        _signIn?.Cancel();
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
        SyncDeleteSection.Visibility = status.SignedIn ? Visibility.Visible : Visibility.Collapsed;
        if (status.SignedIn)
        {
            SyncAccountText.Text = SyncFormLogic.DescribeAccount(status);
            SyncStatusText.Text = SyncFormLogic.DescribeSync(status, DateTime.Now);
            SyncStatusDot.Fill = (Brush)FindResource(SyncStatusBrush(status));
            SyncHint.Text = string.Empty;
            SyncNowButton.IsEnabled = !status.Syncing && status.Passphrase == PassphraseNeed.None;
        }
        else
        {
            SyncHint.Text = signingIn
                ? "Finish signing in in your browser."
                : SyncFormLogic.DescribeSync(status, DateTime.Now);
        }

        SyncChangePassphraseButton.Visibility = status.HasKey ? Visibility.Visible : Visibility.Collapsed;
        UpdatePassphrasePanel(status);
    }

    // The account's dot: red when the last sync failed, green once synced, grey while waiting.
    private static string SyncStatusBrush(SyncStatus status) =>
        status.Problem is not null ? "FailedBrush"
        : status.Passphrase == PassphraseNeed.None && status.LastSynced is not null ? "ReadyBrush"
        : "MutedBrush";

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
            Window.GetWindow(this),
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

    private void SyncServerBox_TextChanged(object sender, TextChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Signs in through the browser to the server in the field (the usual one when it's empty).</summary>
    private async void SyncSignIn_Click(object sender, RoutedEventArgs e)
    {
        if (_sync is null || _signIn is not null)
        {
            return;
        }

        if (Server is not { } server)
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

    private void SyncAutomatic_Changed(object sender, RoutedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Syncs now, whether or not Sync automatically is on; the card shows how it went.</summary>
    private async void SyncNow_Click(object sender, RoutedEventArgs e)
    {
        if (_sync is null)
        {
            return;
        }

        SyncNowButton.IsEnabled = false;
        try
        {
            await _sync.SyncAsync();
        }
        catch (Exception ex)
        {
            // SyncAsync doesn't throw, but this is async void: log rather than let anything reach the dispatcher.
            Serilog.Log.Error(ex, "Syncing now failed");
        }
    }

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
            Window.GetWindow(this),
            "Delete your Wafl account, and the glossary and replacements kept in it on the server? Every PC signed in to it is signed out. The words on this PC stay. This can't be undone.",
            "Wafl",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        SyncDeleteAccountButton.IsEnabled = false;
        SyncDeleteHint.Text = string.Empty;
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
        if (problem is null)
        {
            SyncHint.Text = "Your account has been deleted.";
        }

        SyncDeleteHint.Text = problem ?? string.Empty;
    }
}
