namespace GP32.Link.Core.Logging;

public sealed class UiLogBuffer
{
    private readonly object _gate = new();
    private readonly Queue<string> _lines = new();
    private readonly int _maxLines;
    private readonly int _maxLineLength;
    private long _version;

    public UiLogBuffer(int maxLines = 600, int maxLineLength = 2048)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLines);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLineLength);
        _maxLines = maxLines;
        _maxLineLength = maxLineLength;
    }

    public void Append(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        lock (_gate)
        {
            AppendCore(Truncate(line));
            _version++;
        }
    }

    /// <summary>Appends a finite sequence of lines, retaining only its newest entries.</summary>
    public void AppendRange(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var boundedLines = new Queue<string>(Math.Min(_maxLines, 256));
        long lineCount = 0;
        foreach (var line in lines)
        {
            boundedLines.Enqueue(Truncate(line ?? throw new ArgumentNullException(nameof(lines))));
            if (boundedLines.Count > _maxLines)
                boundedLines.Dequeue();
            lineCount++;
        }

        lock (_gate)
        {
            foreach (var line in boundedLines)
                AppendCore(line);
            _version = unchecked(_version + lineCount);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _lines.Clear();
            _version++;
        }
    }

    public string Text
    {
        get
        {
            lock (_gate)
                return string.Join(Environment.NewLine, _lines);
        }
    }

    public long Version
    {
        get
        {
            lock (_gate)
                return _version;
        }
    }

    private string Truncate(string line) => line.Length <= _maxLineLength ? line : line[.._maxLineLength];

    private void AppendCore(string line)
    {
        _lines.Enqueue(line);
        if (_lines.Count > _maxLines)
            _lines.Dequeue();
    }
}
