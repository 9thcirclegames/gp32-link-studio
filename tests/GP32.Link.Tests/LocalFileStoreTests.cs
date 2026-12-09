using GP32.Link.Core.Protocol;
using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public class LocalFileStoreTests
{
    private static string[] Names(IReadOnlyList<StoreEntry> entries) => entries.Select(e => e.Name).OrderBy(n => n).ToArray();

    private static string AsStorePath(string name) => name.Length == 0 ? "\\" : name.Replace("\\", "\\\\", StringComparison.Ordinal);

    public static IEnumerable<object[]> InvalidPcNames => PcNameCases.Invalid.Select(name => new object[] { name });

    public static IEnumerable<object[]> ValidPcNames => PcNameCases.Valid.Select(name => new object[] { name });

    public static IEnumerable<object[]> AllPcNames => PcNameCases.Invalid.Concat(PcNameCases.Valid)
        .Select(name => new object[] { name, Gp32Names.IsValidOnPc(name) });

    [Fact]
    public async Task Write_ReplacesAtomically_AndLeavesNoTemporaryFile()
    {
        using var dir = new TempDir();
        var path = dir.Write("a.bin", [1, 2, 3]);
        var store = new LocalFileStore(dir.Root);

        await store.WriteAsync("a.bin", [9, 9], null);

        Assert.Equal(new byte[] { 9, 9 }, File.ReadAllBytes(path));
        Assert.Equal(["a.bin"], Names(await store.ListAsync("", default)));
        Assert.Empty(Directory.GetFiles(dir.Root, ".gp32sync-*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task AHiddenFileTarget_IsRefused_AndLeftIntact()
    {
        using var dir = new TempDir();
        var path = dir.Write(".hidden", [1, 2, 3]);
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
        var store = new LocalFileStore(dir.Root);

        var exception = await Assert.ThrowsAsync<TargetProtectedException>(() => store.WriteAsync(".hidden", [9], null));

        Assert.Equal(".hidden", exception.Path);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(dir.Root, ".gp32sync-*"));
    }

    [Fact]
    public async Task AHiddenFolderTarget_IsRefusedByMakeDirectory()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "hidden-folder");
        Directory.CreateDirectory(path);
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
        var store = new LocalFileStore(dir.Root);

        var exception = await Assert.ThrowsAsync<TargetProtectedException>(() => store.MakeDirectoryAsync("hidden-folder"));

        Assert.Equal("hidden-folder", exception.Path);
        Assert.True(Directory.Exists(path));
    }

    [WindowsOnlyFact]
    public async Task ASystemFileTarget_IsRefused()
    {
        using var dir = new TempDir();
        var path = dir.Write("system-file", [1]);
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.System);
        var store = new LocalFileStore(dir.Root);

        var exception = await Assert.ThrowsAsync<TargetProtectedException>(() => store.WriteAsync("system-file", [9], null));

        Assert.Equal("system-file", exception.Path);
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(dir.Root, ".gp32sync-*"));
    }

    [Fact]
    public async Task AVisibleExistingFile_IsStillReplaced()
    {
        using var dir = new TempDir();
        var path = dir.Write("visible.txt", [1]);
        var store = new LocalFileStore(dir.Root);

        // Windows short-name alias handling is UNVERIFIED here; this macOS case only checks ordinary case-insensitive spelling.
        await store.WriteAsync("VISIBLE.TXT", [2, 3], null);

        Assert.Equal(new byte[] { 2, 3 }, File.ReadAllBytes(path));
    }

    [SymlinkFact]
    public async Task ALinkAsTheLastSegment_IsRefused_AndItsTargetUntouched()
    {
        using var dir = new TempDir();
        using var outside = new TempDir();
        var target = outside.Write("target.txt", [1, 2]);
        File.CreateSymbolicLink(Path.Combine(dir.Root, "link.txt"), target);
        var store = new LocalFileStore(dir.Root);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.WriteAsync("link.txt", [9], null));

        Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(target));
    }

    [Fact]
    public async Task AFailedWrite_KeepsTheOriginal_AndCleansTheTemporaryFile()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Root, "a.bin")); // a folder where the file should go: the move fails
        var store = new LocalFileStore(dir.Root);

        await Assert.ThrowsAnyAsync<Exception>(() => store.WriteAsync("a.bin", [1], null));

        Assert.True(Directory.Exists(Path.Combine(dir.Root, "a.bin")));
        Assert.Empty(Directory.GetFiles(dir.Root, ".gp32sync-*"));
    }

    [Fact]
    public async Task List_HidesHiddenEntriesAndOurTemporaryFiles()
    {
        using var dir = new TempDir();
        dir.Write("visible.txt", [1]);
        var hiddenFile = dir.Write(".hidden", [1]);
        File.SetAttributes(hiddenFile, File.GetAttributes(hiddenFile) | FileAttributes.Hidden);
        dir.Write($".gp32sync-{Guid.NewGuid():N}.tmp", [1]);
        Directory.CreateDirectory(Path.Combine(dir.Root, "sub"));
        var store = new LocalFileStore(dir.Root);

        var entries = await store.ListAsync("", default);

        Assert.Equal(["sub", "visible.txt"], Names(entries));
        Assert.True(entries.Single(e => e.Name == "sub").IsDirectory);
        Assert.Equal(1, entries.Single(e => e.Name == "visible.txt").Size);
    }

    [Fact]
    public async Task ADriveOrFilesystemRoot_ResolvesRelativePath()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;
        var missingName = $"GP32_LINK_{Guid.NewGuid():N}.TMP";
        while (File.Exists(Path.Combine(root, missingName)) || Directory.Exists(Path.Combine(root, missingName)))
            missingName = $"GP32_LINK_{Guid.NewGuid():N}.TMP";

        var exception = await Assert.ThrowsAnyAsync<IOException>(() => new LocalFileStore(root).ReadAsync(missingName, null));
        Assert.True(exception is FileNotFoundException or DirectoryNotFoundException);
    }

    [Fact]
    public void OnlyNamesMadeByTheStore_AreTemporaryFiles()
    {
        Assert.True(LocalFileStore.IsTempName($"{LocalFileStore.TempPrefix}{Guid.NewGuid():N}.tmp"));
        Assert.False(LocalFileStore.IsTempName(".gp32sync-notes.dat"));
        Assert.False(LocalFileStore.IsTempName($"{LocalFileStore.TempPrefix}{Guid.NewGuid():N}.txt"));
        Assert.False(LocalFileStore.IsTempName($"x{LocalFileStore.TempPrefix}{Guid.NewGuid():N}.tmp"));
    }

    [Fact]
    public async Task List_OfAMissingFolder_IsEmpty()
    {
        using var dir = new TempDir();
        Assert.Empty(await new LocalFileStore(dir.Root).ListAsync("nope", default));
    }

    [Fact]
    public async Task List_CancellationIsObserved()
    {
        using var dir = new TempDir();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new LocalFileStore(dir.Root).ListAsync("", cts.Token));
    }

    [Fact]
    public async Task List_StopsAtTheTreeNodeLimit()
    {
        using var dir = new TempDir();
        for (var i = 0; i <= TreeWalker.MaxNodes; i++)
            File.WriteAllBytes(Path.Combine(dir.Root, $"F{i:D5}.TXT"), []);
        var store = new LocalFileStore(dir.Root);

        var exception = await Assert.ThrowsAsync<SyncLimitException>(() => store.ListAsync("", default));

        Assert.Equal(SyncLimit.Entries, exception.Limit);
    }

    [Fact]
    public async Task Read_RejectsOversizedFilesBeforeReadingThem()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "large.bin");
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            file.SetLength(Gp32Limits.MaxFileSize + 1);
        var store = new LocalFileStore(dir.Root);

        var exception = await Assert.ThrowsAsync<IOException>(() => store.ReadAsync("large.bin", null));

        Assert.Contains("exceeds", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("..\\outside.txt")]
    [InlineData("a\\..\\..\\x")]
    [InlineData("C:\\Windows")]
    [InlineData("a:b")]
    [InlineData("name.")]
    [InlineData("name ")]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("a\\\\b")]
    public async Task NamesThatCouldLeaveTheFolder_AreRefused(string relative)
    {
        using var dir = new TempDir();
        var store = new LocalFileStore(dir.Root);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.WriteAsync(relative, [1], null));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadAsync(relative, null));
    }

    [Theory]
    [MemberData(nameof(InvalidPcNames))]
    public async Task NamesInvalidOnThePc_AreRefused(string name)
    {
        using var dir = new TempDir();
        var store = new LocalFileStore(dir.Root);

        var path = AsStorePath(name);
        var read = store.ReadAsync(path, null);
        var write = store.WriteAsync(path, [1], null);

        await Assert.ThrowsAsync<InvalidDataException>(() => read);
        await Assert.ThrowsAsync<InvalidDataException>(() => write);
    }

    [Theory]
    [MemberData(nameof(ValidPcNames))]
    public async Task NamesValidOnThePc_AreNotRefused(string name)
    {
        using var dir = new TempDir();
        var store = new LocalFileStore(dir.Root);

        var exception = await Record.ExceptionAsync(() => store.ReadAsync(AsStorePath(name), null));

        Assert.True(exception is FileNotFoundException or DirectoryNotFoundException, exception?.GetType().Name);
    }

    [Theory]
    [MemberData(nameof(AllPcNames))]
    public async Task PlannerAndStoreAgree(string name, bool isValidOnPc)
    {
        using var dir = new TempDir();
        var store = new LocalFileStore(dir.Root);

        var exception = await Record.ExceptionAsync(() => store.ReadAsync(AsStorePath(name), null));

        Assert.Equal(!isValidOnPc, exception is InvalidDataException);
        if (isValidOnPc)
            Assert.True(exception is FileNotFoundException or DirectoryNotFoundException, exception?.GetType().Name);
    }

    [Fact]
    public async Task Members_DoNotDoIoOnTheCallerThread()
    {
        using var dir = new TempDir();
        var store = new LocalFileStore(dir.Root);

        var list = store.ListAsync("CON", default);
        var read = store.ReadAsync("CON", null);
        var write = store.WriteAsync("CON", [1], null);
        var deleteFile = store.DeleteFileAsync("CON");
        var deleteDirectory = store.DeleteDirectoryAsync("CON", recursive: false);
        var makeDirectory = store.MakeDirectoryAsync("CON");

        await Assert.ThrowsAsync<InvalidDataException>(() => list);
        await Assert.ThrowsAsync<InvalidDataException>(() => read);
        await Assert.ThrowsAsync<InvalidDataException>(() => write);
        await Assert.ThrowsAsync<InvalidDataException>(() => deleteFile);
        await Assert.ThrowsAsync<InvalidDataException>(() => deleteDirectory);
        await Assert.ThrowsAsync<InvalidDataException>(() => makeDirectory);
    }

    [SymlinkFact]
    public async Task ALinkInsideTheFolder_IsNeverFollowed()
    {
        using var dir = new TempDir();
        using var outside = new TempDir();
        Directory.CreateSymbolicLink(Path.Combine(dir.Root, "GAME"), outside.Root);
        var store = new LocalFileStore(dir.Root);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.WriteAsync("GAME\\A.FXE", [1], null));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.MakeDirectoryAsync("GAME\\SUB"));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.DeleteFileAsync("GAME\\A.FXE"));
        Assert.Empty(Directory.GetFileSystemEntries(outside.Root));
    }

    [SymlinkFact]
    public async Task AFolderHoldingALink_IsNotRemovedInOnePiece()
    {
        using var dir = new TempDir();
        using var outside = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Root, "d"));
        Directory.CreateSymbolicLink(Path.Combine(dir.Root, "d", "link"), outside.Root);
        var removed = new List<string>();
        var store = new LocalFileStore(dir.Root, (path, _) => removed.Add(path));

        await Assert.ThrowsAsync<IOException>(() => store.DeleteDirectoryAsync("d", recursive: true));
        Assert.Empty(removed);
    }

    [Fact]
    public async Task Delete_GoesThroughTheInjectedDelegate()
    {
        using var dir = new TempDir();
        dir.Write("a.txt", [1]);
        Directory.CreateDirectory(Path.Combine(dir.Root, "d"));
        var removed = new List<(string, bool)>();
        var store = new LocalFileStore(dir.Root, (path, isDirectory) => removed.Add((Path.GetFileName(path), isDirectory)));

        await store.DeleteFileAsync("a.txt");
        await store.DeleteDirectoryAsync("d", recursive: true);

        Assert.Equal([("a.txt", false), ("d", true)], removed);
    }

    [Fact]
    public async Task DeleteDirectory_WithoutRecursion_RefusesANonEmptyFolder()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Root, "d"));
        File.WriteAllBytes(Path.Combine(dir.Root, "d", "x"), [1]);
        var store = new LocalFileStore(dir.Root);

        await Assert.ThrowsAsync<IOException>(() => store.DeleteDirectoryAsync("d", recursive: false));
        Assert.True(File.Exists(Path.Combine(dir.Root, "d", "x")));
    }

    [Fact]
    public async Task MakeDirectory_AndRead_WorkOnNestedPaths()
    {
        using var dir = new TempDir();
        var store = new LocalFileStore(dir.Root);

        await store.MakeDirectoryAsync("GAME\\SAVES");
        await store.WriteAsync("GAME\\SAVES\\S.DAT", [5, 6], null);

        Assert.Equal(new byte[] { 5, 6 }, await store.ReadAsync("GAME\\SAVES\\S.DAT", null));
        Assert.Null(await store.GetFreeSpaceAsync());
    }
}
