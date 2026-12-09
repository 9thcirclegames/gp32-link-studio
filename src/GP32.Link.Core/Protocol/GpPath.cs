namespace GP32.Link.Core.Protocol;

public static class GpPath
{
    public const string Root = @"gp:\";
    public const char Separator = '\\';

    /// <summary>Formats a path for the GP32 protocol, preserving the original mk_gppath() prefix behavior.</summary>
    public static string ToWire(string? path, bool isDirectory)
    {
        if (string.IsNullOrEmpty(path))
            return @"gp:\";

        if (path.StartsWith(@"gp:\", StringComparison.Ordinal))
        {
            if (isDirectory && !path.EndsWith('\\'))
                return path + '\\';
            return path;
        }

        var relative = path.TrimStart('/', '\\').Replace('/', '\\');
        var result = @"gp:\" + relative;
        if (isDirectory && !result.EndsWith('\\'))
            result += '\\';
        return result;
    }

    /// <summary>Splits a protocol path using the original SplitGpPath behavior.</summary>
    public static (string? Dir, string Name) Split(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var lastSeparator = path.LastIndexOfAny(['\\', '/']);
        if (lastSeparator < 0)
            return (null, path);

        var directory = path[..lastSeparator];
        var name = path[(lastSeparator + 1)..];
        if (directory.Equals("gp:", StringComparison.OrdinalIgnoreCase) ||
            directory.Equals(@"gp:\", StringComparison.OrdinalIgnoreCase))
            return (null, name);
        return (directory, name);
    }

    /// <summary>Normalizes a path in the panel/UI domain, rooted at <c>gp:\</c>.</summary>
    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Root;

        var relative = path.Replace('/', '\\');
        if (relative.StartsWith("gp:", StringComparison.OrdinalIgnoreCase))
            relative = relative[3..];

        var segments = new List<string>();
        foreach (var segment in relative.Split(Separator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
                continue;
            if (segment == "..")
            {
                if (segments.Count > 0)
                    segments.RemoveAt(segments.Count - 1);
                continue;
            }
            segments.Add(segment);
        }

        return segments.Count == 0 ? Root : Root + string.Join(Separator, segments);
    }

    public static bool IsRoot(string? path) => Normalize(path).Equals(Root, StringComparison.OrdinalIgnoreCase);

    public static string Combine(string dir, string name)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(['\\', '/', ':']) >= 0)
            throw new ArgumentException("A GP32 path name must be a non-empty single segment.", nameof(name));

        return Normalize(Normalize(dir) + Separator + name);
    }

    public static string Parent(string path)
    {
        var normalized = Normalize(path);
        if (IsRoot(normalized))
            return Root;

        return Normalize(normalized[..normalized.LastIndexOf(Separator)]);
    }

    public static string ToRelative(string? path) => Normalize(path)[Root.Length..];

    public static string ToAbsolute(string? relative) => Normalize(relative);

    public static bool IsGpPath(string? path) => path?.StartsWith("gp:", StringComparison.OrdinalIgnoreCase) == true;

    public static string Join(string relativeDirectory, string name) =>
        relativeDirectory.Length == 0 ? name : $"{relativeDirectory}{Separator}{name}";

    public static (string Dir, string Name) SplitRelative(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        var lastSeparator = relativePath.LastIndexOf(Separator);
        return lastSeparator < 0
            ? ("", relativePath)
            : (relativePath[..lastSeparator], relativePath[(lastSeparator + 1)..]);
    }
}
