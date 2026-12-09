using GP32.Link.Core.Protocol;
using Xunit;

namespace GP32.Link.Tests;

public class DiagLogBufferTests
{
    [Fact]
    public void Buffer_RetainsCapacityAndCountsAllAddedLines()
    {
        var buffer = new DiagLogBuffer(3);

        for (int i = 1; i <= 5; i++)
            buffer.Add($"line {i}");

        Assert.Equal(3, buffer.Count);
        Assert.Equal(5, buffer.TotalCount);
        Assert.Equal(new[] { "line 3", "line 4", "line 5" }, buffer.Snapshot());
    }

    [Fact]
    public void Since_AfterEvictionReturnsRetainedLinesAndMarker()
    {
        var buffer = new DiagLogBuffer(3);
        for (int i = 1; i <= 5; i++)
            buffer.Add($"line {i}");

        Assert.Equal(new[] { "[2 righe precedenti scartate]", "line 3", "line 4", "line 5" }, buffer.Since(0));
        Assert.Equal(new[] { "[1 righe precedenti scartate]", "line 3", "line 4", "line 5" }, buffer.Since(1));
        Assert.Empty(buffer.Since(buffer.TotalCount));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_RejectsNonPositiveCapacity(int capacity) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new DiagLogBuffer(capacity));

    [Fact]
    public async Task ParallelAdds_AreSafeAndRemainBounded()
    {
        const int capacity = 127;
        var buffer = new DiagLogBuffer(capacity);
        var tasks = Enumerable.Range(0, 8)
            .Select(worker => Task.Run(() =>
            {
                for (int i = 0; i < 500; i++)
                    buffer.Add($"{worker}:{i}");
            }));

        await Task.WhenAll(tasks);

        Assert.Equal(4_000, buffer.TotalCount);
        Assert.Equal(capacity, buffer.Count);
        Assert.Equal(capacity, buffer.Snapshot().Count);
    }
}
