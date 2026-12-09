using GP32.Link.Core.Fxe;
using Xunit;

namespace GP32.Link.Tests;

public sealed class FxeDecryptHardeningTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(1123)]
    public void Decrypt_SignedFileShorterThanHeader_ThrowsTooShort(int length)
    {
        var data = new byte[length];
        "fxe "u8.CopyTo(data);

        var exception = Assert.Throws<FxeException>(() => FxeDecrypt.Decrypt(data, out _));

        Assert.Equal(FxeProblem.TooShort, exception.Problem);
    }

    [Fact]
    public void Decrypt_ZeroKeySizeWithPayload_ThrowsInvalidSizes()
    {
        var data = FxeFixture.Build(key: [0x5A], payload: [1]);
        WriteInt32(data, FxeLayout.KeySizePos, 0);

        AssertProblem(data, FxeProblem.InvalidSizes);
    }

    [Fact]
    public void Decrypt_NegativeKeySize_ThrowsInvalidSizes()
    {
        var data = FxeFixture.Build(payload: [1]);
        WriteInt32(data, FxeLayout.KeySizePos, -1);

        AssertProblem(data, FxeProblem.InvalidSizes);
    }

    [Fact]
    public void Decrypt_NegativePayloadSize_ThrowsInvalidSizes()
    {
        var data = FxeFixture.Build(payload: []);
        WriteInt32(data, FxeLayout.PayloadSizePos, -1);

        AssertProblem(data, FxeProblem.InvalidSizes);
    }

    [Fact]
    public void Decrypt_PayloadLargerThanFile_ThrowsInvalidSizes()
    {
        var data = FxeFixture.Build(payload: [1]);
        WriteInt32(data, FxeLayout.PayloadSizePos, 100);

        AssertProblem(data, FxeProblem.InvalidSizes);
    }

    [Fact]
    public void Decrypt_KeySizeIntMaxValue_ThrowsInvalidSizes()
    {
        var data = FxeFixture.Build(payload: []);
        WriteInt32(data, FxeLayout.KeySizePos, int.MaxValue);

        AssertProblem(data, FxeProblem.InvalidSizes);
    }

    [Fact]
    public void Decrypt_DoesNotModifyTheInput()
    {
        var data = FxeFixture.Build(payload: [0xAA, 0xBB], key: [0x12, 0x34]);
        var original = (byte[])data.Clone();

        var result = FxeDecrypt.Decrypt(data, out var size);

        Assert.Equal(original, data);
        Assert.Equal(2, size);
        Assert.Equal(new byte[] { 0xAA, 0xBB }, result);
    }

    [Theory]
    [MemberData(nameof(RoundTrips))]
    public void Decrypt_FxeFixtureRoundTrips(byte[] payload, byte[] key)
    {
        var data = FxeFixture.Build(payload: payload, key: key);

        var result = FxeDecrypt.Decrypt(data, out var size);

        Assert.Equal(payload.Length, size);
        Assert.Equal(payload, result);
    }

    public static TheoryData<byte[], byte[]> RoundTrips => new()
    {
        { FxeFixture.Crunched(), [0, 0, 0, 0] },
        { FxeFixture.Crunched("FXP2"), [0x12, 0x34, 0x56] },
        { FxeFixture.Plain(), [0x5A] },
        { FxeFixture.Plain(), [0, 0, 0, 0] },
    };

    [Fact]
    public void Decrypt_IgnoresTrailingBytes()
    {
        var built = FxeFixture.Build(payload: [4, 5, 6], key: [0x27]);
        var data = new byte[built.Length + 3];
        built.CopyTo(data, 0);
        data[^3..].AsSpan().Fill(0x99);

        var result = FxeDecrypt.Decrypt(data, out var size);

        Assert.Equal(3, size);
        Assert.Equal(new byte[] { 4, 5, 6 }, result);
    }

    [Fact]
    public void Decrypt_ZeroLengthPayload_ReturnsEmptyArray()
    {
        var data = FxeFixture.Build(payload: [], key: [0x5A]);

        var result = FxeDecrypt.Decrypt(data, out var size);

        Assert.Equal(0, size);
        Assert.Empty(result);
    }

    [Fact]
    public void Decrypt_NonFxe_ReturnsSameArray()
    {
        var data = new byte[] { 1, 2, 3, 4 };

        var result = FxeDecrypt.Decrypt(data, out var size);

        Assert.Same(data, result);
        Assert.Equal(data.Length, size);
    }

    [Fact]
    public void CheckSizes_EnforcesMaxFileSizeWithoutAllocatingIt()
    {
        var header = FxeHeader.Parse(FxeFixture.Build(payload: [1], key: [0x5A]));

        Assert.Equal(FxeProblem.None, header.CheckSizes(FxeLayout.MaxFileSize));
        Assert.Equal(FxeProblem.InvalidSizes, header.CheckSizes(FxeLayout.MaxFileSize + 1));
    }

    private static void AssertProblem(byte[] data, FxeProblem expected)
    {
        var exception = Assert.Throws<FxeException>(() => FxeDecrypt.Decrypt(data, out _));
        Assert.Equal(expected, exception.Problem);
    }

    private static void WriteInt32(byte[] data, int offset, int value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset, sizeof(int)), value);
}
