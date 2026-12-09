using System.Diagnostics;
using GP32.Link.Core.Logging;
using Xunit;

namespace GP32.Link.Tests;

public sealed class UiLogBufferTests
{
    [Fact]
    public void Append_DropsOldestLinesAndJoinsText()
    {
        var buffer = new UiLogBuffer(maxLines: 2, maxLineLength: 20);

        buffer.Append("one");
        buffer.Append("two");
        buffer.Append("three");

        Assert.Equal("two" + Environment.NewLine + "three", buffer.Text);
    }

    [Fact]
    public void Append_TruncatesOverlongLine()
    {
        var buffer = new UiLogBuffer(maxLines: 2, maxLineLength: 4);
        buffer.Append("123456");
        Assert.Equal("1234", buffer.Text);
    }

    [Fact]
    public void VersionTracksAppendsRangesAndClear()
    {
        var buffer = new UiLogBuffer();
        Assert.Equal(0, buffer.Version);

        buffer.Append("one");
        buffer.AppendRange(["two", "three"]);
        Assert.Equal(3, buffer.Version);
        Assert.Equal("one" + Environment.NewLine + "two" + Environment.NewLine + "three", buffer.Text);

        buffer.Clear();
        Assert.Equal(4, buffer.Version);
        Assert.Empty(buffer.Text);
    }

    [Fact]
    public void AppendRange_RetainsOnlyNewestBoundedLines()
    {
        var buffer = new UiLogBuffer(maxLines: 3, maxLineLength: 5);
        buffer.AppendRange(["one", "two", "three", "four"]);

        Assert.Equal("two" + Environment.NewLine + "three" + Environment.NewLine + "four", buffer.Text);
        Assert.Equal(4, buffer.Version);
    }

    [Trait("Category", "Timing")]
    [Fact]
    public void AppendRange_LargeLazySequenceRetainsOnlyTheLastLines()
    {
        const int lineCount = 1_000_000;
        var buffer = new UiLogBuffer(maxLines: 3, maxLineLength: 16);
        var stopwatch = Stopwatch.StartNew();

        buffer.AppendRange(Enumerable.Range(0, lineCount).Select(i => $"line-{i}"));

        stopwatch.Stop();
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"AppendRange took {stopwatch.Elapsed}.");
        Assert.Equal(
            "line-999997" + Environment.NewLine + "line-999998" + Environment.NewLine + "line-999999",
            buffer.Text);
        Assert.Equal(lineCount, buffer.Version);
    }
}
