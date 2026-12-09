using GP32.Link.Core.Ui;
using Xunit;

namespace GP32.Link.Tests;

public sealed class PcListingTests
{
    [Fact]
    public void Take_BelowTheCapPreservesOrderWithoutTruncation()
    {
        var result = PcListing.Take(Enumerable.Range(0, PcListing.MaxEntries - 1));

        Assert.False(result.IsTruncated);
        Assert.Equal(Enumerable.Range(0, PcListing.MaxEntries - 1), result.Items);
    }

    [Fact]
    public void Take_AtTheCapPreservesOrderWithoutTruncation()
    {
        var result = PcListing.Take(Enumerable.Range(0, PcListing.MaxEntries));

        Assert.False(result.IsTruncated);
        Assert.Equal(Enumerable.Range(0, PcListing.MaxEntries), result.Items);
    }

    [Fact]
    public void Take_AboveTheCapKeepsOnlyTheFirstEntriesAndMarksTruncated()
    {
        var result = PcListing.Take(Enumerable.Range(0, PcListing.MaxEntries + 1));

        Assert.True(result.IsTruncated);
        Assert.Equal(Enumerable.Range(0, PcListing.MaxEntries), result.Items);
    }

    [Fact]
    public void Take_EnumeratesNoMoreThanMaxPlusOne()
    {
        var visited = 0;
        var result = PcListing.Take(Enumerable.Range(0, 1_000_000).Select(value =>
        {
            visited++;
            return value;
        }), 10);

        Assert.True(result.IsTruncated);
        Assert.Equal(10, result.Items.Count);
        Assert.Equal(11, visited);
    }

    [Fact]
    public void Take_DisposesTheSourceEnumerator()
    {
        var disposed = false;
        IEnumerable<int> Source()
        {
            try
            {
                yield return 1;
                yield return 2;
                yield return 3;
            }
            finally
            {
                disposed = true;
            }
        }

        _ = PcListing.Take(Source(), 1);

        Assert.True(disposed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Take_NonPositiveMaximumThrows(int max)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PcListing.Take([1, 2, 3], max));
    }

    [Fact]
    public void Take_NullSourceThrows()
    {
        Assert.Throws<ArgumentNullException>(() => PcListing.Take<int>(null!));
    }

    [Fact]
    public void FolderIconCapDoesNotExceedListingCap()
    {
        Assert.True(PcListing.MaxFoldersWithOwnIcon <= PcListing.MaxEntries);
    }
}
