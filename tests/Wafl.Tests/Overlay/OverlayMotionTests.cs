using Wafl.Overlay;
using Wafl.Status;

namespace Wafl.Tests.Overlay;

public class OverlayMotionTests
{
    [Fact]
    public void For_Recording_ShowsDotAndBreathesRingOnly()
    {
        OverlayMotion motion = OverlayMotion.For(AppStatus.Recording);

        motion.ShowDot.Should().BeTrue();
        motion.BreatheRing.Should().BeTrue();
        motion.SpinArc.Should().BeFalse();
    }

    [Fact]
    public void For_Processing_ShowsDotAndSpinsArcOnly()
    {
        OverlayMotion motion = OverlayMotion.For(AppStatus.Processing);

        motion.ShowDot.Should().BeTrue();
        motion.BreatheRing.Should().BeFalse();
        motion.SpinArc.Should().BeTrue();
    }

    [Theory]
    [InlineData(AppStatus.Idle)]
    [InlineData(AppStatus.Downloading)]
    public void For_NonActiveStates_HideEverything(AppStatus state)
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
        OverlayMotion motion = OverlayMotion.For((AppStatus)999);

        motion.Should().Be(new OverlayMotion(ShowDot: false, BreatheRing: false, SpinArc: false));
    }

    [Fact]
    public void For_BreatheAndSpinAreNeverBothActive()
    {
        // Recording breathes, Processing spins, nothing does both — the two motions are exclusive.
        foreach (AppStatus state in Enum.GetValues<AppStatus>())
        {
            OverlayMotion motion = OverlayMotion.For(state);
            (motion.BreatheRing && motion.SpinArc).Should().BeFalse();
        }
    }

    [Fact]
    public void For_RecordingNotHearing_StillsTheRingAndShowsTheWarning()
    {
        OverlayMotion.For(AppStatus.Recording, notHearing: true)
            .Should().Be(new OverlayMotion(ShowDot: true, BreatheRing: false, SpinArc: false, NotHearing: true));
    }

    [Theory]
    [InlineData(AppStatus.Processing)]
    [InlineData(AppStatus.Idle)]
    public void For_NotRecording_IgnoresNotHearing(AppStatus state)
    {
        OverlayMotion.For(state, notHearing: true).NotHearing.Should().BeFalse();
    }
}
