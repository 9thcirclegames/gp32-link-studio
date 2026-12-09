using System.Text;
using GP32.Link.Core.Logging;
using Xunit;

namespace GP32.Link.Tests;

public sealed class RotatingLogFileTests
{
    [Fact]
    public async Task Append_RotatesInOrderAndKeepsOnlyConfiguredArchives()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "transfers.log");
        var bytesPerLine = Encoding.UTF8.GetByteCount("line-1" + Environment.NewLine);
        var log = new RotatingLogFile(path, bytesPerLine * 2, archives: 2);

        for (var i = 1; i <= 5; i++)
            Assert.True(await log.AppendAsync($"line-{i}"));

        var allLines = new[] { path + ".2", path + ".1", path }
            .Where(File.Exists)
            .SelectMany(file => File.ReadAllLines(file))
            .ToArray();

        Assert.Equal(new[] { "line-1", "line-2", "line-3", "line-4", "line-5" }, allLines);
        Assert.False(File.Exists(path + ".3"));
        Assert.True(new[] { path, path + ".1", path + ".2" }.Where(File.Exists).Sum(file => new FileInfo(file).Length)
                    <= bytesPerLine * 2 * 3);
    }

    [Fact]
    public async Task Append_WhenArchiveDestinationIsDirectory_StillAppendsTheLine()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "transfers.log");
        await File.WriteAllTextAsync(path, "before" + Environment.NewLine);
        Directory.CreateDirectory(path + ".1");
        var log = new RotatingLogFile(path, maxBytes: 8, archives: 1);

        Assert.True(await log.AppendAsync("after"));
        Assert.Equal(new[] { "before", "after" }, await File.ReadAllLinesAsync(path));
    }

    [Fact]
    public async Task Append_WhenRotationFails_StopsAtBoundedFallbackLimit()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "transfers.log");
        await File.WriteAllTextAsync(path, "x" + Environment.NewLine);
        Directory.CreateDirectory(path + ".1");
        const long maxBytes = 3;
        var lineBytes = Encoding.UTF8.GetByteCount("x" + Environment.NewLine);
        var log = new RotatingLogFile(path, maxBytes, archives: 1);

        Assert.True(await log.AppendAsync("x"));
        Assert.True(await log.AppendAsync("x"));
        var sizeAtLimit = new FileInfo(path).Length;

        Assert.False(await log.AppendAsync("x"));
        Assert.Equal(sizeAtLimit, new FileInfo(path).Length);
        Assert.True(new FileInfo(path).Length <= 2 * maxBytes + lineBytes);
    }

    [Fact]
    public async Task ConcurrentAppends_KeepEveryLineIntact()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "concurrent.log");
        var log = new RotatingLogFile(path, maxBytes: 1024 * 1024, archives: 0);

        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(i => log.AppendAsync($"entry-{i:D2}")));

        Assert.All(results, Assert.True);
        var lines = await File.ReadAllLinesAsync(path);
        Assert.Equal(50, lines.Length);
        Assert.Equal(Enumerable.Range(0, 50).Select(i => $"entry-{i:D2}").Order(), lines.Order());
    }

    [Fact]
    public async Task Append_WhenParentPathIsAFile_ReturnsFalse()
    {
        using var dir = new TempDir();
        var blocker = dir.Write("blocker", [1]);
        var log = new RotatingLogFile(Path.Combine(blocker, "log.txt"), maxBytes: 100, archives: 1);

        Assert.False(await log.AppendAsync("line"));
    }

    [Fact]
    public void ReadTail_MissingFileReturnsEmpty()
    {
        using var dir = new TempDir();
        var log = new RotatingLogFile(Path.Combine(dir.Root, "missing.log"), maxBytes: 100, archives: 1);
        Assert.Empty(log.ReadTail(10, 100));
    }

    [Fact]
    public void ReadTail_WhenPathIsADirectoryReturnsEmpty()
    {
        using var dir = new TempDir();
        var log = new RotatingLogFile(dir.Root, maxBytes: 100, archives: 1);
        Assert.Empty(log.ReadTail(10, 100));
    }

    [Fact]
    public async Task ReadTail_SmallFileAndFinalLineWithoutNewline()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "small.log");
        await File.WriteAllTextAsync(path, "one\r\ntwo\nthree");
        var log = new RotatingLogFile(path, maxBytes: 100, archives: 1);

        Assert.Equal(new[] { "one", "two", "three" }, log.ReadTail(10, 100));
    }

    [Fact]
    public async Task ReadTail_LimitsLinesAndBytesAndDropsPartialFirstLine()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "large.log");
        var content = string.Concat(Enumerable.Range(0, 100).Select(i => new string((char)('A' + i % 26), 10) + "\n"));
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(false));
        var log = new RotatingLogFile(path, maxBytes: 1024, archives: 1);

        var tail = log.ReadTail(maxLines: 2, maxBytes: 27);

        Assert.Equal(new[] { new string('U', 10), new string('V', 10) }, tail);
    }

    [Fact]
    public async Task ReadTail_BoundaryBetweenCrAndLfDoesNotAddAnEmptyLine()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "crlf.log");
        var content = "first\r\nsecond\r\nthird";
        await File.WriteAllTextAsync(path, content);
        var log = new RotatingLogFile(path, maxBytes: 100, archives: 1);
        var maxBytes = Encoding.UTF8.GetByteCount("\nsecond\r\nthird");

        Assert.Equal(new[] { "second", "third" }, log.ReadTail(10, maxBytes));
    }

    [Fact]
    public async Task ReadTail_RespectsZeroLimits()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "small.log");
        await File.WriteAllTextAsync(path, "line");
        var log = new RotatingLogFile(path, maxBytes: 100, archives: 1);

        Assert.Empty(log.ReadTail(0, 100));
        Assert.Empty(log.ReadTail(10, 0));
    }
}
