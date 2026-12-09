using System.Buffers.Binary;
using System.Text;
using GP32.Link.Core.Fxe;
using Xunit;

namespace GP32.Link.Tests;

public sealed class ImageHeaderTests
{
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];

    [Fact]
    public void TryReadSize_PngHeaderReadsLargeDimensionsWithoutPixelAllocation()
    {
        var png = BuildPng(30_000, 40_000);

        AssertSize(png, 30_000, 40_000);
    }

    [Fact]
    public void TryReadSize_TruncatedEmptyAndRandomDataReturnFalse()
    {
        byte[][] inputs =
        [
            [],
            [0],
            [0xFF],
            new byte[23],
            [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13]
        ];

        foreach (var input in inputs)
            Assert.False(ImageHeader.TryReadSize(input, out _, out _));
    }

    [Fact]
    public void TryReadSize_GifReadsDimensions()
    {
        var gif = BuildGif("GIF89a", 320, 240);

        AssertSize(gif, 320, 240);
    }

    [Fact]
    public void TryReadSize_BmpInfoHeaderUsesAbsoluteHeight()
    {
        var bmp = new byte[26];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18), 100);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22), -50);

        AssertSize(bmp, 100, 50);
    }

    [Fact]
    public void TryReadSize_BmpCoreHeaderReadsUnsignedDimensions()
    {
        var bmp = new byte[22];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(14), 12);
        BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(18), 100);
        BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(20), 50);

        AssertSize(bmp, 100, 50);
    }

    [Fact]
    public void TryReadSize_JpegSkipsApp0AndReadsSof0()
    {
        var jpeg = BuildJpeg(JpegSegment(0xE0, 4, 0x11, 0x22), JpegSegment(0xC0, 8, 8, 0, 50, 0, 80, 1));

        AssertSize(jpeg, 80, 50);
    }

    [Fact]
    public void TryReadSize_JpegSkipsLongApp1PayloadAndFillBytes()
    {
        var app1 = JpegSegment(0xE1, 300, new byte[298]);
        var sof = JpegSegment(0xC0, 8, 8, 0, 2, 0, 3, 1);
        var jpeg = BuildJpeg(app1, [0xFF, .. sof]);

        AssertSize(jpeg, 3, 2);
    }

    [Fact]
    public void TryReadSize_JpegFindsSofBeyondOneMebibyteAndPreflightRejectsTruncatedPrefix()
    {
        var app1 = JpegSegment(0xE1, ushort.MaxValue, new byte[ushort.MaxValue - 2]);
        var sof = JpegSegment(0xC0, 8, 8, 0, 2, 0, 3, 1);
        var jpeg = BuildJpeg(Enumerable.Repeat(app1, 24).Append(sof).ToArray());
        var prefix = jpeg.AsSpan(0, 1024 * 1024);

        Assert.True(jpeg.Length > 1_500_000);
        AssertSize(jpeg, 3, 2);
        Assert.False(ImageHeader.TryReadSize(prefix, out _, out _));
        Assert.Equal(ImageSizeProblem.Unreadable, ImageImportPolicy.Preflight(prefix));
    }

    [Fact]
    public void TryReadSize_JpegAcceptsProgressiveSof()
    {
        var jpeg = BuildJpeg(JpegSegment(0xC2, 8, 8, 0, 12, 0, 34, 1));

        AssertSize(jpeg, 34, 12);
    }

    [Theory]
    [InlineData(0xC4)]
    [InlineData(0xC8)]
    [InlineData(0xCC)]
    public void TryReadSize_JpegNonSofMarkersDoNotCountAsSof(byte marker)
    {
        var jpeg = BuildJpeg(JpegSegment(marker, 8, 8, 0, 12, 0, 34, 1), JpegSegment(0xDA, 2));

        Assert.False(ImageHeader.TryReadSize(jpeg, out _, out _));
    }

    [Fact]
    public void TryReadSize_JpegWithoutSofBeforeScanReturnsFalse()
    {
        var jpeg = BuildJpeg(JpegSegment(0xE0, 4, 0, 0), JpegSegment(0xDA, 2));

        Assert.False(ImageHeader.TryReadSize(jpeg, out _, out _));
    }

    [Fact]
    public void TryReadSize_RealOnePixelPngAndGifSamples()
    {
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
        var gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");

        AssertSize(png, 1, 1);
        AssertSize(gif, 1, 1);
    }

    [Fact]
    public void TryReadSize_SeededRandomAndMutatedInputsNeverThrow()
    {
        const int seed = 0x32;
        var random = new Random(seed);
        var samples = new[]
        {
            BuildPng(1, 1),
            BuildGif("GIF87a", 1, 1),
            BuildJpeg(JpegSegment(0xC0, 8, 8, 0, 1, 0, 1, 1))
        };

        for (var i = 0; i < 1_000; i++)
        {
            var bytes = new byte[random.Next(0, 512)];
            random.NextBytes(bytes);
            try
            {
                _ = ImageHeader.TryReadSize(bytes, out _, out _);
            }
            catch (Exception exception)
            {
                throw new Xunit.Sdk.XunitException($"seed={seed}; random sample={i}: {exception}");
            }
        }

        for (var i = 0; i < 1_000; i++)
        {
            var bytes = (byte[])samples[i % samples.Length].Clone();
            for (var mutation = 0; mutation < 1 + i % 8; mutation++)
                bytes[random.Next(bytes.Length)] ^= (byte)random.Next(1, 256);
            try
            {
                _ = ImageHeader.TryReadSize(bytes, out _, out _);
            }
            catch (Exception exception)
            {
                throw new Xunit.Sdk.XunitException($"seed={seed}; mutated sample={i}: {exception}");
            }
        }
    }

    private static void AssertSize(byte[] bytes, int expectedWidth, int expectedHeight)
    {
        Assert.True(ImageHeader.TryReadSize(bytes, out var width, out var height));
        Assert.Equal(expectedWidth, width);
        Assert.Equal(expectedHeight, height);
    }

    private static byte[] BuildPng(int width, int height)
    {
        var png = new byte[24];
        PngSignature.CopyTo(png, 0);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(8), 13);
        Encoding.ASCII.GetBytes("IHDR").CopyTo(png, 12);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(20), (uint)height);
        return png;
    }

    private static byte[] BuildGif(string version, int width, int height)
    {
        var gif = new byte[10];
        Encoding.ASCII.GetBytes(version).CopyTo(gif, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(gif.AsSpan(6), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(gif.AsSpan(8), (ushort)height);
        return gif;
    }

    private static byte[] BuildJpeg(params byte[][] segments)
    {
        using var stream = new MemoryStream();
        stream.Write([0xFF, 0xD8]);
        foreach (var segment in segments)
        {
            stream.Write([0xFF]);
            stream.Write(segment);
        }

        return stream.ToArray();
    }

    private static byte[] JpegSegment(byte marker, ushort length, params byte[] payload)
    {
        var segment = new byte[3 + payload.Length];
        segment[0] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(1), length);
        payload.CopyTo(segment, 3);
        return segment;
    }
}
