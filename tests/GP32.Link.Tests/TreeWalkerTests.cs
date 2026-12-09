using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public class TreeWalkerTests
{
    [Fact]
    public async Task Scan_ReturnsEverythingWithRelativePaths()
    {
        var store = new MemoryStore(false).File("GAME\\A.FXE", 5).Dir("GPSYS").File("TOP.TXT", 1);

        var tree = await TreeWalker.ScanAsync(store);

        Assert.Equal(["GAME", "GAME\\A.FXE", "GPSYS", "TOP.TXT"], tree.Nodes.Select(n => n.Path).OrderBy(p => p, StringComparer.Ordinal));
        Assert.Equal(5, tree.Get("game\\a.fxe")!.Size);
        Assert.True(tree.Get("GAME")!.IsDirectory);
    }

    [Fact]
    public async Task Scan_WithoutRecursion_ListsOnlyTheStartFolder()
    {
        var store = new MemoryStore(false).File("GAME\\A.FXE", 5).File("TOP.TXT", 1);

        var tree = await TreeWalker.ScanAsync(store, recursive: false);

        Assert.Equal(["GAME", "TOP.TXT"], tree.Nodes.Select(n => n.Path).OrderBy(p => p, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Scan_NeverFollowsDotEntriesOrNamesWithSeparators()
    {
        var store = new MemoryStore(false) { ListDotEntries = true }.File("A.TXT", 1);

        var tree = await TreeWalker.ScanAsync(store);

        Assert.Equal(["A.TXT"], tree.Nodes.Select(n => n.Path));
    }

    [Fact]
    public async Task TreeWalker_DoesNotDescendIntoACollidedFolder()
    {
        var store = new MemoryStore(false, caseSensitive: true)
            .File("D\\X.TXT", 1)
            .File("d\\Y.TXT", 1)
            .File("GOOD\\Z.TXT", 1);

        var tree = await TreeWalker.ScanAsync(store);

        Assert.Equal(["", "GOOD"], store.Listings);
        Assert.True(tree.IsCollision("D"));
        Assert.Contains(tree.Nodes, node => node.Path == "GOOD\\Z.TXT");
        Assert.DoesNotContain(tree.Nodes, node => node.Path.EndsWith("X.TXT", StringComparison.OrdinalIgnoreCase)
            || node.Path.EndsWith("Y.TXT", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SyncTree_SamePathTwice_IsNotACollision()
    {
        var tree = new SyncTree();
        var node = new SyncNode("GAME\\A.TXT", false, 1, null);

        Assert.True(tree.Add(node));
        Assert.False(tree.Add(node));

        Assert.False(tree.IsCollision("GAME\\A.TXT"));
        Assert.False(tree.IsCollision("game\\a.txt"));
    }

    [Fact]
    public void SyncTree_ThreeWayCollision_StaysFlagged()
    {
        var tree = new SyncTree();

        Assert.True(tree.Add(new SyncNode("Name", false, 1, null)));
        Assert.False(tree.Add(new SyncNode("name", false, 2, null)));
        Assert.False(tree.Add(new SyncNode("NAME", false, 3, null)));

        Assert.Equal(1, tree.Count);
        Assert.True(tree.IsCollision("Name"));
        Assert.True(tree.IsCollision("name"));
        Assert.True(tree.IsCollision("NAME"));
    }

    [Fact]
    public async Task Scan_DeeperThanTheLimit_Throws()
    {
        var deep = string.Join('\\', Enumerable.Repeat("D", TreeWalker.MaxDepth + 2));
        var store = new MemoryStore(false).Dir(deep);

        var ex = await Assert.ThrowsAsync<SyncLimitException>(() => TreeWalker.ScanAsync(store));
        Assert.Equal(SyncLimit.Depth, ex.Limit);
    }

    [Fact]
    public async Task Scan_MoreEntriesThanTheLimit_Throws()
    {
        var store = new MemoryStore(false);
        for (var i = 0; i <= TreeWalker.MaxNodes; i++)
            store.File($"F{i}", 1);

        var ex = await Assert.ThrowsAsync<SyncLimitException>(() => TreeWalker.ScanAsync(store));
        Assert.Equal(SyncLimit.Entries, ex.Limit);
    }

    [Fact]
    public async Task Find_MatchesWithoutRegardToCase()
    {
        var store = new MemoryStore(false).File("GAME\\A.FXE", 7);

        var node = await TreeWalker.FindAsync(store, "game\\a.fxe");

        Assert.Equal(7, node!.Size);
        Assert.Equal("A.FXE", node.Name);
        Assert.Null(await TreeWalker.FindAsync(store, "GAME\\B.FXE"));
    }
}
