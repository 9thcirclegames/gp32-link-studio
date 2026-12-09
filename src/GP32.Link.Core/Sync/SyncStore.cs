namespace GP32.Link.Core.Sync;

public enum Side { Pc, Smc }

public sealed class TargetProtectedException : IOException
{
    public TargetProtectedException(string path) : base($"The target '{path}' is protected.") => Path = path;

    public string Path { get; }
}

internal static class SyncPaths
{
    public static bool HasAncestorIn(string path, HashSet<string> ancestors)
    {
        for (var slash = path.LastIndexOf('\\'); slash > 0; slash = path.LastIndexOf('\\', slash - 1))
            if (ancestors.Contains(path[..slash]))
                return true;
        return false;
    }
}

public static class SideExtensions
{
    public static Side Opposite(this Side side) => side == Side.Pc ? Side.Smc : Side.Pc;
}

/// <summary>One entry as a store lists it: a bare name, never a path.</summary>
public sealed record StoreEntry(string Name, bool IsDirectory, long Size, DateTime? Modified);

/// <summary>An entry of a scanned tree. <see cref="Path"/> is relative to the store root and uses '\' as separator.</summary>
public sealed record SyncNode(string Path, bool IsDirectory, long Size, DateTime? Modified)
{
    public string Name => Path[(Path.LastIndexOf('\\') + 1)..];
}

/// <summary>
/// One side of a synchronisation: the SMC (over USB) or a folder on the PC. All paths are relative to the store
/// root, use '\' and never start with one; "" is the root itself.
/// </summary>
public interface ISyncStore
{
    /// <summary>True when writing over an existing file replaces it (the PC); false when it must be removed first (the SMC).</summary>
    bool WriteReplacesExisting { get; }

    Task<IReadOnlyList<StoreEntry>> ListAsync(string directory, CancellationToken ct);

    Task<byte[]> ReadAsync(string path, IProgress<long>? bytes);

    /// <summary>Creates the file, or on the PC replaces it atomically. The parent folder exists.</summary>
    Task WriteAsync(string path, byte[] data, IProgress<long>? bytes);

    Task DeleteFileAsync(string path);

    /// <summary>The PC removes a whole folder when <paramref name="recursive"/>; the SMC only empty ones.</summary>
    Task DeleteDirectoryAsync(string path, bool recursive);

    Task MakeDirectoryAsync(string path);

    /// <summary>Free bytes on the target, or null when not meaningful (the PC).</summary>
    Task<long?> GetFreeSpaceAsync();
}

/// <summary>The store cannot continue (device gone, link in an uncertain state): the whole job stops.</summary>
public sealed class SyncAbortException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A listing may be cut short (the SMC returns at most <see cref="GP32.Link.Core.Protocol.Gp32Limits.MaxListingEntries"/> entries), so acting on it would be unsafe.</summary>
public sealed class IncompleteListingException(string directory)
    : Exception($"The listing of '{directory}' is incomplete.")
{
    public string Directory { get; } = directory;
}

public enum SyncLimit { Depth, Entries }

public sealed class SyncLimitException(SyncLimit limit) : Exception($"Scan limit exceeded: {limit}.")
{
    public SyncLimit Limit { get; } = limit;
}
