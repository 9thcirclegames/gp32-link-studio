using GP32.Link.Core.Sync;
using Xunit;

// Shared sync test fakes; the tests live in the area files.
namespace GP32.Link.Tests;

internal sealed class CallLog
{
    public List<string> Calls { get; } = [];
}

internal sealed class RecordingProgress<T>(Action<T> record) : IProgress<T>
{
    public void Report(T value) => record(value);
}

/// <summary>An in-memory store. <paramref name="replaces"/> false behaves like the SMC: writing over a file is refused.</summary>
internal sealed class MemoryStore(bool replaces, long? free = null, bool caseSensitive = false) : ISyncStore
{
    private readonly StringComparer _comparer = caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
    private readonly StringComparison _comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
    private readonly Dictionary<string, byte[]> _files = new(caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _directories = new(caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
    private long _bytesWritten;
    private long _bytesRemoved;

    public List<string> Calls { get; } = [];

    public List<string> Listings { get; } = [];

    public CallLog? Journal { get; set; }

    public string Label { get; set; } = "";

    /// <summary>Called as (operation, path) before each mutation; return an exception to make it fail.</summary>
    public Func<string, string, Exception?>? Fault { get; set; }

    public bool ListDotEntries { get; set; }

    public long? FreeSpace { get; set; } = free;

    public int ProgressSteps { get; set; } = 1;

    public bool WriteReplacesExisting => replaces;

    public MemoryStore Dir(string path)
    {
        for (var slash = path.IndexOf('\\'); slash > 0; slash = path.IndexOf('\\', slash + 1))
            _directories.Add(path[..slash]);
        if (path.Length > 0)
            _directories.Add(path);
        return this;
    }

    public MemoryStore File(string path, int size)
    {
        var slash = path.LastIndexOf('\\');
        if (slash > 0)
            Dir(path[..slash]);
        _files[path] = new byte[size];
        return this;
    }

    public bool Has(string path) => _files.ContainsKey(path) || _directories.Contains(path);

    public int SizeOf(string path) => _files[path].Length;

    public Task<IReadOnlyList<StoreEntry>> ListAsync(string directory, CancellationToken ct)
    {
        Listings.Add(directory);
        var list = new List<StoreEntry>();
        if (ListDotEntries)
        {
            list.Add(new StoreEntry(".", true, 0, null));
            list.Add(new StoreEntry("..", true, 0, null));
        }

        foreach (var d in _directories.Where(d => _comparer.Equals(ParentOf(d), directory)))
            list.Add(new StoreEntry(d[(d.LastIndexOf('\\') + 1)..], true, 0, null));
        foreach (var (f, data) in _files.Where(f => _comparer.Equals(ParentOf(f.Key), directory)))
            list.Add(new StoreEntry(f[(f.LastIndexOf('\\') + 1)..], false, data.Length, new DateTime(2026, 12, 8)));
        return Task.FromResult<IReadOnlyList<StoreEntry>>(list);
    }

    public Task<byte[]> ReadAsync(string path, IProgress<long>? bytes)
    {
        Check("read", path);
        Record($"read {path}");
        var data = _files[path];
        ReportProgress(bytes, data.Length);
        return Task.FromResult(data);
    }

    public Task WriteAsync(string path, byte[] data, IProgress<long>? bytes)
    {
        Check("write", path);
        var parent = ParentOf(path);
        if (!DirectoryExists(parent))
            throw new DirectoryNotFoundException(parent);
        if (_directories.Contains(path))
            throw new IOException($"{path} is a folder");
        if (!replaces && _files.ContainsKey(path))
            throw new IOException($"{path} exists");

        Record($"write {path}");
        var replacedSize = replaces && _files.TryGetValue(path, out var existing) ? existing.Length : 0;
        if (GetAvailableSpace() is { } available && available + replacedSize < data.Length)
            throw new IOException("disk full");

        _bytesRemoved += replacedSize;
        _bytesWritten += data.Length;
        _files[path] = data;
        ReportProgress(bytes, data.Length);
        return Task.CompletedTask;
    }

    public Task DeleteFileAsync(string path)
    {
        Check("delete", path);
        Record($"delete {path}");
        if (!_files.Remove(path, out var data))
            throw new FileNotFoundException(path);
        _bytesRemoved += data.Length;
        return Task.CompletedTask;
    }

    public Task DeleteDirectoryAsync(string path, bool recursive)
    {
        Check("rmdir", path);
        if (!replaces && recursive)
            throw new NotSupportedException("The SMC removes only empty folders.");
        var prefix = path + "\\";
        var hasContent = _files.Keys.Concat(_directories).Any(p => p.StartsWith(prefix, _comparison));
        if (hasContent && !recursive)
            throw new IOException($"{path} is not empty");
        Record(recursive ? $"rmdir* {path}" : $"rmdir {path}");
        foreach (var f in _files.Keys.Where(p => p.StartsWith(prefix, _comparison)).ToList())
        {
            _bytesRemoved += _files[f].Length;
            _files.Remove(f);
        }
        _directories.RemoveWhere(p => _comparer.Equals(p, path) || p.StartsWith(prefix, _comparison));
        return Task.CompletedTask;
    }

    public Task MakeDirectoryAsync(string path)
    {
        Check("mkdir", path);
        if (_files.ContainsKey(path))
            throw new IOException($"{path} is a file");
        var parent = ParentOf(path);
        if (!replaces && !DirectoryExists(parent))
            throw new DirectoryNotFoundException(parent);
        Record($"mkdir {path}");
        if (replaces && parent.Length > 0)
            Dir(parent);
        Dir(path);
        return Task.CompletedTask;
    }

    public Task<long?> GetFreeSpaceAsync()
    {
        Record("free");
        return Task.FromResult(GetAvailableSpace());
    }

    private long? GetAvailableSpace() => FreeSpace is { } initial ? initial - _bytesWritten + _bytesRemoved : null;

    private void ReportProgress(IProgress<long>? progress, int length)
    {
        if (progress is null)
            return;

        var steps = Math.Max(1, ProgressSteps);
        for (var i = 1; i <= steps; i++)
            progress.Report((long)length * i / steps);
    }

    private bool DirectoryExists(string path) => path.Length == 0 || _directories.Contains(path);

    private void Record(string call)
    {
        Calls.Add(call);
        if (Journal is { } journal)
            journal.Calls.Add($"{Label}: {call}");
    }

    private void Check(string operation, string path)
    {
        if (Fault?.Invoke(operation, path) is { } failure)
            throw failure;
    }

    private static string ParentOf(string path)
    {
        var slash = path.LastIndexOf('\\');
        return slash < 0 ? "" : path[..slash];
    }
}

internal sealed class CancellingResolver(CancellationTokenSource source, ConflictAnswer answer) : IConflictResolver
{
    public Task<ConflictAnswer> ResolveAsync(ConflictInfo conflict, CancellationToken ct)
    {
        source.Cancel();
        return Task.FromResult(answer);
    }
}

internal sealed class ScriptedResolver(params ConflictAnswer[] answers) : IConflictResolver
{
    private int _next;

    public List<ConflictInfo> Asked { get; } = [];

    public Task<ConflictAnswer> ResolveAsync(ConflictInfo conflict, CancellationToken ct)
    {
        Asked.Add(conflict);
        return Task.FromResult(answers[Math.Min(_next++, answers.Length - 1)]);
    }
}

internal sealed class ThrowingResolver(Exception exception) : IConflictResolver
{
    public Task<ConflictAnswer> ResolveAsync(ConflictInfo conflict, CancellationToken ct) => Task.FromException<ConflictAnswer>(exception);
}

internal sealed class ListProgress : IProgress<SyncProgress>
{
    private readonly object _gate = new();
    private readonly List<SyncProgress> _reports = [];

    public IReadOnlyList<SyncProgress> Reports
    {
        get
        {
            lock (_gate)
                return _reports.ToArray();
        }
    }

    public void Report(SyncProgress value)
    {
        lock (_gate)
            _reports.Add(value);
    }
}

internal static class LinkSupport
{
    private static readonly Lazy<bool> Probe = new(ProbeAvailability);

    public static bool Available => Probe.Value;

    private static bool ProbeAvailability()
    {
        using var dir = new TempDir();
        var target = Path.Combine(dir.Root, "target");
        Directory.CreateDirectory(target);
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(dir.Root, "link"), target);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return false;
        }
    }
}

public sealed class SymlinkFactAttribute : FactAttribute
{
    public SymlinkFactAttribute()
    {
        if (!LinkSupport.Available)
            Skip = "Creating directory symbolic links on Windows requires Developer Mode or an elevated process.";
    }
}

public sealed class WindowsOnlyFactAttribute : FactAttribute
{
    public WindowsOnlyFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
            Skip = "This test requires Windows.";
    }
}

public class MemoryStoreTests
{
    [Fact]
    public async Task Write_WithoutTheParentFolder_Fails()
    {
        var store = new MemoryStore(false);

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => store.WriteAsync("GAME\\A.FXE", [1], null));
    }

    [Fact]
    public async Task Mkdir_OnANonReplacingStore_NeedsTheParent()
    {
        var store = new MemoryStore(false);

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => store.MakeDirectoryAsync("GAME\\SAVES"));
        store.Dir("GAME");
        await store.MakeDirectoryAsync("GAME\\SAVES");

        Assert.True(store.Has("GAME\\SAVES"));
    }

    [Fact]
    public async Task Mkdir_OnAReplacingStore_CreatesTheParents()
    {
        var store = new MemoryStore(true);

        await store.MakeDirectoryAsync("GAME\\SAVES");

        Assert.True(store.Has("GAME"));
        Assert.True(store.Has("GAME\\SAVES"));
    }

    [Fact]
    public async Task FreeSpace_FollowsWritesAndRemoves()
    {
        var store = new MemoryStore(false, free: 10).File("OLD", 4);
        Assert.Equal(10, await store.GetFreeSpaceAsync());

        await store.WriteAsync("NEW", [1, 2, 3], null);
        Assert.Equal(7, await store.GetFreeSpaceAsync());
        await store.DeleteFileAsync("NEW");
        Assert.Equal(10, await store.GetFreeSpaceAsync());
        await store.DeleteFileAsync("OLD");
        Assert.Equal(14, await store.GetFreeSpaceAsync());
    }

    [Fact]
    public async Task Write_BeyondTheFreeSpace_Fails()
    {
        var store = new MemoryStore(false, free: 2);

        var ex = await Assert.ThrowsAsync<IOException>(() => store.WriteAsync("A", [1, 2, 3], null));

        Assert.Equal("disk full", ex.Message);
        Assert.False(store.Has("A"));
        Assert.Equal(2, await store.GetFreeSpaceAsync());
    }

    [Fact]
    public async Task Write_ReportsCompletedBytes()
    {
        var store = new MemoryStore(false) { ProgressSteps = 3 };
        var reports = new List<long>();

        await store.WriteAsync("A", [1, 2, 3, 4, 5], new RecordingProgress<long>(reports.Add));

        Assert.Equal([1L, 3L, 5L], reports);
    }

    [Fact]
    public async Task SmcStyleStore_RejectsRecursiveDirectoryDelete()
    {
        var store = new MemoryStore(false).File("GAME\\A.FXE", 1);

        await Assert.ThrowsAsync<NotSupportedException>(() => store.DeleteDirectoryAsync("GAME", recursive: true));

        Assert.True(store.Has("GAME\\A.FXE"));
    }

    [Fact]
    public async Task CaseSensitiveStore_HoldsTwoNamesApartFromCase()
    {
        var store = new MemoryStore(false, caseSensitive: true).File("Name", 1).File("name", 2);

        Assert.True(store.Has("Name"));
        Assert.True(store.Has("name"));
        Assert.Equal((1, 2), (store.SizeOf("Name"), store.SizeOf("name")));
        Assert.Equal(["Name", "name"], (await store.ListAsync("", default)).Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public async Task SharedJournal_OrdersCallsAcrossStores()
    {
        var log = new CallLog();
        var pc = new MemoryStore(true) { Journal = log, Label = "pc" }.File("A.FXE", 1);
        var smc = new MemoryStore(false) { Journal = log, Label = "smc" };

        await pc.ReadAsync("A.FXE", null);
        await smc.GetFreeSpaceAsync();
        await smc.WriteAsync("B.FXE", [1], null);

        Assert.Equal(["pc: read A.FXE", "smc: free", "smc: write B.FXE"], log.Calls);
        Assert.Equal(["read A.FXE"], pc.Calls);
        Assert.Equal(["free", "write B.FXE"], smc.Calls);
    }
}
