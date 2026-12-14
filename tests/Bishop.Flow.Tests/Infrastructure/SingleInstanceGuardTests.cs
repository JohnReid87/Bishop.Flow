using Bishop.Flow.Infrastructure;

namespace Bishop.Flow.Tests.Infrastructure;

public class SingleInstanceGuardTests
{
    // Each test uses a unique mutex/event name so concurrent runs never collide.
    private static string UniqueName() => "BishopFlowTest." + Guid.NewGuid().ToString("N");

    [Fact]
    public void FirstGuard_IsFirstInstance()
    {
        using var guard = new SingleInstanceGuard(UniqueName());

        guard.IsFirstInstance.Should().BeTrue();
    }

    [Fact]
    public void SecondGuard_WithSameName_IsNotFirstInstance()
    {
        string name = UniqueName();

        using var first = new SingleInstanceGuard(name);
        using var second = new SingleInstanceGuard(name);

        first.IsFirstInstance.Should().BeTrue();
        second.IsFirstInstance.Should().BeFalse();
    }

    [Fact]
    public void SignalFirstInstance_RaisesSecondInstanceAttempted_OnOwner()
    {
        string name = UniqueName();
        using var owner = new SingleInstanceGuard(name);
        using var fired = new ManualResetEventSlim(initialState: false);
        owner.SecondInstanceAttempted += (_, _) => fired.Set();

        using (var later = new SingleInstanceGuard(name))
        {
            later.SignalFirstInstance();
        }

        fired.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).Should().BeTrue();
    }

    [Fact]
    public void Dispose_ReleasesMutex_SoNextGuardOwnsAgain()
    {
        string name = UniqueName();

        var first = new SingleInstanceGuard(name);
        first.IsFirstInstance.Should().BeTrue();
        first.Dispose();

        using var next = new SingleInstanceGuard(name);
        next.IsFirstInstance.Should().BeTrue();
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var guard = new SingleInstanceGuard(UniqueName());

        guard.Dispose();
        var exception = Record.Exception(() => guard.Dispose());

        exception.Should().BeNull();
    }

    [Fact]
    public void Construction_DoesNotSignalOwner_BeforeAnySignal()
    {
        // Timing-based. The named event must be created with initialState:false so the
        // owner's registered wait fires only once a later launch actually signals it. If
        // the event were created signalled (mutant), the thread-pool wait would dispatch
        // immediately on construction; subscribing right after the constructor returns wins
        // that race in practice, so a fire here would set the flag. The 200 ms window can
        // only ever under-detect (never spuriously fail), so this test is safe to run.
        using var owner = new SingleInstanceGuard(UniqueName());
        using var fired = new ManualResetEventSlim(initialState: false);
        owner.SecondInstanceAttempted += (_, _) => fired.Set();

        fired.Wait(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken).Should().BeFalse();
    }

    [Fact]
    public void SignalFirstInstance_Twice_RaisesSecondInstanceAttempted_EachTime()
    {
        string name = UniqueName();
        using var owner = new SingleInstanceGuard(name);
        int fireCount = 0;
        using var gate = new ManualResetEventSlim(initialState: false);
        owner.SecondInstanceAttempted += (_, _) =>
        {
            Interlocked.Increment(ref fireCount);
            gate.Set();
        };

        // Signal, wait for the fire, then signal again. The registered wait must be
        // re-armed after each fire (executeOnlyOnce:false); if it were executeOnlyOnce:true
        // (mutant), the second signal is never delivered and the second Wait times out.
        using (var later = new SingleInstanceGuard(name))
        {
            later.SignalFirstInstance();
        }
        gate.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).Should().BeTrue();
        gate.Reset();

        using (var later = new SingleInstanceGuard(name))
        {
            later.SignalFirstInstance();
        }
        gate.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).Should().BeTrue();

        fireCount.Should().Be(2);
    }

    [Fact]
    public void Dispose_OnOwner_ReleasesKernelMutex_ForAnotherThread()
    {
        string name = UniqueName();
        var owner = new SingleInstanceGuard(name);
        owner.IsFirstInstance.Should().BeTrue();

        // A second handle to the same named mutex keeps the kernel object alive after the
        // guard closes its own handle, so this exercises real ReleaseMutex ownership release
        // rather than last-handle destruction. If Dispose skipped ReleaseMutex (or inverted
        // the IsFirstInstance guard), the owning test thread would still hold the mutex and
        // a separate thread's WaitOne would time out (or throw AbandonedMutexException).
        using var shadow = new Mutex(initiallyOwned: false, $@"Local\{name}.Mutex");

        owner.Dispose();

        bool acquired = false;
        Exception? captured = null;
        var waiter = new Thread(() =>
        {
            try
            {
                acquired = shadow.WaitOne(TimeSpan.FromSeconds(5));
                if (acquired)
                {
                    shadow.ReleaseMutex();
                }
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        waiter.Start();
        waiter.Join();

        captured.Should().BeNull();
        acquired.Should().BeTrue();
    }

    [Fact]
    public void Dispose_ClosesNamedSignalEvent()
    {
        string name = UniqueName();
        var guard = new SingleInstanceGuard(name);

        // The guard holds the only handle to the named event, so after Dispose the kernel
        // object is destroyed and can no longer be opened. If Dispose skipped _signal.Dispose()
        // (mutant), the leaked handle would keep the event openable.
        guard.Dispose();

        bool opened = EventWaitHandle.TryOpenExisting($@"Local\{name}.Signal", out EventWaitHandle? existing);
        existing?.Dispose();

        opened.Should().BeFalse();
    }
}
