namespace Wafl.Pipeline;

// Reference identity lets Delete distinguish even two identical dictations at the same time.
internal sealed class HistoryEntry(string text, string raw)
{
    public DateTimeOffset Timestamp { get; } = DateTimeOffset.Now;
    public string Text { get; } = text;
    public string Raw { get; } = raw;
}

/// <summary>Session-only recall. The transcription worker adds entries while the UI reads or
/// deletes them. With history off the same list holds just the paste-last shortcut's text.</summary>
internal sealed class TranscriptionHistory
{
    private const int Capacity = 20;
    private readonly Lock _gate = new();
    private readonly List<HistoryEntry> _entries = [];
    private int _limit = Capacity;

    public event EventHandler? Changed;

    public HistoryEntry? Latest
    {
        get
        {
            lock (_gate)
            {
                return _entries.FirstOrDefault();
            }
        }
    }

    public HistoryEntry[] Snapshot()
    {
        lock (_gate)
        {
            return [.. _entries];
        }
    }

    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            _limit = enabled ? Capacity : 1;
            if (_entries.Count <= _limit)
            {
                return;
            }

            _entries.RemoveRange(_limit, _entries.Count - _limit);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Add(string text, string raw)
    {
        lock (_gate)
        {
            _entries.Insert(0, new HistoryEntry(text, raw));
            if (_entries.Count > _limit)
            {
                _entries.RemoveAt(_limit);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Delete(HistoryEntry entry)
    {
        lock (_gate)
        {
            _entries.Remove(entry);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
