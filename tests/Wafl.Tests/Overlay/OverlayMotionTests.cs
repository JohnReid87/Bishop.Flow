using Wafl.Overlay;
using Wafl.Tray;

namespace Wafl.Tests.Overlay;

public class OverlayMotionTests
{
    [Fact]
    public void For_Recording_ShowsDotAndBreathesRingOnly()
    {
        OverlayMotion motion = OverlayMotion.For(TrayIconState.Recording);

        motion.ShowDot.Should().BeTrue();
        motion.BreatheRing.Should().BeTrue();
        motion.SpinArc.Should().BeFalse();
    }

    [Fact]
    public void For_Processing_ShowsDotAndSpinsArcOnly()
    {
        OverlayMotion motion = OverlayMotion.For(TrayIconState.Processing);

        motion.ShowDot.Should().BeTrue();
        motion.BreatheRing.Should().BeFalse();
        motion.SpinArc.Should().BeTrue();
    }

    [Theory]
    [InlineData(TrayIconState.Idle)]
    [InlineData(TrayIconState.Downloading)]
    public void For_NonActiveStates_HideEverything(TrayIconState state)
    {
        OverlayMotion motion = OverlayMotion.For(state);

        motion.ShowDot.Should().BeFalse();
        motion.BreatheRing.Should().BeFalse();
        motion.SpinArc.Should().BeFalse();
    }

    [Fact]
    public void For_UnknownState_HidesEverything()
    {
        // Defends the switch's default arm against a future enum member.
        OverlayMotion motion = OverlayMotion.For((TrayIconState)999);

        motion.Should().Be(new OverlayMotion(ShowDot: false, BreatheRing: false, SpinArc: false));
    }

    [Fact]
    public void For_BreatheAndSpinAreNeverBothActive()
    {
        // Recording breathes, Processing spins, nothing does both — the two motions are exclusive.
        foreach (TrayIconState state in Enum.GetValues<TrayIconState>())
        {
            OverlayMotion motion = OverlayMotion.For(state);
            (motion.BreatheRing && motion.SpinArc).Should().BeFalse();
        }
    }

    [Fact]
    public void For_RecordingNotHearing_StillsTheRingAndShowsTheWarning()
    {
        OverlayMotion.For(TrayIconState.Recording, notHearing: true)
            .Should().Be(new OverlayMotion(ShowDot: true, BreatheRing: false, SpinArc: false, NotHearing: true));
    }

    [Theory]
    [InlineData(TrayIconState.Processing)]
    [InlineData(TrayIconState.Idle)]
    public void For_NotRecording_IgnoresNotHearing(TrayIconState state)
    {
        OverlayMotion.For(state, notHearing: true).NotHearing.Should().BeFalse();
    }
}
