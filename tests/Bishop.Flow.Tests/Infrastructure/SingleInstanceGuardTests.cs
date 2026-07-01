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

        Assert.True(guard.IsFirstInstance);
    }

    [Fact]
    public void SecondGuard_WithSameName_IsNotFirstInstance()
    {
        string name = UniqueName();

        using var first = new SingleInstanceGuard(name);
        using var second = new SingleInstanceGuard(name);

        Assert.True(first.IsFirstInstance);
        Assert.False(second.IsFirstInstance);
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

        Assert.True(fired.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Dispose_ReleasesMutex_SoNextGuardOwnsAgain()
    {
        string name = UniqueName();

        var first = new SingleInstanceGuard(name);
        Assert.True(first.IsFirstInstance);
        first.Dispose();

        using var next = new SingleInstanceGuard(name);
        Assert.True(next.IsFirstInstance);
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var guard = new SingleInstanceGuard(UniqueName());

        guard.Dispose();
        var exception = Record.Exception(() => guard.Dispose());

        Assert.Null(exception);
    }
}
