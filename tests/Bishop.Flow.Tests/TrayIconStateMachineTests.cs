using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests;

public class TrayIconStateMachineTests
{
    [Fact]
    public void StartsIdle()
    {
        var machine = new TrayIconStateMachine();

        Assert.Equal(TrayIconState.Idle, machine.Current);
    }

    [Fact]
    public void TransitionTo_ChangesCurrentAndRaisesEvent()
    {
        var machine = new TrayIconStateMachine();
        var raised = new List<TrayIconState>();
        machine.StateChanged += (_, state) => raised.Add(state);

        machine.TransitionTo(TrayIconState.Recording);

        Assert.Equal(TrayIconState.Recording, machine.Current);
        Assert.Equal([TrayIconState.Recording], raised);
    }

    [Fact]
    public void TransitionTo_SameState_IsNoOp()
    {
        var machine = new TrayIconStateMachine();
        var raisedCount = 0;
        machine.StateChanged += (_, _) => raisedCount++;

        machine.TransitionTo(TrayIconState.Idle);

        Assert.Equal(TrayIconState.Idle, machine.Current);
        Assert.Equal(0, raisedCount);
    }

    [Fact]
    public void TransitionTo_RaisesOnlyOnActualChange()
    {
        var machine = new TrayIconStateMachine();
        var raised = new List<TrayIconState>();
        machine.StateChanged += (_, state) => raised.Add(state);

        machine.TransitionTo(TrayIconState.Processing);
        machine.TransitionTo(TrayIconState.Processing);
        machine.TransitionTo(TrayIconState.Downloading);

        Assert.Equal([TrayIconState.Processing, TrayIconState.Downloading], raised);
    }
}
