using System.Windows.Media;
using Wafl.Tray;

namespace Wafl.Tests.Tray;

public class TrayIconControllerTests
{
    // ---- Tooltip formatting (pure) -------------------------------------------------------------

    [Fact]
    public void FormatConnectingToolTip_ShowsConnectingBeforeBytesFlow()
    {
        // Shown between a download starting and the first byte landing, when a static 0% would read
        // as "stuck" rather than "connecting".
        string tooltip = TrayIconController.FormatConnectingToolTip("small.en");

        tooltip.Should().Be("Wafl - downloading small.en — connecting...");
    }

    [Fact]
    public void FormatDownloadToolTip_ShowsModelReceivedTotalAndPercent()
    {
        string tooltip = TrayIconController.FormatDownloadToolTip("small.en", 142_000_000, 466_000_000);

        tooltip.Should().Be("Wafl - downloading small.en 142/466 MB (30%)");
    }

    [Fact]
    public void FormatDownloadToolTip_AtZeroBytes_ReadsZeroPercent()
    {
        string tooltip = TrayIconController.FormatDownloadToolTip("small.en", 0, 466_000_000);

        tooltip.Should().Be("Wafl - downloading small.en 0/466 MB (0%)");
    }

    [Fact]
    public void FormatDownloadToolTip_ClampsToNinetyNinePercentUntilBytesFinish()
    {
        // The total is only approximate, so a near-complete (or over-shooting) download must never
        // claim 100% — that is reserved for the "ready" balloon after warm-up.
        string nearlyDone = TrayIconController.FormatDownloadToolTip("small.en", 466_000_000, 466_000_000);

        nearlyDone.Should().Contain("(99%)");
    }

    [Fact]
    public void FormatDownloadToolTip_ZeroTotal_DoesNotDivideByZero()
    {
        string tooltip = TrayIconController.FormatDownloadToolTip("small.en", 0, 0);

        tooltip.Should().Be("Wafl - downloading small.en 0/0 MB (0%)");
    }

    // ---- Menu model ----------------------------------------------------------------------------

    [Fact]
    public void BuildMenuModel_GroupsStatusActionTogglesAppItemsAndQuit()
    {
        IReadOnlyList<TrayMenuItem> items = TrayIconController.BuildMenuModel(discordModeEnabled: false);

        Assert.Collection(items,
            i => { i.Kind.Should().Be(TrayMenuItemKind.Status); i.Header.Should().Be(TrayIconController.LoadingStatus); },
            AssertSeparator,
            i => AssertCommand(i, "Copy last transcription", TrayCommand.CopyLastTranscription),
            i => AssertCommand(i, "Add replacement…", TrayCommand.AddReplacement),
            AssertSeparator,
            i => AssertCommand(i, "Use Glossary", TrayCommand.Glossary, isCheckable: true),
            i => AssertCommand(i, "Use Replacements", TrayCommand.Replacements, isCheckable: true),
            i => AssertCommand(i, "Discord Mode", TrayCommand.DiscordMode, isCheckable: true),
            AssertSeparator,
            i => AssertCommand(i, "Settings…", TrayCommand.Settings),
            i =>
            {
                i.Kind.Should().Be(TrayMenuItemKind.Submenu);
                i.Header.Should().Be("Troubleshooting");
                Assert.Collection(i.Children!,
                    c => AssertCommand(c, "Verbose logging", TrayCommand.VerboseLogging, isCheckable: true),
                    c => AssertCommand(c, "Open logs folder", TrayCommand.OpenLogsFolder));
            },
            AssertSeparator,
            i => AssertCommand(i, "Quit", TrayCommand.Quit));
    }

    [Fact]
    public void Status_FollowsTheDownloadAndTheModelOutcome()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        controller.SetConnecting("parakeet-unified-gpu");
        surface.Status.Should().Be("Downloading the speech model…");

        controller.SetDownloadProgress("parakeet-unified-gpu", 1_050_000_000, 2_500_000_000);
        surface.Status.Should().Be("Downloading the speech model · 42%");

        controller.SetReady("NVIDIA GPU (CUDA)");
        surface.Status.Should().Be("Ready · NVIDIA GPU (CUDA)");

        controller.SetFailed("Model failed to load");
        surface.Status.Should().Be("Model failed to load");
    }

    [Fact]
    public void TaskbarThemeChange_RedrawsTheIdleGlyphForTheNewTheme()
    {
        var surface = new FakeTrayIconSurface();
        using var _ = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        surface.Icon.Should().BeSameAs(TrayIconImageFactory.CreateFrames(TrayIconState.Idle)[0]);

        surface.SwitchTaskbarTheme(light: true);

        surface.Icon.Should().BeSameAs(TrayIconImageFactory.CreateFrames(TrayIconState.Idle, lightTaskbar: true)[0]);
    }

    [Theory]
    [InlineData(nameof(TrayCommand.CopyLastTranscription))]
    [InlineData(nameof(TrayCommand.AddReplacement))]
    public void BuildMenuModel_LastTranscriptionItems_StartDisabled(string commandName)
    {
        // Nothing has been dictated yet, so both items must seed greyed out until a transcript exists.
        var command = Enum.Parse<TrayCommand>(commandName);
        IReadOnlyList<TrayMenuItem> items = TrayIconController.BuildMenuModel(discordModeEnabled: false);

        TrayMenuItem item = Assert.Single(items, i => i.Command == command);
        item.IsEnabled.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildMenuModel_VerboseLoggingTickAlwaysStartsOff(bool discordModeEnabled)
    {
        // The verbose-logging toggle is an ephemeral diagnostic: it must seed unchecked on every launch,
        // independent of any persisted state, so it can never be silently left on across restarts.
        IReadOnlyList<TrayMenuItem> items = TrayIconController.BuildMenuModel(discordModeEnabled);

        TrayMenuItem verbose = Assert.Single(
            items.SelectMany(i => i.Children ?? [i]), i => i.Command == TrayCommand.VerboseLogging);
        verbose.IsCheckable.Should().BeTrue();
        verbose.IsChecked.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildMenuModel_DiscordTickReflectsCurrentState(bool enabled)
    {
        IReadOnlyList<TrayMenuItem> items = TrayIconController.BuildMenuModel(enabled);

        TrayMenuItem discord = Assert.Single(items, i => i.Command == TrayCommand.DiscordMode && i.Kind == TrayMenuItemKind.Command);
        discord.IsCheckable.Should().BeTrue();
        discord.IsChecked.Should().Be(enabled);
    }

    [Fact]
    public void Constructor_RealizesTheMenuOnTheSurface()
    {
        var surface = new FakeTrayIconSurface();

        using var _ = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: true, surface);

        surface.Menu.Should().NotBeNull();
        surface.Menu!.Count.Should().Be(13);
        surface.Menu.Single(i => i.Command == TrayCommand.DiscordMode && i.Kind == TrayMenuItemKind.Command).IsChecked.Should().BeTrue();
    }

    // ---- Menu command routing → events ---------------------------------------------------------

    [Fact]
    public void Click_Settings_RaisesSettingsRequested()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        bool raised = false;
        controller.SettingsRequested += (_, _) => raised = true;

        surface.Click(TrayCommand.Settings);

        raised.Should().BeTrue();
    }

    [Fact]
    public void BuildMenuModel_WhenTheAppCanUpdateItself_OffersCheckForUpdatesAfterSettings()
    {
        IReadOnlyList<TrayMenuItem> items = TrayIconController.BuildMenuModel(false, updatesSupported: true);

        int settings = items.ToList().FindIndex(i => i.Command == TrayCommand.Settings);
        AssertCommand(items[settings + 1], "Check for updates", TrayCommand.Updates);
        TrayIconController.BuildMenuModel(false).Should().NotContain(i => i.Command == TrayCommand.Updates);
    }

    [Fact]
    public void SetUpdateReady_TurnsTheItemIntoRestartToUpdate_AndClicksRaiseUpdatesRequested()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(
            new TrayIconStateMachine(), discordModeEnabled: false, surface, updatesSupported: true);
        int requests = 0;
        controller.UpdatesRequested += (_, _) => requests++;

        controller.SetUpdateReady("1.2.0");
        surface.Click(TrayCommand.Updates);

        surface.ItemHeader[TrayCommand.Updates].Should().Be("Restart to update to 1.2.0");
        requests.Should().Be(1);
    }

    [Fact]
    public void Click_OpenLogsFolder_RaisesOpenLogsFolderRequested()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        bool raised = false;
        controller.OpenLogsFolderRequested += (_, _) => raised = true;

        surface.Click(TrayCommand.OpenLogsFolder);

        raised.Should().BeTrue();
    }

    [Fact]
    public void Click_Quit_RaisesQuitRequested()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        bool raised = false;
        controller.QuitRequested += (_, _) => raised = true;

        surface.Click(TrayCommand.Quit);

        raised.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Click_DiscordMode_RaisesToggledWithNewCheckedState(bool newChecked)
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        bool? reported = null;
        controller.DiscordModeToggled += (_, isChecked) => reported = isChecked;

        surface.Click(TrayCommand.DiscordMode, isChecked: newChecked);

        reported.Should().Be(newChecked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildMenuModel_GlossaryTickReflectsCurrentState(bool enabled)
    {
        IReadOnlyList<TrayMenuItem> items = TrayIconController.BuildMenuModel(discordModeEnabled: false, glossaryEnabled: enabled);

        TrayMenuItem glossary = Assert.Single(items, i => i.Command == TrayCommand.Glossary && i.Kind == TrayMenuItemKind.Command);
        glossary.IsCheckable.Should().BeTrue();
        glossary.IsChecked.Should().Be(enabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Click_Glossary_RaisesToggledWithNewCheckedState(bool newChecked)
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        bool? reported = null;
        controller.GlossaryToggled += (_, isChecked) => reported = isChecked;

        surface.Click(TrayCommand.Glossary, isChecked: newChecked);

        reported.Should().Be(newChecked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Click_Replacements_RaisesToggledWithNewCheckedState(bool newChecked)
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        bool? reported = null;
        controller.ReplacementsToggled += (_, isChecked) => reported = isChecked;

        surface.Click(TrayCommand.Replacements, isChecked: newChecked);

        reported.Should().Be(newChecked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildMenuModel_ReplacementsTickReflectsCurrentState(bool enabled)
    {
        IReadOnlyList<TrayMenuItem> items = TrayIconController.BuildMenuModel(
            discordModeEnabled: false, replacementsEnabled: enabled);

        items.Single(i => i.Command == TrayCommand.Replacements).IsChecked.Should().Be(enabled);
    }

    [Fact]
    public void SetWordToggles_TicksBothItemsToMatchSettings()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        controller.SetWordToggles(glossaryEnabled: false, replacementsEnabled: true);

        surface.ItemChecked[TrayCommand.Glossary].Should().BeFalse();
        surface.ItemChecked[TrayCommand.Replacements].Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Click_VerboseLogging_RaisesToggledWithNewCheckedState(bool newChecked)
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        bool? reported = null;
        controller.VerboseLoggingToggled += (_, isChecked) => reported = isChecked;

        surface.Click(TrayCommand.VerboseLogging, isChecked: newChecked);

        reported.Should().Be(newChecked);
    }

    [Fact]
    public void Click_CopyLastTranscription_RaisesCopyRequested()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        bool raised = false;
        controller.CopyLastTranscriptionRequested += (_, _) => raised = true;

        surface.Click(TrayCommand.CopyLastTranscription);

        raised.Should().BeTrue();
    }

    [Fact]
    public void Click_AddReplacement_RaisesAddReplacementRequested()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        bool raised = false;
        controller.AddReplacementRequested += (_, _) => raised = true;

        surface.Click(TrayCommand.AddReplacement);

        raised.Should().BeTrue();
    }

    [Fact]
    public void EnableLastTranscriptionItems_EnablesBothItemsOnTheSurface()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        controller.EnableLastTranscriptionItems();

        surface.ItemEnabled[TrayCommand.CopyLastTranscription].Should().BeTrue();
        surface.ItemEnabled[TrayCommand.AddReplacement].Should().BeTrue();
    }

    // ---- State → glyph -------------------------------------------------------------------------

    [Fact]
    public void Constructor_AppliesInitialIdleStateAsAStaticGlyph()
    {
        var surface = new FakeTrayIconSurface();

        using var _ = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        surface.Icon.Should().BeSameAs(TrayIconImageFactory.CreateFrames(TrayIconState.Idle)[0]);
        surface.AnimationRunning.Should().BeFalse();
    }

    [Fact]
    public void Constructor_SetsTheDefaultTooltip()
    {
        var surface = new FakeTrayIconSurface();

        using var _ = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        surface.ToolTip.Should().Be("Wafl");
    }

    [Fact]
    public void StateChange_ToAnimatedState_ShowsFirstFrameAndStartsAnimation()
    {
        var surface = new FakeTrayIconSurface();
        var machine = new TrayIconStateMachine();
        using var _ = new TrayIconController(machine, discordModeEnabled: false, surface);

        machine.TransitionTo(TrayIconState.Recording);

        surface.Icon.Should().BeSameAs(TrayIconImageFactory.CreateFrames(TrayIconState.Recording)[0]);
        surface.AnimationRunning.Should().BeTrue();
    }

    [Fact]
    public void StateChange_BackToIdle_StopsAnimation()
    {
        var surface = new FakeTrayIconSurface();
        var machine = new TrayIconStateMachine();
        using var _ = new TrayIconController(machine, discordModeEnabled: false, surface);
        machine.TransitionTo(TrayIconState.Recording);

        machine.TransitionTo(TrayIconState.Idle);

        surface.Icon.Should().BeSameAs(TrayIconImageFactory.CreateFrames(TrayIconState.Idle)[0]);
        surface.AnimationRunning.Should().BeFalse();
    }

    [Fact]
    public void AnimationTick_AdvancesToTheNextFrame()
    {
        var surface = new FakeTrayIconSurface();
        var machine = new TrayIconStateMachine();
        using var _ = new TrayIconController(machine, discordModeEnabled: false, surface);
        machine.TransitionTo(TrayIconState.Recording);
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(TrayIconState.Recording);

        surface.Tick();

        surface.Icon.Should().BeSameAs(frames[1]);
    }

    [Fact]
    public void AnimationTick_WrapsAroundAtTheEndOfTheCycle()
    {
        var surface = new FakeTrayIconSurface();
        var machine = new TrayIconStateMachine();
        using var _ = new TrayIconController(machine, discordModeEnabled: false, surface);
        machine.TransitionTo(TrayIconState.Recording);
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(TrayIconState.Recording);

        // A full cycle of ticks returns to the first frame.
        for (int i = 0; i < frames.Count; i++)
        {
            surface.Tick();
        }

        surface.Icon.Should().BeSameAs(frames[0]);
    }

    [Fact]
    public void AnimationTick_OnAStaticState_StopsTheClockAndLeavesTheGlyph()
    {
        var surface = new FakeTrayIconSurface();
        // Idle is a single static frame; a stale tick must not index past the single frame.
        using var _ = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        ImageSource idle = surface.Icon!;

        surface.Tick();

        surface.Icon.Should().BeSameAs(idle);
        surface.AnimationRunning.Should().BeFalse();
    }

    // ---- Tooltip + balloon delegation ----------------------------------------------------------

    [Fact]
    public void SetConnecting_PutsTheConnectingTooltipOnTheSurface()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        controller.SetConnecting("small.en");

        surface.ToolTip.Should().Be("Wafl - downloading small.en — connecting...");
    }

    [Fact]
    public void SetDownloadProgress_PutsTheProgressTooltipOnTheSurface()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        controller.SetDownloadProgress("small.en", 142_000_000, 466_000_000);

        surface.ToolTip.Should().Be("Wafl - downloading small.en 142/466 MB (30%)");
    }

    [Fact]
    public void ClearDownloadProgress_RestoresTheDefaultTooltip()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        controller.SetConnecting("small.en");

        controller.ClearDownloadProgress();

        surface.ToolTip.Should().Be("Wafl");
    }

    [Fact]
    public void ShowBalloon_DelegatesToTheSurface()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        controller.ShowBalloon("Wafl", "Ready");

        surface.LastBalloon.Should().Be(("Wafl", "Ready"));
    }

    // ---- Disposal ------------------------------------------------------------------------------

    [Fact]
    public void Dispose_DisposesTheSurfaceAndStopsAnimation()
    {
        var surface = new FakeTrayIconSurface();
        var machine = new TrayIconStateMachine();
        var controller = new TrayIconController(machine, discordModeEnabled: false, surface);
        machine.TransitionTo(TrayIconState.Recording);

        controller.Dispose();

        surface.Disposed.Should().BeTrue();
        surface.AnimationRunning.Should().BeFalse();
    }

    [Fact]
    public void Dispose_UnsubscribesFromTheStateMachine()
    {
        var surface = new FakeTrayIconSurface();
        var machine = new TrayIconStateMachine();
        var controller = new TrayIconController(machine, discordModeEnabled: false, surface);
        controller.Dispose();
        ImageSource afterDispose = surface.Icon!;

        // A transition after disposal must not touch the (disposed) surface.
        machine.TransitionTo(TrayIconState.Recording);

        surface.Icon.Should().BeSameAs(afterDispose);
    }

    [Fact]
    public void Dispose_UnsubscribesFromTheSurface()
    {
        var surface = new FakeTrayIconSurface();
        var machine = new TrayIconStateMachine();
        var controller = new TrayIconController(machine, discordModeEnabled: false, surface);
        machine.TransitionTo(TrayIconState.Recording);
        bool settingsRaised = false;
        controller.SettingsRequested += (_, _) => settingsRaised = true;

        controller.Dispose();
        ImageSource afterDispose = surface.Icon!;

        // A click or tick after disposal must not reach the (unsubscribed) controller.
        surface.Click(TrayCommand.Settings);
        surface.Tick();

        settingsRaised.Should().BeFalse();
        surface.Icon.Should().BeSameAs(afterDispose);
    }

    private static void AssertSeparator(TrayMenuItem item) => item.Kind.Should().Be(TrayMenuItemKind.Separator);

    private static void AssertCommand(TrayMenuItem item, string header, TrayCommand command, bool isCheckable = false)
    {
        item.Kind.Should().Be(TrayMenuItemKind.Command);
        item.Header.Should().Be(header);
        item.Command.Should().Be(command);
        item.IsCheckable.Should().Be(isCheckable);
    }

    /// <summary>
    /// A hand-written <see cref="ITrayIconSurface"/> that records what the controller pushes to the
    /// tray and lets a test raise menu clicks and animation ticks — no live <c>TaskbarIcon</c> or
    /// <c>DispatcherTimer</c>. <see cref="Post"/> runs inline, standing in for the UI-thread marshal.
    /// </summary>
    private sealed class FakeTrayIconSurface : ITrayIconSurface
    {
        public string? ToolTip { get; private set; }
        public ImageSource? Icon { get; private set; }
        public IReadOnlyList<TrayMenuItem>? Menu { get; private set; }
        public Dictionary<TrayCommand, bool> ItemEnabled { get; } = new();

        public Dictionary<TrayCommand, string> ItemHeader { get; } = new();
        public bool AnimationRunning { get; private set; }
        public bool Disposed { get; private set; }
        public (string Title, string Message)? LastBalloon { get; private set; }

        public string? Status { get; private set; }
        public bool IsTaskbarLight { get; private set; }

        public event EventHandler<TrayMenuCommand>? CommandInvoked;
        public event EventHandler? AnimationTick;
        public event EventHandler? TaskbarThemeChanged;

        string ITrayIconSurface.StatusText { set => Status = value; }

        /// <summary>Simulates Windows switching the taskbar between light and dark.</summary>
        public void SwitchTaskbarTheme(bool light)
        {
            IsTaskbarLight = light;
            TaskbarThemeChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Post(Action action) => action();

        string ITrayIconSurface.ToolTipText { set => ToolTip = value; }

        ImageSource ITrayIconSurface.Icon { set => Icon = value; }

        public void ShowBalloon(string title, string message) => LastBalloon = (title, message);

        public void BuildMenu(IReadOnlyList<TrayMenuItem> items) => Menu = items;

        public void SetItemEnabled(TrayCommand command, bool enabled) => ItemEnabled[command] = enabled;

        public void SetItemHeader(TrayCommand command, string header) => ItemHeader[command] = header;

        public Dictionary<TrayCommand, bool> ItemChecked { get; } = [];

        public void SetItemChecked(TrayCommand command, bool isChecked) => ItemChecked[command] = isChecked;

        public void StartAnimation() => AnimationRunning = true;

        public void StopAnimation() => AnimationRunning = false;

        public void Dispose() => Disposed = true;

        /// <summary>Simulates the user clicking a menu item.</summary>
        public void Click(TrayCommand command, bool isChecked = false) =>
            CommandInvoked?.Invoke(this, new TrayMenuCommand(command, isChecked));

        /// <summary>Fires one animation-clock tick.</summary>
        public void Tick() => AnimationTick?.Invoke(this, EventArgs.Empty);
    }
}
