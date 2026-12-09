using System.Buffers.Binary;
using GP32.Link.Core;
using GP32.Link.Core.Fxe;
using Xunit;

namespace GP32.Link.Tests;

public sealed class ImageImportPolicyTests
{
    [Theory]
    [InlineData(8192, 8192, ImageSizeProblem.TooManyPixels)]
    [InlineData(4000, 4000, ImageSizeProblem.None)]
    [InlineData(8192, 1953, ImageSizeProblem.None)]
    [InlineData(8192, 1954, ImageSizeProblem.TooManyPixels)]
    [InlineData(8193, 1, ImageSizeProblem.SideTooLarge)]
    [InlineData(int.MaxValue, int.MaxValue, ImageSizeProblem.SideTooLarge)]
    [InlineData(0, 5, ImageSizeProblem.Empty)]
    [InlineData(-1, 5, ImageSizeProblem.Empty)]
    public void Check_EnforcesDimensionAndPixelLimits(int width, int height, ImageSizeProblem expected)
    {
        Assert.Equal(expected, ImageImportPolicy.Check(width, height));
    }

    [Fact]
    public void FileAndPixelLimits_AreBounded()
    {
        Assert.Equal(20L * ByteUnits.MiB, ImageImportPolicy.MaxFileBytes);
        Assert.True(ImageImportPolicy.MaxPixels * 4 <= 64 * ByteUnits.MiB);
        Assert.Equal(20, ImageImportPolicy.MaxFileMegabytes);
        Assert.Equal(16, ImageImportPolicy.MaxMegapixels);
    }

    [Fact]
    public void Preflight_FailsClosedForUnreadableAndUnrecognisedImageData()
    {
        var realPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
        byte[] truncatedPng = [137, 80, 78, 71, 13, 10, 26, 10];

        Assert.Equal(ImageSizeProblem.None, ImageImportPolicy.Preflight(realPng));
        Assert.Equal(ImageSizeProblem.Unreadable, ImageImportPolicy.Preflight(truncatedPng));
        Assert.Equal(ImageSizeProblem.Unreadable, ImageImportPolicy.Preflight([1, 2, 3, 4]));
        Assert.Equal(ImageSizeProblem.Unreadable, ImageImportPolicy.Preflight([]));
        Assert.Equal(ImageSizeProblem.SideTooLarge, ImageImportPolicy.Preflight(BuildPngHeader(30_000, 40_000)));
    }

    private static byte[] BuildPngHeader(uint width, uint height)
    {
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82, 0, 0, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), width);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(20), height);
        return png;
    }
}
