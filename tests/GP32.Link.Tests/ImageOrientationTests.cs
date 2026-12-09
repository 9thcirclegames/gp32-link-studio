using GP32.Link.Core.Fxe;
using Xunit;

namespace GP32.Link.Tests;

public sealed class ImageOrientationTests
{
    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(2, 0, true)]
    [InlineData(3, 2, false)]
    [InlineData(4, 2, true)]
    [InlineData(5, 1, true)]
    [InlineData(6, 1, false)]
    [InlineData(7, 3, true)]
    [InlineData(8, 3, false)]
    [InlineData(0, 0, false)]
    [InlineData(9, 0, false)]
    [InlineData(65535, 0, false)]
    [InlineData(-1, 0, false)]
    public void FromExif_MapsExifValues(int exif, int turns, bool mirror)
    {
        Assert.Equal(new ImageOrientation(turns, mirror), ImageOrientation.FromExif(exif));
    }

    [Theory]
    [InlineData(2, new byte[] { 2, 1, 4, 3 })]
    [InlineData(3, new byte[] { 4, 3, 2, 1 })]
    [InlineData(4, new byte[] { 3, 4, 1, 2 })]
    [InlineData(5, new byte[] { 1, 3, 2, 4 })]
    [InlineData(6, new byte[] { 3, 1, 4, 2 })]
    [InlineData(7, new byte[] { 4, 2, 3, 1 })]
    [InlineData(8, new byte[] { 2, 4, 1, 3 })]
    public void ApplyToSquareBgra_TransformsTwoByTwo(int exif, byte[] expectedIds)
    {
        var input = Pixels(1, 2, 3, 4);

        var result = ImageOrientation.FromExif(exif).ApplyToSquareBgra(input, 2);

        Assert.Equal(Pixels(expectedIds), result);
    }

    [Theory]
    [InlineData(6, new byte[] { 7, 4, 1, 8, 5, 2, 9, 6, 3 })]
    [InlineData(8, new byte[] { 3, 6, 9, 2, 5, 8, 1, 4, 7 })]
    public void ApplyToSquareBgra_TransformsThreeByThree(int exif, byte[] expectedIds)
    {
        var input = Pixels(1, 2, 3, 4, 5, 6, 7, 8, 9);

        var result = ImageOrientation.FromExif(exif).ApplyToSquareBgra(input, 3);

        Assert.Equal(Pixels(expectedIds), result);
    }

    [Fact]
    public void ApplyToSquareBgra_RepeatedRotationsReturnTheIdentity()
    {
        var input = Pixels(1, 2, 3, 4);
        var rotated = input;
        for (var i = 0; i < 4; i++)
            rotated = ImageOrientation.FromExif(6).ApplyToSquareBgra(rotated, 2);

        var flipped = ImageOrientation.FromExif(3).ApplyToSquareBgra(input, 2);
        flipped = ImageOrientation.FromExif(3).ApplyToSquareBgra(flipped, 2);

        Assert.Equal(input, rotated);
        Assert.Equal(input, flipped);
    }

    [Fact]
    public void ApplyToSquareBgra_ReturnsAnIndependentArray()
    {
        var input = Pixels(1, 2, 3, 4);

        var result = ImageOrientation.FromExif(1).ApplyToSquareBgra(input, 2);

        Assert.NotSame(input, result);
        Assert.Equal(input, result);
    }

    [Fact]
    public void ApplyToSquareBgra_WrongLengthThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => ImageOrientation.FromExif(1).ApplyToSquareBgra([0], 2));
    }

    private static byte[] Pixels(params byte[] ids)
    {
        var bgra = new byte[ids.Length * 4];
        for (var i = 0; i < ids.Length; i++)
        {
            bgra[i * 4] = ids[i];
            bgra[i * 4 + 1] = (byte)(ids[i] + 10);
            bgra[i * 4 + 2] = (byte)(ids[i] + 20);
            bgra[i * 4 + 3] = (byte)(ids[i] + 30);
        }

        return bgra;
    }
}
