using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests.Tray;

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

    [Fact]
    public void TransitionTo_ConcurrentCalls_NeverDoubleFireSameState()
    {
        var machine = new TrayIconStateMachine();
        var raised = new List<TrayIconState>();
        var raisedLock = new object();
        machine.StateChanged += (_, state) =>
        {
            // Serialise the handler itself so the assertion below sees a clean
            // sequence; the race under test is inside TransitionTo, not here.
            lock (raisedLock)
            {
                raised.Add(state);
            }
        };

        var states = new[] { TrayIconState.Recording, TrayIconState.Processing };
        Parallel.For(0, 1000, i => machine.TransitionTo(states[i % states.Length]));

        // A stale read in the no-op guard would let two callers both pass through
        // for the same target state, raising it twice in a row. Under the lock,
        // every raise reflects an actual change, so no two consecutive states match.
        for (var i = 1; i < raised.Count; i++)
        {
            Assert.NotEqual(raised[i - 1], raised[i]);
        }
    }
}
