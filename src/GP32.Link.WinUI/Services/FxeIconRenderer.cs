using System.Runtime.InteropServices.WindowsRuntime;
using GP32.Link.Core.Fxe;
using Microsoft.UI.Xaml.Media.Imaging;

namespace GP32.Link.WinUI.Services;

/// <summary>Turns the 32x32 raw icon of a .fxe into bitmaps for the file lists and the details dialog. UI thread only.</summary>
internal static class FxeIconRenderer
{
    /// <summary>The dialog shows 128 DIP; a 256 px source keeps the pixel blocks sharp up to 200% scaling.</summary>
    public const int DialogSide = FxeIcon.Side * 8;

    public const int ListSide = FxeIcon.Side / 2;

    public static byte[] ToListBgra(ReadOnlySpan<byte> raw) =>
        FxeIcon.Downscale2x(FxeIcon.ToBgra32(raw), FxeIcon.Side);

    public static byte[] ToDialogBgra(ReadOnlySpan<byte> raw) =>
        FxeIcon.UpscaleNearest(FxeIcon.ToBgra32(raw), FxeIcon.Side, DialogSide / FxeIcon.Side);

    public static WriteableBitmap ToBitmap(byte[] bgra, int side)
    {
        var bitmap = new WriteableBitmap(side, side);
        using (var pixels = bitmap.PixelBuffer.AsStream())
            pixels.Write(bgra, 0, bgra.Length);
        bitmap.Invalidate();
        return bitmap;
    }
}
