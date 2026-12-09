namespace GP32.Link.Core.Ui;

public sealed record CappedList<T>(IReadOnlyList<T> Items, bool IsTruncated);

public static class PcListing
{
    public const int MaxEntries = 5_000;
    public const int MaxFoldersWithOwnIcon = 256;

    public static CappedList<T> Take<T>(IEnumerable<T> source, int max = MaxEntries)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (max <= 0)
            throw new ArgumentOutOfRangeException(nameof(max));

        var items = new List<T>();
        using var enumerator = source.GetEnumerator();
        while (items.Count < max && enumerator.MoveNext())
            items.Add(enumerator.Current);

        var isTruncated = items.Count == max && enumerator.MoveNext();
        return new CappedList<T>(items, isTruncated);
    }
}
