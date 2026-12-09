namespace GP32.Link.Core.Ui;

public sealed class LatestOperation
{
    private long _generation;

    public long Begin() => Interlocked.Increment(ref _generation);

    public void Invalidate()
    {
        Interlocked.Increment(ref _generation);
    }

    public bool IsCurrent(long ticket) => Volatile.Read(ref _generation) == ticket;
}
