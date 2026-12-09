using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace GP32.Link.Core.Fxe;

/// <summary>
/// Remembers the header of .fxe files seen on the GP32 so the panel can show their icon without a USB read.
/// Keyed by card identity, normalised GP32 path and file size, so replaced files and other cards are misses.
/// Pruning is explicit; every cache failure is harmless because the cache is cosmetic.
/// </summary>
public sealed class FxeHeaderCache
{
    private const string EntryPrefix = "fxe-header-cache";
    private static readonly TimeSpan TemporaryFileMaxAge = TimeSpan.FromHours(1);

    private readonly string _directory;
    private readonly string _cardKey;

    public FxeHeaderCache(string directory, string cardKey = "")
    {
        _directory = directory;
        _cardKey = cardKey;
    }

    public const int DefaultMaxEntries = 2_000;
    public static readonly TimeSpan DefaultMaxAge = TimeSpan.FromDays(180);

    public static string CardKey(string? smcId, uint capacity)
    {
        var capacityText = capacity.ToString(CultureInfo.InvariantCulture);
        var identity = IsUnknownSmcId(smcId)
            ? capacityText
            : $"{smcId}\0{capacityText}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        return Convert.ToHexString(hash, 0, 16);
    }

    public int Prune() => Prune(DefaultMaxEntries, DefaultMaxAge);

    public int Prune(int maxEntries, TimeSpan maxAge)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxEntries);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAge, TimeSpan.Zero);
        if (!Directory.Exists(_directory))
            return 0;

        string[] files;
        try
        {
            files = Directory.GetFiles(_directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        var deleted = 0;
        foreach (var file in files)
        {
            if (IsExtension(file, ".hdr") && !IsEntryFileName(Path.GetFileName(file)))
                deleted += DeleteFile(file) ? 1 : 0;
        }

        var tempCutoff = DateTime.UtcNow - TemporaryFileMaxAge;
        foreach (var file in files)
        {
            if (IsExtension(file, ".tmp") && TryGetLastWriteTimeUtc(file, out var lastWriteUtc) && lastWriteUtc < tempCutoff)
                deleted += DeleteFile(file) ? 1 : 0;
        }

        var now = DateTime.UtcNow;
        var entries = new List<(string Path, DateTime LastWriteUtc)>();
        foreach (var file in files)
        {
            if (!IsEntryFileName(Path.GetFileName(file)) || !TryGetLastWriteTimeUtc(file, out var lastWriteUtc))
                continue;

            if (now - lastWriteUtc > maxAge)
                deleted += DeleteFile(file) ? 1 : 0;

            if (File.Exists(file))
                entries.Add((file, lastWriteUtc));
        }

        var excess = entries.Count - maxEntries;
        if (excess <= 0)
            return deleted;

        foreach (var entry in entries.OrderBy(entry => entry.LastWriteUtc))
        {
            if (DeleteFile(entry.Path))
            {
                deleted++;
                if (--excess == 0)
                    break;
            }
        }

        return deleted;
    }

    public bool TryGet(string gpPath, long size, [NotNullWhen(true)] out FxeHeader? header)
    {
        header = null;
        try
        {
            var file = FilePath(gpPath, size);
            var info = new FileInfo(file);
            if (!info.Exists || info.Length != FxeLayout.HeaderSize)
                return false;

            header = FxeHeader.Parse(File.ReadAllBytes(file));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FxeException)
        {
            return false;
        }
    }

    public bool Store(string gpPath, long size, ReadOnlySpan<byte> header)
    {
        if (header.Length != FxeLayout.HeaderSize || !FxeHeader.HasSignature(header))
            return false;

        string? temp = null;
        try
        {
            Directory.CreateDirectory(_directory);
            var file = FilePath(gpPath, size);
            temp = $"{file}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(temp, header.ToArray());
            File.Move(temp, file, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (temp is not null)
            {
                try { File.Delete(temp); }
                catch (Exception cleanupException) when (cleanupException is IOException or UnauthorizedAccessException)
                {
                    // Best effort: the temporary file can be pruned later.
                }
            }

            return false;
        }
    }

    private string FilePath(string gpPath, long size)
    {
        var key = $"{EntryPrefix}\0{_cardKey}\0{gpPath.Replace('/', '\\').ToUpperInvariant()}\0{size.ToString(CultureInfo.InvariantCulture)}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Path.Combine(_directory, "h2-" + Convert.ToHexString(hash, 0, 16) + ".hdr");
    }

    private static bool IsUnknownSmcId(string? smcId) =>
        string.IsNullOrEmpty(smcId) || smcId.All(character => character == '0') || smcId.All(character => character is 'f' or 'F');

    private static bool IsEntryFileName(string fileName)
    {
        if (fileName.Length != 39 || !fileName.StartsWith("h2-", StringComparison.Ordinal) || !fileName.EndsWith(".hdr", StringComparison.Ordinal))
            return false;

        for (var i = 3; i < 35; i++)
            if (fileName[i] is not (>= '0' and <= '9') and not (>= 'A' and <= 'F'))
                return false;

        return true;
    }

    private static bool IsExtension(string path, string extension) =>
        string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase);

    private static bool TryGetLastWriteTimeUtc(string path, out DateTime lastWriteUtc)
    {
        try
        {
            if (!File.Exists(path))
            {
                lastWriteUtc = default;
                return false;
            }

            lastWriteUtc = File.GetLastWriteTimeUtc(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lastWriteUtc = default;
            return false;
        }
    }

    private static bool DeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path))
                return false;

            File.Delete(path);
            return !File.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
