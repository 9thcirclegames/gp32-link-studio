using GP32.Link.Core.Protocol;

namespace GP32.Link.Core.Sync;

/// <summary>A folder on the PC as one side of a synchronisation.</summary>
public sealed class LocalFileStore : ISyncStore
{
    public const string TempPrefix = ".gp32sync-";
    private const string TempSuffix = ".tmp";

    private readonly string _root;
    private readonly string _rootPrefix;
    private readonly Action<string, bool> _delete;

    /// <param name="delete">Removes a file or a folder (path, isDirectory). Defaults to a permanent delete; the app passes the Recycle Bin.</param>
    public LocalFileStore(string root, Action<string, bool>? delete = null)
    {
        var full = Path.GetFullPath(root);
        // A drive root keeps its separator: "C:" alone means the current folder of that drive.
        _root = full == Path.GetPathRoot(full) ? full : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _rootPrefix = _root.EndsWith(Path.DirectorySeparatorChar) ? _root : _root + Path.DirectorySeparatorChar;
        _delete = delete ?? PermanentDelete;
    }

    public bool WriteReplacesExisting => true;

    public Task<IReadOnlyList<StoreEntry>> ListAsync(string directory, CancellationToken ct) =>
        Task.Run<IReadOnlyList<StoreEntry>>(() =>
        {
            ct.ThrowIfCancellationRequested();
            var info = new DirectoryInfo(Resolve(directory));
            if (!info.Exists)
                return [];

            var entries = new List<StoreEntry>();
            foreach (var entry in info.EnumerateFileSystemInfos())
            {
                ct.ThrowIfCancellationRequested();
                if (!SyncFolderCheck.IsRelevant(entry) || IsTempName(entry.Name))
                    continue;

                entries.Add(entry is FileInfo file
                    ? new StoreEntry(file.Name, false, file.Length, file.LastWriteTime)
                    : new StoreEntry(entry.Name, true, 0, entry.LastWriteTime));
                if (entries.Count > TreeWalker.MaxNodes)
                    throw new SyncLimitException(SyncLimit.Entries);
            }

            return entries;
        }, ct);

    public Task<byte[]> ReadAsync(string path, IProgress<long>? bytes) =>
        Task.Run(() =>
        {
            var full = Resolve(path);
            var size = new FileInfo(full).Length;
            if (size > Gp32Limits.MaxFileSize)
                throw new IOException($"The file '{path}' exceeds the maximum supported size of {Gp32Limits.MaxFileSize} bytes.");

            var data = File.ReadAllBytes(full);
            bytes?.Report(data.Length);
            return data;
        });

    // Written beside the target and moved over it, so a failed write never leaves a half file where a good one was.
    public Task WriteAsync(string path, byte[] data, IProgress<long>? bytes) =>
        Task.Run(() =>
        {
            var target = Resolve(path);
            RefuseProtectedTarget(target, path);
            var temp = Path.Combine(Path.GetDirectoryName(target)!, $"{TempPrefix}{Guid.NewGuid():N}{TempSuffix}");
            try
            {
                File.WriteAllBytes(temp, data);
                File.Move(temp, target, overwrite: true);
                bytes?.Report(data.Length);
            }
            catch
            {
                try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
        });

    // Off the caller's thread: sending a large folder to the Recycle Bin can take seconds.
    public Task DeleteFileAsync(string path) => Task.Run(() => _delete(Resolve(path), false));

    public Task DeleteDirectoryAsync(string path, bool recursive) =>
        Task.Run(() =>
        {
            var full = Resolve(path);
            if (!recursive)
                Directory.Delete(full, recursive: false);
            else if (ContainsLink(full))
                throw new IOException($"'{path}' contains a link and was left alone.");
            else
                _delete(full, true);
        });

    public Task MakeDirectoryAsync(string path) => Task.Run(() =>
    {
        var full = Resolve(path);
        if (GetExistingInfo(full) is { } existing)
        {
            RefuseShortNameAlias(full, path);
            if (existing is DirectoryInfo && !SyncFolderCheck.IsRelevant(existing))
                throw new TargetProtectedException(path);
        }
        Directory.CreateDirectory(full);
    });

    public Task<long?> GetFreeSpaceAsync() => Task.FromResult<long?>(null);

    /// <summary>Maps a relative path under the root. Names come from a device: anything that could leave the root is refused.</summary>
    internal string Resolve(string relative)
    {
        var full = _root;
        if (relative.Length > 0)
        {
            foreach (var segment in relative.Split('\\'))
            {
                if (!Gp32Names.IsValidOnPc(segment))
                    throw new InvalidDataException($"Refused name '{segment}' in '{relative}'.");
                full = Path.Combine(full, segment);
            }
        }

        full = Path.GetFullPath(full);
        if (full != _root && !full.StartsWith(_rootPrefix, StringComparison.Ordinal))
            throw new InvalidDataException($"The path '{relative}' leaves the synchronised folder.");
        RefuseLinks(full);
        return full;
    }

    private static void RefuseProtectedTarget(string full, string path)
    {
        var existing = GetExistingInfo(full);
        if (existing is null)
            return;

        RefuseShortNameAlias(full, path);
        if (!SyncFolderCheck.IsRelevant(existing))
            throw new TargetProtectedException(path);
    }

    private static void RefuseShortNameAlias(string full, string path)
    {
        var parent = Path.GetDirectoryName(full);
        if (parent is null)
            return;

        var requestedName = path[(path.LastIndexOf('\\') + 1)..];
        var realName = new DirectoryInfo(parent).EnumerateFileSystemInfos(requestedName).FirstOrDefault()?.Name;
        if (realName is not null && !string.Equals(requestedName, realName, StringComparison.OrdinalIgnoreCase))
            throw new TargetProtectedException(path);
    }

    private static FileSystemInfo? GetExistingInfo(string full)
    {
        try
        {
            var attributes = File.GetAttributes(full);
            return attributes.HasFlag(FileAttributes.Directory) ? new DirectoryInfo(full) : new FileInfo(full);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    // The listings skip junctions and symbolic links, but a name coming from the SMC can still land on one:
    // following it would write or delete outside the synchronised folder.
    private void RefuseLinks(string full)
    {
        if (full.Length <= _rootPrefix.Length)
            return;

        var current = _root;
        foreach (var segment in full[_rootPrefix.Length..].Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(current);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return; // nothing beyond this point exists yet
            }

            if (attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"'{segment}' is a link: the synchronisation does not follow links.");
        }
    }

    // A folder goes to the Recycle Bin whole; one holding a link is refused rather than risk the shell following it.
    private static bool ContainsLink(string directory)
    {
        var options = new EnumerationOptions { AttributesToSkip = default };
        var pending = new Stack<string>([directory]);
        while (pending.Count > 0)
            foreach (var entry in new DirectoryInfo(pending.Pop()).EnumerateFileSystemInfos("*", options))
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    return true;
                if (entry is DirectoryInfo)
                    pending.Push(entry.FullName);
            }

        return false;
    }

    // Exactly the names WriteAsync generates (prefix, a GUID without dashes, suffix): a user file that merely starts alike stays visible.
    public static bool IsTempName(string name) =>
        name.Length == TempPrefix.Length + 32 + TempSuffix.Length
        && name.StartsWith(TempPrefix, StringComparison.Ordinal)
        && name.EndsWith(TempSuffix, StringComparison.Ordinal)
        && Guid.TryParseExact(name.AsSpan(TempPrefix.Length, 32), "N", out _);

    private static void PermanentDelete(string path, bool isDirectory)
    {
        if (isDirectory)
            Directory.Delete(path, recursive: true);
        else
            File.Delete(path);
    }
}
