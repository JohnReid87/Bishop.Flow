using Bishop.Flow.Overlay;
using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests.Overlay;

public class OverlayMotionTests
{
    [Fact]
    public void For_Recording_ShowsDotAndBreathesRingOnly()
    {
        OverlayMotion motion = OverlayMotion.For(TrayIconState.Recording);

        Assert.True(motion.ShowDot);
        Assert.True(motion.BreatheRing);
        Assert.False(motion.SpinArc);
    }

    [Fact]
    public void For_Processing_ShowsDotAndSpinsArcOnly()
    {
        OverlayMotion motion = OverlayMotion.For(TrayIconState.Processing);

        Assert.True(motion.ShowDot);
        Assert.False(motion.BreatheRing);
        Assert.True(motion.SpinArc);
    }

    [Theory]
    [InlineData(TrayIconState.Idle)]
    [InlineData(TrayIconState.Downloading)]
    public void For_NonActiveStates_HideEverything(TrayIconState state)
    {
        OverlayMotion motion = OverlayMotion.For(state);

        Assert.False(motion.ShowDot);
        Assert.False(motion.BreatheRing);
        Assert.False(motion.SpinArc);
    }

    [Fact]
    public void For_UnknownState_HidesEverything()
    {
        // Defends the switch's default arm against a future enum member.
        OverlayMotion motion = OverlayMotion.For((TrayIconState)999);

        Assert.Equal(new OverlayMotion(ShowDot: false, BreatheRing: false, SpinArc: false), motion);
    }

    [Fact]
    public void For_BreatheAndSpinAreNeverBothActive()
    {
        // Recording breathes, Processing spins, nothing does both — the two motions are exclusive.
        foreach (TrayIconState state in Enum.GetValues<TrayIconState>())
        {
            OverlayMotion motion = OverlayMotion.For(state);
            Assert.False(motion.BreatheRing && motion.SpinArc);
        }
    }
}
