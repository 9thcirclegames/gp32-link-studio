namespace GP32.Link.Core.Fxe;

public enum ImageSizeProblem
{
    None,
    Empty,
    SideTooLarge,
    TooManyPixels,
    Unreadable
}

public static class ImageImportPolicy
{
    public const long MaxFileMegabytes = 20;
    public const long MaxFileBytes = MaxFileMegabytes * ByteUnits.MiB;
    public const int MaxSide = 8192;
    public const long MaxPixels = 16_000_000L;
    public const int MaxMegapixels = 16;

    public static ImageSizeProblem Check(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return ImageSizeProblem.Empty;
        if (width > MaxSide || height > MaxSide)
            return ImageSizeProblem.SideTooLarge;
        if ((long)width * height > MaxPixels)
            return ImageSizeProblem.TooManyPixels;

        return ImageSizeProblem.None;
    }

    public static ImageSizeProblem Preflight(ReadOnlySpan<byte> data)
    {
        // The icon picker allows only PNG, GIF, BMP and JPEG, so unparseable input fails closed.
        return ImageHeader.TryReadSize(data, out var width, out var height)
            ? Check(width, height)
            : ImageSizeProblem.Unreadable;
    }
}
