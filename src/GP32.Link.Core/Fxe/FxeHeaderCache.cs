using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace GP32.Link.Core.Fxe;

/// <summary>
/// Remembers the header of .fxe files seen on the GP32 so the panel can show their icon without a USB read.
/// Keyed by the normalised GP32 path plus the file size, so a replaced file of another size is a miss.
/// Entries never expire. Every failure is a miss: the cache is cosmetic.
/// </summary>
public sealed class FxeHeaderCache
{
    private readonly string _directory;

    public FxeHeaderCache(string directory) => _directory = directory;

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
                try { File.Delete(temp); } catch (Exception) { /* best effort */ }
            }

            return false;
        }
    }

    private string FilePath(string gpPath, long size)
    {
        var key = $"{gpPath.Replace('/', '\\').ToUpperInvariant()}|{size}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Path.Combine(_directory, Convert.ToHexString(hash, 0, 16).ToLowerInvariant() + ".hdr");
    }
}
