namespace GP32.Link.Core.Protocol;

/// <summary>A bounded, thread-safe diagnostic log that retains its newest entries.</summary>
public sealed class DiagLogBuffer
{
    public const int DefaultCapacity = 10_000;
    public const int DiagLogCapacity = DefaultCapacity;

    private readonly object _gate = new();
    private readonly string[] _items;
    private int _head;
    private int _count;
    private long _totalCount;

    public DiagLogBuffer(int capacity = DefaultCapacity)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), "La capacità deve essere maggiore di zero.");
        _items = new string[capacity];
    }

    public void Add(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        lock (_gate)
        {
            if (_count == _items.Length)
            {
                _items[_head] = line;
                _head = (_head + 1) % _items.Length;
            }
            else
            {
                _items[(_head + _count) % _items.Length] = line;
                _count++;
            }
            _totalCount++;
        }
    }

    public long TotalCount
    {
        get
        {
            lock (_gate)
                return _totalCount;
        }
    }

    public IReadOnlyList<string> Snapshot()
    {
        lock (_gate)
        {
            var snapshot = new string[_count];
            CopyRetained(snapshot, 0);
            return snapshot;
        }
    }

    /// <summary>Returns entries added after the supplied total-count cursor.</summary>
    public IReadOnlyList<string> Since(long start)
    {
        lock (_gate)
        {
            long cursor = Math.Clamp(start, 0, _totalCount);
            long firstRetained = _totalCount - _count;
            bool skipped = cursor < firstRetained;
            long firstReturned = Math.Max(cursor, firstRetained);
            int retainedOffset = (int)(firstReturned - firstRetained);
            int resultCount = (int)(_totalCount - firstReturned);
            var result = new string[resultCount + (skipped ? 1 : 0)];
            int destinationOffset = 0;
            if (skipped)
            {
                result[0] = $"[{firstRetained - cursor} righe precedenti scartate]";
                destinationOffset = 1;
            }
            CopyRetained(result, destinationOffset, retainedOffset, resultCount);
            return result;
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
                return _count;
        }
    }

    private void CopyRetained(string[] destination, int destinationOffset, int sourceOffset = 0, int count = -1)
    {
        if (count < 0)
            count = _count - sourceOffset;
        for (int i = 0; i < count; i++)
            destination[destinationOffset + i] = _items[(_head + sourceOffset + i) % _items.Length];
    }
}
