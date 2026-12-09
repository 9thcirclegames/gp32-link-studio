using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace GP32.Link.Core.Fxe;

/// <summary>
/// The 32x32 icon of a .fxe and its conversions. Three layouts appear here:
/// raw (the file layout: palette indices, column-major, rows bottom-up), indexed (palette indices,
/// row-major, top-down) and BGRA32 (top-down, non-premultiplied, 4 bytes per pixel).
/// The raw mapping lives only in <see cref="RawToIndexed"/> and <see cref="IndexedToRaw"/>.
/// </summary>
public static class FxeIcon
{
    public const int Side = 32;
    public const int RawLength = Side * Side;
    public const int BgraLength = Side * Side * 4;
    public const int PaletteColors = 256;
    public const int PaletteLength = PaletteColors * 3;

    private static readonly byte[] Rgb = LoadPalette();

    /// <summary>The fixed GP32 256-colour palette, 768 bytes of R,G,B.</summary>
    public static ReadOnlySpan<byte> Palette => Rgb;

    // b2fxec's .bmp import: file row r (bottom-up), column c goes to icon[c * 32 + r].
    public static byte[] RawToIndexed(ReadOnlySpan<byte> raw)
    {
        RequireLength(raw.Length, RawLength, nameof(raw));
        var indexed = new byte[RawLength];
        for (var y = 0; y < Side; y++)
            for (var x = 0; x < Side; x++)
                indexed[y * Side + x] = raw[x * Side + (Side - 1 - y)];
        return indexed;
    }

    public static byte[] IndexedToRaw(ReadOnlySpan<byte> indexed)
    {
        RequireLength(indexed.Length, RawLength, nameof(indexed));
        var raw = new byte[RawLength];
        for (var y = 0; y < Side; y++)
            for (var x = 0; x < Side; x++)
                raw[x * Side + (Side - 1 - y)] = indexed[y * Side + x];
        return raw;
    }

    public static byte[] ToBgra32(ReadOnlySpan<byte> raw)
    {
        var indexed = RawToIndexed(raw);
        var bgra = new byte[BgraLength];
        for (var i = 0; i < RawLength; i++)
        {
            int p = indexed[i] * 3, o = i * 4;
            bgra[o] = Rgb[p + 2];
            bgra[o + 1] = Rgb[p + 1];
            bgra[o + 2] = Rgb[p];
            bgra[o + 3] = 255;
        }

        return bgra;
    }

    /// <summary>
    /// Maps a 32x32 BGRA picture to the palette. Transparency is composed over white and each pixel takes the
    /// nearest colour, without dithering so pixel art stays clean.
    /// </summary>
    public static byte[] FromBgra32(ReadOnlySpan<byte> bgra)
    {
        RequireLength(bgra.Length, BgraLength, nameof(bgra));
        var indexed = new byte[RawLength];
        for (var i = 0; i < RawLength; i++)
        {
            int o = i * 4, a = bgra[o + 3];
            indexed[i] = NearestIndex(OverWhite(bgra[o + 2], a), OverWhite(bgra[o + 1], a), OverWhite(bgra[o], a));
        }

        return IndexedToRaw(indexed);
    }

    /// <summary>The lowest palette index with the smallest squared RGB distance.</summary>
    public static byte NearestIndex(int r, int g, int b)
    {
        var best = 0;
        var bestDistance = int.MaxValue;
        for (var i = 0; i < PaletteColors; i++)
        {
            int dr = r - Rgb[i * 3], dg = g - Rgb[i * 3 + 1], db = b - Rgb[i * 3 + 2];
            var distance = dr * dr + dg * dg + db * db;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return (byte)best;
    }

    /// <summary>
    /// Lossless path for a .bmp already in the exact format b2fxec reads: 32x32, 8 bit, uncompressed, and every
    /// pixel index points to the same colour as in the GP32 palette. Anything else returns false.
    /// </summary>
    public static bool TryFromGp32Bmp(ReadOnlySpan<byte> bmp, [NotNullWhen(true)] out byte[]? raw)
    {
        raw = null;
        if (bmp.Length < 54 || bmp[0] != (byte)'B' || bmp[1] != (byte)'M')
            return false;

        var pixelOffset = BinaryPrimitives.ReadInt32LittleEndian(bmp[10..]);
        var dibSize = BinaryPrimitives.ReadInt32LittleEndian(bmp[14..]);
        var width = BinaryPrimitives.ReadInt32LittleEndian(bmp[18..]);
        var height = BinaryPrimitives.ReadInt32LittleEndian(bmp[22..]);
        var planes = BinaryPrimitives.ReadUInt16LittleEndian(bmp[26..]);
        var bitsPerPixel = BinaryPrimitives.ReadUInt16LittleEndian(bmp[28..]);
        var compression = BinaryPrimitives.ReadInt32LittleEndian(bmp[30..]);
        var colorsUsed = BinaryPrimitives.ReadInt32LittleEndian(bmp[46..]);

        if (dibSize < 40 || width != Side || height != Side || planes != 1 || bitsPerPixel != 8 || compression != 0)
            return false;

        var paletteCount = colorsUsed == 0 ? PaletteColors : colorsUsed;
        if (paletteCount is < 1 or > PaletteColors)
            return false;

        var paletteStart = 14L + dibSize;
        if (pixelOffset < paletteStart + paletteCount * 4L || pixelOffset + (long)RawLength > bmp.Length)
            return false;

        var indexed = new byte[RawLength];
        for (var r = 0; r < Side; r++)
        {
            for (var c = 0; c < Side; c++)
            {
                int index = bmp[pixelOffset + r * Side + c];
                if (index >= paletteCount)
                    return false;

                // BMP palette entries are stored B,G,R,0.
                var entry = (int)paletteStart + index * 4;
                if (bmp[entry] != Rgb[index * 3 + 2] || bmp[entry + 1] != Rgb[index * 3 + 1] || bmp[entry + 2] != Rgb[index * 3])
                    return false;

                indexed[(Side - 1 - r) * Side + c] = (byte)index;
            }
        }

        raw = IndexedToRaw(indexed);
        return true;
    }

    /// <summary>Halves a square BGRA picture by averaging 2x2 blocks.</summary>
    public static byte[] Downscale2x(ReadOnlySpan<byte> bgra, int side)
    {
        if (side <= 0 || side % 2 != 0)
            throw new ArgumentOutOfRangeException(nameof(side), "Side must be a positive even number.");
        RequireLength(bgra.Length, side * side * 4, nameof(bgra));

        var half = side / 2;
        var result = new byte[half * half * 4];
        for (var y = 0; y < half; y++)
        {
            for (var x = 0; x < half; x++)
            {
                for (var channel = 0; channel < 4; channel++)
                {
                    var sum = bgra[(2 * y * side + 2 * x) * 4 + channel]
                              + bgra[(2 * y * side + 2 * x + 1) * 4 + channel]
                              + bgra[((2 * y + 1) * side + 2 * x) * 4 + channel]
                              + bgra[((2 * y + 1) * side + 2 * x + 1) * 4 + channel];
                    result[(y * half + x) * 4 + channel] = (byte)((sum + 2) / 4);
                }
            }
        }

        return result;
    }

    /// <summary>Enlarges a square BGRA picture by an integer factor without smoothing.</summary>
    public static byte[] UpscaleNearest(ReadOnlySpan<byte> bgra, int side, int factor)
    {
        if (side <= 0 || factor <= 0)
            throw new ArgumentOutOfRangeException(nameof(factor), "Side and factor must be positive.");
        RequireLength(bgra.Length, side * side * 4, nameof(bgra));

        var big = side * factor;
        var result = new byte[big * big * 4];
        for (var y = 0; y < big; y++)
        {
            for (var x = 0; x < big; x++)
            {
                var source = ((y / factor) * side + x / factor) * 4;
                bgra.Slice(source, 4).CopyTo(result.AsSpan((y * big + x) * 4));
            }
        }

        return result;
    }

    private static int OverWhite(int channel, int alpha) => (channel * alpha + 255 * (255 - alpha) + 127) / 255;

    private static void RequireLength(int actual, int expected, string name)
    {
        if (actual != expected)
            throw new ArgumentException($"Expected {expected} bytes but got {actual}.", name);
    }

    private static byte[] LoadPalette()
    {
        using var stream = typeof(FxeIcon).Assembly.GetManifestResourceStream("gpstd.act")
                           ?? throw new InvalidOperationException("Embedded resource gpstd.act is missing.");
        var palette = new byte[PaletteLength];
        stream.ReadExactly(palette);
        return palette;
    }
}
