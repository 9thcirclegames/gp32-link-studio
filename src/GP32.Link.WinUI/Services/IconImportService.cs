using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using GP32.Link.Core.Fxe;
using GP32.Link.Core.Localization;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace GP32.Link.WinUI.Services;

/// <summary>Picks a picture and converts it to the 32x32, 256-colour GP32 icon.</summary>
internal static class IconImportService
{
    /// <param name="Lossless">True when a BMP already in the GP32 format was copied without any conversion.</param>
    public sealed record Result(byte[] Raw, bool Lossless);

    public static async Task<string?> PickFileAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (var extension in new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp" })
            picker.FileTypeFilter.Add(extension);

        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowRef!));
        StorageFile? file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    /// <summary>Decodes and converts on a worker thread. Throws <see cref="InvalidDataException"/> with a localized message.</summary>
    public static Task<Result> ImportAsync(string path) => Task.Run(() => Import(path));

    private static Result Import(string path)
    {
        try
        {
            if (new FileInfo(path).Length > ImageImportPolicy.MaxFileBytes)
                throw new InvalidDataException(LocalizedStrings.Fmt(UiKeys.Fxe_Err_IconTooBig, ImageImportPolicy.MaxFileMegabytes));

            var data = ReadImageData(path);
            if (path.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase)
                && FxeIcon.TryFromGp32Bmp(data, out var exact))
                return new Result(exact, Lossless: true);

            EnsureSupportedSize(ImageImportPolicy.Preflight(data));

            return new Result(FxeIcon.FromBgra32(ResizeToBgra(data)), Lossless: false);
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException(LocalizedStrings.Fmt(UiKeys.Fxe_Err_IconRead, ex.Message), ex);
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException)
        {
            throw new InvalidDataException(LocalizedStrings.Instance[UiKeys.Fxe_Err_IconNotImage], ex);
        }
    }

    // The picture is fitted inside 32x32 keeping its proportions; the margin stays transparent (white once on the palette).
    private static byte[] ResizeToBgra(byte[] bytes)
    {
        // Animated GIFs import frame 0.
        // GDI+ keeps the stream alive for the lifetime of the bitmap; decode the same snapshot that passed preflight.
        using var stream = new MemoryStream(bytes, writable: false);
        using var source = new Bitmap(stream);
        int width = source.Width, height = source.Height;
        EnsureSupportedSize(width, height);
        var orientation = ReadOrientation(source);

        using var canvas = new Bitmap(FxeIcon.Side, FxeIcon.Side, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(canvas))
        using (var attributes = new ImageAttributes())
        {
            graphics.Clear(Color.Transparent);
            var scale = Math.Min((double)FxeIcon.Side / width, (double)FxeIcon.Side / height);

            // Enlarging keeps hard pixel edges (pixel art); shrinking is smoothed.
            var enlarging = scale >= 1;
            graphics.InterpolationMode = enlarging ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = enlarging ? PixelOffsetMode.Half : PixelOffsetMode.HighQuality;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            attributes.SetWrapMode(WrapMode.TileFlipXY);

            var drawWidth = Math.Max(1, (int)Math.Round(width * scale));
            var drawHeight = Math.Max(1, (int)Math.Round(height * scale));
            var target = new Rectangle((FxeIcon.Side - drawWidth) / 2, (FxeIcon.Side - drawHeight) / 2, drawWidth, drawHeight);
            graphics.DrawImage(source, target, 0, 0, width, height, GraphicsUnit.Pixel, attributes);
        }

        // Format32bppArgb is B,G,R,A in memory with no row padding at this width.
        var data = canvas.LockBits(
            new Rectangle(0, 0, FxeIcon.Side, FxeIcon.Side), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bgra = new byte[FxeIcon.BgraLength];
            Marshal.Copy(data.Scan0, bgra, 0, bgra.Length);
            return orientation.ApplyToSquareBgra(bgra, FxeIcon.Side);
        }
        finally
        {
            canvas.UnlockBits(data);
        }
    }

    private static byte[] ReadImageData(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > ImageImportPolicy.MaxFileBytes)
            throw new InvalidDataException(LocalizedStrings.Fmt(UiKeys.Fxe_Err_IconTooBig, ImageImportPolicy.MaxFileMegabytes));

        var data = new byte[(int)stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    private static void EnsureSupportedSize(int width, int height) =>
        EnsureSupportedSize(ImageImportPolicy.Check(width, height));

    private static void EnsureSupportedSize(ImageSizeProblem problem)
    {
        switch (problem)
        {
            case ImageSizeProblem.SideTooLarge:
                throw new InvalidDataException(LocalizedStrings.Fmt(UiKeys.Fxe_Err_IconDimensions, ImageImportPolicy.MaxSide));
            case ImageSizeProblem.TooManyPixels:
                throw new InvalidDataException(LocalizedStrings.Fmt(UiKeys.Fxe_Err_IconPixels, ImageImportPolicy.MaxMegapixels));
            case ImageSizeProblem.Empty:
                throw new InvalidDataException(LocalizedStrings.Instance[UiKeys.Fxe_Err_IconInvalid]);
            case ImageSizeProblem.Unreadable:
                throw new InvalidDataException(LocalizedStrings.Instance[UiKeys.Fxe_Err_IconNotImage]);
        }
    }

    private static ImageOrientation ReadOrientation(Image image)
    {
        try
        {
            const int orientationPropertyId = 0x0112;
            if (Array.IndexOf(image.PropertyIdList, orientationPropertyId) < 0)
                return ImageOrientation.FromExif(1);

            var value = image.GetPropertyItem(orientationPropertyId)?.Value;
            if (value is not { Length: >= 2 })
                return ImageOrientation.FromExif(1);

            return ImageOrientation.FromExif(value[0] | value[1] << 8);
        }
        catch
        {
            return ImageOrientation.FromExif(1);
        }
    }
}
