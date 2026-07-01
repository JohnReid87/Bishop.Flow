using System.Windows.Media;
using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests.Tray;

public class TrayIconControllerTests
{
    // ---- Tooltip formatting (pure) -------------------------------------------------------------

    [Fact]
    public void FormatConnectingToolTip_ShowsConnectingBeforeBytesFlow()
    {
        // Shown between a download starting and the first byte landing, when a static 0% would read
        // as "stuck" rather than "connecting".
        string tooltip = TrayIconController.FormatConnectingToolTip("small.en");

        Assert.Equal("Bishop Flow - downloading small.en — connecting...", tooltip);
    }

    [Fact]
    public void FormatDownloadToolTip_ShowsModelReceivedTotalAndPercent()
    {
        string tooltip = TrayIconController.FormatDownloadToolTip("small.en", 142_000_000, 466_000_000);

        Assert.Equal("Bishop Flow - downloading small.en 142/466 MB (30%)", tooltip);
    }

    [Fact]
    public void FormatDownloadToolTip_AtZeroBytes_ReadsZeroPercent()
    {
        string tooltip = TrayIconController.FormatDownloadToolTip("small.en", 0, 466_000_000);

        Assert.Equal("Bishop Flow - downloading small.en 0/466 MB (0%)", tooltip);
    }

    [Fact]
    public void FormatDownloadToolTip_ClampsToNinetyNinePercentUntilBytesFinish()
    {
        // The total is only approximate, so a near-complete (or over-shooting) download must never
        // claim 100% — that is reserved for the "ready" balloon after warm-up.
        string nearlyDone = TrayIconController.FormatDownloadToolTip("small.en", 466_000_000, 466_000_000);

        Assert.Contains("(99%)", nearlyDone);
    }

    [Fact]
    public void FormatDownloadToolTip_ZeroTotal_DoesNotDivideByZero()
    {
        string tooltip = TrayIconController.FormatDownloadToolTip("small.en", 0, 0);

        Assert.Equal("Bishop Flow - downloading small.en 0/0 MB (0%)", tooltip);
    }

    // ---- Menu model ----------------------------------------------------------------------------

    [Fact]
    public void BuildMenuModel_HasSettingsDiscordReleaseSeparatorQuitInOrder()
    {
        IReadOnlyList<TrayMenuItem> items = TrayIconController.BuildMenuModel(discordModeEnabled: false);

        Assert.Collection(items,
            i => AssertCommand(i, "Settings…", TrayCommand.Settings),
            i => AssertCommand(i, "Discord Mode", TrayCommand.DiscordMode, isCheckable: true),
            i => AssertCommand(i, "Release stuck keys", TrayCommand.ReleaseStuckKeys),
            i => Assert.Equal(TrayMenuItemKind.Separator, i.Kind),
            i => AssertCommand(i, "Quit", TrayCommand.Quit));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildMenuModel_DiscordTickReflectsCurrentState(bool enabled)
    {
        IReadOnlyList<TrayMenuItem> items = TrayIconController.BuildMenuModel(enabled);

        TrayMenuItem discord = Assert.Single(items, i => i.Command == TrayCommand.DiscordMode && i.Kind == TrayMenuItemKind.Command);
        Assert.True(discord.IsCheckable);
        Assert.Equal(enabled, discord.IsChecked);
    }

    [Fact]
    public void Constructor_RealizesTheMenuOnTheSurface()
    {
        var surface = new FakeTrayIconSurface();

        using var _ = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: true, surface);

        Assert.NotNull(surface.Menu);
        Assert.Equal(5, surface.Menu!.Count);
        Assert.True(surface.Menu.Single(i => i.Command == TrayCommand.DiscordMode && i.Kind == TrayMenuItemKind.Command).IsChecked);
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

        Assert.True(raised);
    }

    [Fact]
    public void Click_ReleaseStuckKeys_RaisesReleaseStuckKeysRequested()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        bool raised = false;
        controller.ReleaseStuckKeysRequested += (_, _) => raised = true;

        surface.Click(TrayCommand.ReleaseStuckKeys);

        Assert.True(raised);
    }

    [Fact]
    public void Click_Quit_RaisesQuitRequested()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        bool raised = false;
        controller.QuitRequested += (_, _) => raised = true;

        surface.Click(TrayCommand.Quit);

        Assert.True(raised);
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

        Assert.Equal(newChecked, reported);
    }

    // ---- State → glyph -------------------------------------------------------------------------

    [Fact]
    public void Constructor_AppliesInitialIdleStateAsAStaticGlyph()
    {
        var surface = new FakeTrayIconSurface();

        using var _ = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        Assert.Same(TrayIconImageFactory.CreateFrames(TrayIconState.Idle)[0], surface.Icon);
        Assert.False(surface.AnimationRunning);
    }

    [Fact]
    public void Constructor_SetsTheDefaultTooltip()
    {
        var surface = new FakeTrayIconSurface();

        using var _ = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        Assert.Equal("Bishop Flow", surface.ToolTip);
    }

    [Fact]
    public void StateChange_ToAnimatedState_ShowsFirstFrameAndStartsAnimation()
    {
        var surface = new FakeTrayIconSurface();
        var machine = new TrayIconStateMachine();
        using var _ = new TrayIconController(machine, discordModeEnabled: false, surface);

        machine.TransitionTo(TrayIconState.Recording);

        Assert.Same(TrayIconImageFactory.CreateFrames(TrayIconState.Recording)[0], surface.Icon);
        Assert.True(surface.AnimationRunning);
    }

    [Fact]
    public void StateChange_BackToIdle_StopsAnimation()
    {
        var surface = new FakeTrayIconSurface();
        var machine = new TrayIconStateMachine();
        using var _ = new TrayIconController(machine, discordModeEnabled: false, surface);
        machine.TransitionTo(TrayIconState.Recording);

        machine.TransitionTo(TrayIconState.Idle);

        Assert.Same(TrayIconImageFactory.CreateFrames(TrayIconState.Idle)[0], surface.Icon);
        Assert.False(surface.AnimationRunning);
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

        Assert.Same(frames[1], surface.Icon);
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

        Assert.Same(frames[0], surface.Icon);
    }

    [Fact]
    public void AnimationTick_OnAStaticState_StopsTheClockAndLeavesTheGlyph()
    {
        var surface = new FakeTrayIconSurface();
        // Idle is a single static frame; a stale tick must not index past the single frame.
        using var _ = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        ImageSource idle = surface.Icon!;

        surface.Tick();

        Assert.Same(idle, surface.Icon);
        Assert.False(surface.AnimationRunning);
    }

    // ---- Tooltip + balloon delegation ----------------------------------------------------------

    [Fact]
    public void SetConnecting_PutsTheConnectingTooltipOnTheSurface()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        controller.SetConnecting("small.en");

        Assert.Equal("Bishop Flow - downloading small.en — connecting...", surface.ToolTip);
    }

    [Fact]
    public void SetDownloadProgress_PutsTheProgressTooltipOnTheSurface()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        controller.SetDownloadProgress("small.en", 142_000_000, 466_000_000);

        Assert.Equal("Bishop Flow - downloading small.en 142/466 MB (30%)", surface.ToolTip);
    }

    [Fact]
    public void ClearDownloadProgress_RestoresTheDefaultTooltip()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);
        controller.SetConnecting("small.en");

        controller.ClearDownloadProgress();

        Assert.Equal("Bishop Flow", surface.ToolTip);
    }

    [Fact]
    public void ShowBalloon_DelegatesToTheSurface()
    {
        var surface = new FakeTrayIconSurface();
        using var controller = new TrayIconController(new TrayIconStateMachine(), discordModeEnabled: false, surface);

        controller.ShowBalloon("Bishop Flow", "Ready");

        Assert.Equal(("Bishop Flow", "Ready"), surface.LastBalloon);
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

        Assert.True(surface.Disposed);
        Assert.False(surface.AnimationRunning);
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

        Assert.Same(afterDispose, surface.Icon);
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

        Assert.False(settingsRaised);
        Assert.Same(afterDispose, surface.Icon);
    }

    private static void AssertCommand(TrayMenuItem item, string header, TrayCommand command, bool isCheckable = false)
    {
        Assert.Equal(TrayMenuItemKind.Command, item.Kind);
        Assert.Equal(header, item.Header);
        Assert.Equal(command, item.Command);
        Assert.Equal(isCheckable, item.IsCheckable);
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
        public bool AnimationRunning { get; private set; }
        public bool Disposed { get; private set; }
        public (string Title, string Message)? LastBalloon { get; private set; }

        public event EventHandler<TrayMenuCommand>? CommandInvoked;
        public event EventHandler? AnimationTick;

        public void Post(Action action) => action();

        string ITrayIconSurface.ToolTipText { set => ToolTip = value; }

        ImageSource ITrayIconSurface.Icon { set => Icon = value; }

        public void ShowBalloon(string title, string message) => LastBalloon = (title, message);

        public void BuildMenu(IReadOnlyList<TrayMenuItem> items) => Menu = items;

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
