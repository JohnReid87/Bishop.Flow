using System.Windows.Input;
using Wafl.Audio;
using Wafl.Input;
using Wafl.Transcription;
using Serilog;

namespace Wafl.Settings;

/// <summary>
/// View-independent presenter behind <see cref="SettingsWindow"/>. Holds the window's editable state
/// (the captured hotkey and whether a capture is in progress, the chosen model/device/indicator, and
/// the raw min-clip and glossary text, the replacement rows), runs the hotkey-capture state machine,
/// and orchestrates the save through the injected <see cref="SettingsStore"/>,
/// <see cref="GlossaryStore"/> and <see cref="ReplacementsStore"/> seams. Keeping
/// this off the <see cref="System.Windows.Window"/> lets the behaviour be unit-tested without driving
/// a live window, so the code-behind reduces to view wiring.
/// </summary>
internal sealed class SettingsViewModel
{
    private readonly SettingsStore _store;
    private readonly GlossaryStore _glossaryStore;
    private readonly ReplacementsStore _replacementsStore;

    // The settings as they were when the window opened — what the running app is using — so the
    // window can tell whether the user's edits need a restart to apply.
    private readonly AppSettings _saved;

    public SettingsViewModel(
        AppSettings settings, SettingsStore store, GlossaryStore glossaryStore, ReplacementsStore replacementsStore)
    {
        _store = store;
        _glossaryStore = glossaryStore;
        _replacementsStore = replacementsStore;
        _saved = settings;

        PttKey = settings.PushToTalkKey;
        ToggleDictation = settings.ToggleDictation;
        PasteHotkey = settings.PasteLastTranscriptChord;
        MouseButton = settings.PushToTalkTrigger.MouseButton;
        DiscordModeEnabled = settings.DiscordModeEnabled;
        GlossaryEnabled = settings.GlossaryEnabled;
        ReplacementsEnabled = settings.ReplacementsEnabled;
        SuggestReplacements = settings.SuggestReplacements;
        SyncAutomatically = settings.SyncAutomatically;
        HistoryEnabled = settings.HistoryEnabled;
    }

    /// <summary>Whether the words sync by themselves: the Sync tab's Sync automatically checkbox.</summary>
    public bool SyncAutomatically { get; set; }

    public bool HistoryEnabled { get; set; }

    /// <summary>
    /// The words a sync brought to this PC after the Words tab had been edited, or <c>null</c>. Save
    /// keeps their additions alongside the form's (see <see cref="Sync.WordsSync.Reconcile"/>).
    /// </summary>
    public SharedWords? ArrivedWhileOpen { get; set; }

    /// <summary>
    /// Whether Discord mode is on. It's toggled from the tray, not this window: carried through Save, and
    /// kept in step with a tray toggle made while the window is open, so saving doesn't undo it.
    /// </summary>
    public bool DiscordModeEnabled { get; set; }

    /// <summary>Whether the glossary is on: the Use glossary checkbox, kept in step with the tray.</summary>
    public bool GlossaryEnabled { get; set; }

    /// <summary>Whether replacements are on: the Use replacements checkbox, kept in step with the tray.</summary>
    public bool ReplacementsEnabled { get; set; }

    /// <summary>Whether replacement suggestions are on: the Words tab's checkbox.</summary>
    public bool SuggestReplacements { get; set; }

    /// <summary>The replacements table as typed, blank and half-filled rows included; parsed on save.</summary>
    public IReadOnlyList<ReplacementRule> ReplacementRows { get; set; } = [];

    /// <summary>The captured push-to-talk virtual-key code.</summary>
    public int PttKey { get; private set; }

    public bool ToggleDictation { get; set; }

    /// <summary>
    /// The chosen push-to-talk mouse button, or <c>null</c> to trigger on the keyboard <see cref="PttKey"/>.
    /// Set from the trigger dropdown; the keyboard key is still persisted so switching back keeps it.
    /// </summary>
    public PttMouseButton? MouseButton { get; set; }

    /// <summary>True while the bind button is waiting for the next key press to rebind the hotkey.</summary>
    public bool IsCapturingHotkey { get; private set; }

    /// <summary>The chosen speech model (either engine), or null to fall back to the default on save.</summary>
    public ParakeetModel? Model { get; set; }

    /// <summary>The raw minimum-clip text; validated (and defaulted) on save.</summary>
    public string MinClipText { get; set; } = string.Empty;

    /// <summary>The raw CPU inference thread-count text (0 = auto); validated (and defaulted) on save.</summary>
    public string CpuThreadsText { get; set; } = string.Empty;

    /// <summary>Whether to show the recording indicator, or null to fall back to the default on save.</summary>
    public bool? ShowIndicator { get; set; }

    /// <summary>Whether to play the start/stop sounds, or null to fall back to the default on save.</summary>
    public bool? PlaySounds { get; set; }

    public bool? StartWithWindows { get; set; }

    public bool? CheckForUpdates { get; set; }

    /// <summary>Whether to save dictation clips, or null to fall back to the default on save.</summary>
    public bool? SaveClips { get; set; }

    /// <summary>The chosen audio device, or null to fall back to the system default on save.</summary>
    public AudioDeviceOption? AudioDevice { get; set; }

    /// <summary>The raw glossary text, one term per line; parsed on save.</summary>
    public string GlossaryText { get; set; } = string.Empty;

    /// <summary>
    /// Raised after any successful save carrying the persisted values, so the host can refresh its
    /// in-memory copies. Mirrors the event the window forwards to the host.
    /// </summary>
    public event EventHandler<SettingsSavedEventArgs>? SettingsSaved;

    /// <summary>The "paste last transcript" chord, or <c>null</c> when none is bound.</summary>
    public HotkeyChord? PasteHotkey { get; private set; }

    /// <summary>Whether the paste-hotkey button is waiting for a chord.</summary>
    public bool IsCapturingPasteHotkey { get; private set; }

    /// <summary>The paste-hotkey button's label: a prompt while capturing, else the chord or "None".</summary>
    public string PasteHotkeyButtonLabel =>
        IsCapturingPasteHotkey ? "Press a key combination…" : PasteHotkey?.ToString() ?? "None";

    /// <summary>Enters capture mode so the next full chord rebinds the paste hotkey.</summary>
    public void BeginPasteHotkeyCapture() => IsCapturingPasteHotkey = true;

    /// <summary>
    /// Feeds a key press into the paste-hotkey capture. Returns <c>false</c> when no capture is in
    /// progress. Escape cancels; Backspace or Delete (without modifiers) clears the binding; a lone
    /// modifier, or a key without one, keeps waiting for a full chord.
    /// </summary>
    public bool CapturePasteHotkey(Key key, Key systemKey, ModifierKeys modifiers)
    {
        if (!IsCapturingPasteHotkey)
        {
            return false;
        }

        Key effective = key == Key.System ? systemKey : key;
        if (effective == Key.Escape)
        {
            IsCapturingPasteHotkey = false;
            return true;
        }

        if (effective is Key.Back or Key.Delete && modifiers == ModifierKeys.None)
        {
            PasteHotkey = null;
            IsCapturingPasteHotkey = false;
            return true;
        }

        if (HotkeyChord.FromKeyPress(effective, modifiers) is { } chord)
        {
            PasteHotkey = chord;
            IsCapturingPasteHotkey = false;
        }

        return true;
    }

    /// <summary>The bind button's label: a prompt while capturing, otherwise the bound key's name.</summary>
    public string HotkeyButtonLabel =>
        IsCapturingHotkey ? "Press a key…" : SettingsFormLogic.DescribeKey(PttKey);

    /// <summary>Enters hotkey-capture mode so the next key press rebinds the push-to-talk key.</summary>
    public void BeginHotkeyCapture() => IsCapturingHotkey = true;

    /// <summary>
    /// Feeds a key press into the capture state machine. Returns <c>false</c> when no capture is in
    /// progress (so the caller leaves the event alone); otherwise consumes the press and returns
    /// <c>true</c>. Escape abandons the capture, leaving the prior key in place; any other key rebinds
    /// (a key that does not map to a virtual-key code is ignored so the prior binding survives).
    /// </summary>
    public bool CaptureHotkey(Key key, Key systemKey)
    {
        if (!IsCapturingHotkey)
        {
            return false;
        }

        // System keys (Alt-combinations) surface through SystemKey; unwrap so they bind too.
        Key effective = key == Key.System ? systemKey : key;

        // Escape abandons the capture rather than rebinding, leaving the prior key in place.
        if (effective == Key.Escape)
        {
            IsCapturingHotkey = false;
            return true;
        }

        int vk = KeyInterop.VirtualKeyFromKey(effective);
        if (vk != 0)
        {
            PttKey = vk;
        }

        IsCapturingHotkey = false;
        return true;
    }

    /// <summary>
    /// Persists the current state through the settings and glossary stores. Returns <c>true</c> on
    /// success (after raising <see cref="SettingsSaved"/>); on failure logs and returns <c>false</c>
    /// so the caller leaves the window open and surfaces the error.
    /// </summary>
    public bool TrySave()
    {
        AppSettings settings = BuildSettings();
        SharedWords words = Sync.WordsSync.Reconcile(
            new SharedWords(GlossaryFormLogic.Parse(GlossaryText), ReplacementsFormLogic.Parse(ReplacementRows)),
            ArrivedWhileOpen);
        var glossary = new Glossary { Terms = words.Glossary ?? [] };
        var replacements = new Replacements { Rules = words.Replacements ?? [] };
        bool restart = SettingsFormLogic.RequiresRestart(_saved, settings);

        try
        {
            _store.Save(settings);
            _glossaryStore.Save(glossary);
            _replacementsStore.Save(replacements);
            Log.Information(
                "Settings saved (key {Key}, model {Model}, device {Device}, minClip {MinClip} ms, {GlossaryCount} glossary terms, {ReplacementCount} replacements)",
                settings.PushToTalkKey, settings.Model,
                DescribeAudioDevice(settings.AudioDevice),
                settings.MinimumClipDurationMs, glossary.Terms.Count, replacements.Rules.Count);
            SettingsSaved?.Invoke(this, new SettingsSavedEventArgs(settings, glossary, replacements, restart));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save settings");
            return false;
        }
    }

    /// <summary>
    /// Whether the current form values differ from the open-time settings in a way that needs an app
    /// restart (see <see cref="SettingsFormLogic.RequiresRestart"/>). Drives the Save button's label
    /// and whether Save relaunches the app.
    /// </summary>
    public bool RequiresRestart() => SettingsFormLogic.RequiresRestart(_saved, BuildSettings());

    private AppSettings BuildSettings() =>
        SettingsFormLogic.BuildSettings(
            PttKey, Model, MinClipText, ShowIndicator, AudioDevice, DiscordModeEnabled, CpuThreadsText,
            MouseButton, PasteHotkey, pasteHotkeyCleared: PasteHotkey is null, GlossaryEnabled, PlaySounds,
            SaveClips, StartWithWindows, CheckForUpdates, ReplacementsEnabled, SuggestReplacements)
        with
        {
            SyncAutomatically = SyncAutomatically,
            ToggleDictation = ToggleDictation,
            HistoryEnabled = HistoryEnabled,
        };

    /// <summary>
    /// The log-friendly label for a chosen audio device: the empty string (system default) reads as
    /// "system default", any explicit device name passes through unchanged.
    /// </summary>
    internal static string DescribeAudioDevice(string audioDevice) =>
        audioDevice.Length == 0 ? "system default" : audioDevice;
}
