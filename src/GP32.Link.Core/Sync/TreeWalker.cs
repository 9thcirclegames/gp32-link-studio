using GP32.Link.Core.Protocol;

namespace GP32.Link.Core.Sync;

/// <summary>Everything found under one or more roots, keyed by relative path without regard to case.</summary>
public sealed class SyncTree
{
    private readonly Dictionary<string, SyncNode> _nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _collisions = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<SyncNode> Nodes => _nodes.Values;

    public int Count => _nodes.Count;

    public bool IsCollision(string path) => _collisions.Contains(path);

    public bool TryGet(string path, out SyncNode node) => _nodes.TryGetValue(path, out node!);

    public SyncNode? Get(string path) => _nodes.GetValueOrDefault(path);

    public bool Add(SyncNode node)
    {
        if (_nodes.TryAdd(node.Path, node))
            return true;

        if (_nodes.TryGetValue(node.Path, out var existing)
            && !string.Equals(existing.Path, node.Path, StringComparison.Ordinal))
            _collisions.Add(node.Path);

        return false;
    }
}

public static class TreeWalker
{
    public const int MaxDepth = 16;
    public const int MaxNodes = 20_000;

    /// <summary>
    /// Scans <paramref name="directory"/> into <paramref name="into"/> (or a new tree), through its subfolders unless
    /// <paramref name="recursive"/> is false. The start folder itself is not added.
    /// </summary>
    public static async Task<SyncTree> ScanAsync(
        ISyncStore store, string directory = "", CancellationToken ct = default, SyncTree? into = null, bool recursive = true)
    {
        var tree = into ?? new SyncTree();
        var pending = new Stack<(string Directory, int Depth)>();
        pending.Push((directory, 0));

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (current, depth) = pending.Pop();
            var folders = new List<string>();
            foreach (var entry in await store.ListAsync(current, ct))
            {
                if (!IsUsableName(entry.Name))
                    continue;

                var path = Join(current, entry.Name);
                if (!tree.Add(new SyncNode(path, entry.IsDirectory, entry.IsDirectory ? 0 : entry.Size, entry.Modified)))
                    continue;
                if (tree.Count > MaxNodes)
                    throw new SyncLimitException(SyncLimit.Entries);

                if (entry.IsDirectory && recursive)
                    folders.Add(path);
            }

            foreach (var folder in folders)
            {
                if (tree.IsCollision(folder))
                    continue;
                if (depth + 1 > MaxDepth)
                    throw new SyncLimitException(SyncLimit.Depth);
                pending.Push((folder, depth + 1));
            }
        }

        return tree;
    }

    /// <summary>The entry at <paramref name="path"/>, or null when its folder does not list it.</summary>
    public static async Task<SyncNode?> FindAsync(ISyncStore store, string path, CancellationToken ct = default)
    {
        var slash = path.LastIndexOf('\\');
        var parent = slash < 0 ? "" : path[..slash];
        var name = path[(slash + 1)..];
        var entry = (await store.ListAsync(parent, ct))
            .FirstOrDefault(e => IsUsableName(e.Name) && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
        return entry is null ? null : new SyncNode(Join(parent, entry.Name), entry.IsDirectory, entry.IsDirectory ? 0 : entry.Size, entry.Modified);
    }

    public static string Join(string directory, string name) => GpPath.Join(directory, name);

    // "." and ".." would make the walk loop forever; a separator or a drive colon in a name would escape its folder.
    private static bool IsUsableName(string name) =>
        name.Length > 0 && name is not ("." or "..") && name.IndexOfAny(['\\', '/', ':']) < 0;
}
