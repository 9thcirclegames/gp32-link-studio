namespace GP32.Link.Core.Sync;

public enum SyncFolderStatus
{
    /// <summary>The folder can be synchronised: empty, or holding the four folders of a valid SMC.</summary>
    Valid,
    NotFound,
    NotAFolder,
    MissingFolders,
    Unreadable,
}

/// <param name="Missing">The required folders that are absent, in canonical (upper-case) spelling.</param>
/// <param name="IsEmpty">Valid and empty: the first synchronisation copies the whole SMC into it.</param>
public sealed record SyncFolderResult(SyncFolderStatus Status, IReadOnlyList<string> Missing, bool IsEmpty)
{
    public bool IsValid => Status == SyncFolderStatus.Valid;
}

/// <summary>A PC folder may be synchronised with an SMC only if it is empty or already shaped like one.</summary>
public static class SyncFolderCheck
{
    public static readonly IReadOnlyList<string> RequiredFolders = ["GAME", "GPETC", "GPMM", "GPSYS"];

    /// <summary>
    /// Hidden, system and reparse-point entries (desktop.ini, Thumbs.db, $RECYCLE.BIN, junctions) do not count as
    /// content, so a folder holding only those is empty. Names are compared without regard to case; other entries
    /// next to the four folders are allowed.
    /// </summary>
    public static SyncFolderResult Evaluate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return new SyncFolderResult(SyncFolderStatus.NotFound, [], false);
        if (File.Exists(path))
            return new SyncFolderResult(SyncFolderStatus.NotAFolder, [], false);
        if (!Directory.Exists(path))
            return new SyncFolderResult(SyncFolderStatus.NotFound, [], false);

        try
        {
            var visible = new DirectoryInfo(path).EnumerateFileSystemInfos().Where(IsRelevant).ToList();
            if (visible.Count == 0)
                return new SyncFolderResult(SyncFolderStatus.Valid, [], IsEmpty: true);

            var folders = visible.OfType<DirectoryInfo>().Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = RequiredFolders.Where(required => !folders.Contains(required)).ToList();
            return missing.Count == 0
                ? new SyncFolderResult(SyncFolderStatus.Valid, [], IsEmpty: false)
                : new SyncFolderResult(SyncFolderStatus.MissingFolders, missing, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SyncFolderResult(SyncFolderStatus.Unreadable, [], false);
        }
    }

    internal static bool IsRelevant(FileSystemInfo entry) =>
        (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) == 0;
}
