using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using GP32.Link.Core;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace GP32.Link.WinUI.Services;

internal static class ShellIconProvider
{
    private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CacheLock = new();

    // Files whose icon is file-specific (an embedded icon), not shared by extension.
    private static readonly HashSet<string> PerPathExtensions = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico" };

    // A folder can hold thousands of files: the cache is per extension, so the cap only matters
    // after browsing many folders full of per-path executables. Clearing is cheap (icons reload).
    private const int MaxCacheEntries = 4096;

    private const uint FileAttributeDirectory = 0x10;
    private const uint FileAttributeNormal = 0x80;

    private const uint ShgfiIcon = 0x100;
    private const uint ShgfiSmallIcon = 0x1;
    private const uint ShgfiUseFileAttributes = 0x10;

    public static ImageSource GetForPath(string fullPath, bool isDirectory)
    {
        if (isDirectory)
            return GetOrCreate($"path:{fullPath}", () => LoadBestIconForPath(fullPath, isDirectory: true));

        var key = $"path:{fullPath}";
        return GetOrCreate(key, () => LoadBestIconForPath(fullPath, isDirectory: false));
    }

    /// <summary>
    /// Icon for a file in a listing: files of the same extension share one cached icon, like Explorer.
    /// Only formats with an embedded per-file icon (.exe, .lnk, .ico) are loaded per path.
    /// </summary>
    public static ImageSource GetForFile(string fullPath)
    {
        var extension = Path.GetExtension(fullPath);
        if (!string.IsNullOrEmpty(extension) && PerPathExtensions.Contains(extension))
            return GetForPath(fullPath, isDirectory: false);

        var key = $"ext:{NormalizeExtension(extension ?? string.Empty)}";
        return GetOrCreate(key, () =>
        {
            try
            {
                return LoadIcon(NormalizeExtension(extension ?? string.Empty), FileAttributeNormal, useFileAttributes: true);
            }
            catch
            {
                return LoadBestIconForPath(fullPath, isDirectory: false);
            }
        });
    }

    public static ImageSource GetForName(string name, bool isDirectory)
    {
        if (isDirectory || string.Equals(name, "..", StringComparison.Ordinal))
        {
            return GetOrCreate("probe:dir", () =>
            {
                var folderProbePath = EnsureProbeFolderPath();
                return LoadBestIconForPath(folderProbePath, isDirectory: true);
            });
        }

        var extension = Path.GetExtension(name);
        if (string.IsNullOrWhiteSpace(extension))
            extension = ".bin";

        var key = $"probe:{extension}";
        return GetOrCreate(key, () =>
        {
            try
            {
                var normalizedExtension = NormalizeExtension(extension);
                return LoadIcon(normalizedExtension, FileAttributeNormal, useFileAttributes: true);
            }
            catch
            {
                var fileProbePath = EnsureProbeFilePath(extension);
                return LoadBestIconForPath(fileProbePath, isDirectory: false);
            }
        });
    }

    private static ImageSource GetOrCreate(string key, Func<ImageSource> factory)
    {
        lock (CacheLock)
        {
            if (Cache.TryGetValue(key, out var cached))
                return cached;
        }

        var created = factory();
        lock (CacheLock)
        {
            if (Cache.Count >= MaxCacheEntries)
                Cache.Clear();
            if (!Cache.ContainsKey(key))
                Cache[key] = created;
            return Cache[key];
        }
    }

    public static void ClearCache()
    {
        lock (CacheLock)
            Cache.Clear();
    }

    private static ImageSource LoadIcon(string path, uint attributes, bool useFileAttributes)
    {
        var flags = ShgfiIcon | ShgfiSmallIcon | (useFileAttributes ? ShgfiUseFileAttributes : 0);
        SHFILEINFOW info = default;
        var result = SHGetFileInfo(path, attributes, out info, (uint)Marshal.SizeOf<SHFILEINFOW>(), flags);
        if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            throw new InvalidOperationException($"Impossibile leggere l'icona shell per '{path}'.");

        try
        {
            return ConvertHIconToImageSource(info.hIcon);
        }
        finally
        {
            _ = DestroyIcon(info.hIcon);
        }
    }

    private static ImageSource LoadBestIconForPath(string fullPath, bool isDirectory)
    {
        if (isDirectory)
        {
            try
            {
                return LoadIcon(fullPath, FileAttributeDirectory, useFileAttributes: false);
            }
            catch
            {
                return LoadThumbnailIcon(fullPath, isDirectory: true);
            }
        }

        try
        {
            return LoadIcon(fullPath, FileAttributeNormal, useFileAttributes: false);
        }
        catch
        {
            return LoadThumbnailIcon(fullPath, isDirectory: false);
        }
    }

    private static string EnsureProbeFilePath(string extension)
    {
        var safeExtension = NormalizeExtension(extension);

        var root = AppPaths.Default.MimeProbes;
        Directory.CreateDirectory(root);
        var probePath = Path.Combine(root, $"probe{safeExtension}");
        if (!File.Exists(probePath))
            File.WriteAllBytes(probePath, Array.Empty<byte>());

        return probePath;
    }

    private static string EnsureProbeFolderPath()
    {
        var root = AppPaths.Default.MimeProbes;
        var probeFolder = Path.Combine(root, "folder-probe");
        Directory.CreateDirectory(probeFolder);
        return probeFolder;
    }

    private static string NormalizeExtension(string extension)
    {
        var safeExtension = new string(extension.Where(ch => char.IsLetterOrDigit(ch) || ch == '.').ToArray());
        if (string.IsNullOrWhiteSpace(safeExtension) || safeExtension == ".")
            safeExtension = ".bin";
        if (!safeExtension.StartsWith('.'))
            safeExtension = "." + safeExtension;
        return safeExtension;
    }

    private static ImageSource LoadThumbnailIcon(string fullPath, bool isDirectory)
    {
        StorageItemThumbnail? thumb = null;
        try
        {
            if (isDirectory)
            {
                var folder = StorageFolder.GetFolderFromPathAsync(fullPath).AsTask().GetAwaiter().GetResult();
                thumb = folder.GetThumbnailAsync(ThumbnailMode.ListView, 16, ThumbnailOptions.UseCurrentScale)
                    .AsTask().GetAwaiter().GetResult();
            }
            else
            {
                var file = StorageFile.GetFileFromPathAsync(fullPath).AsTask().GetAwaiter().GetResult();
                thumb = file.GetThumbnailAsync(ThumbnailMode.ListView, 16, ThumbnailOptions.UseCurrentScale)
                    .AsTask().GetAwaiter().GetResult();
            }

            if (thumb is null)
                throw new InvalidOperationException($"Impossibile leggere la thumbnail shell per '{fullPath}'.");

            var image = new BitmapImage();
            image.SetSource(thumb);
            return image;
        }
        finally
        {
            thumb?.Dispose();
        }
    }

    private static ImageSource ConvertHIconToImageSource(IntPtr hIcon)
    {
        using var bitmap = Bitmap.FromHicon(hIcon);
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        stream.Position = 0;
        var image = new BitmapImage();
        image.SetSource(stream.AsRandomAccessStream());
        return image;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        out SHFILEINFOW psfi,
        uint cbFileInfo,
        uint uFlags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFOW
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

}
