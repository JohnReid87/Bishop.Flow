using System.Threading;

namespace Wafl.Infrastructure;

/// <summary>
/// Enforces a single running instance via a named <see cref="Mutex"/>. The first
/// instance owns the mutex and listens on a named <see cref="EventWaitHandle"/>; a
/// later launch signals that handle and exits, so the running instance can react
/// (e.g. show a balloon) without a second process ever installing its own tray icon
/// or input hooks.
/// </summary>
internal sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _signal;
    private RegisteredWaitHandle? _registration;
    private bool _disposed;

    /// <summary>True when this process is the first/owning instance.</summary>
    public bool IsFirstInstance { get; }

    /// <summary>
    /// Raised on the owning instance when a later launch signalled it. Fires on a
    /// thread-pool thread — handlers must marshal to the UI thread themselves.
    /// </summary>
    public event EventHandler? SecondInstanceAttempted;

    public SingleInstanceGuard(string name)
    {
        _mutex = new Mutex(initiallyOwned: true, $@"Local\{name}.Mutex", out bool createdNew);
        IsFirstInstance = createdNew;
        _signal = new EventWaitHandle(
            initialState: false,
            EventResetMode.AutoReset,
            $@"Local\{name}.Signal");

        if (IsFirstInstance)
        {
            _registration = ThreadPool.RegisterWaitForSingleObject(
                _signal,
                (_, _) => SecondInstanceAttempted?.Invoke(this, EventArgs.Empty),
                state: null,
                Timeout.Infinite,
                executeOnlyOnce: false);
        }
    }

    /// <summary>Signals the owning instance. Called by a non-owning launch before it exits.</summary>
    public void SignalFirstInstance() => _signal.Set();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_registration is { } registration)
        {
            // Unregister(null) returns before the thread pool's wait thread lets go of _signal, so the
            // named event could outlive Dispose for a moment: the release workflow's runner lost that
            // race twice in a row (Dec 2026). Waiting for the unregistration closes it; the timeout
            // only guards against a handler that never returns.
            using var unregistered = new ManualResetEvent(initialState: false);
            if (registration.Unregister(unregistered))
            {
                unregistered.WaitOne(TimeSpan.FromSeconds(2));
            }
        }

        if (IsFirstInstance)
        {
            _mutex.ReleaseMutex();
        }

        _signal.Dispose();
        _mutex.Dispose();
    }
}
