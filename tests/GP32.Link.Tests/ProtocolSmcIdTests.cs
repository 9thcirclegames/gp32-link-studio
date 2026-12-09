using GP32.Link.Core.Protocol;
using GP32.Link.Core.Fxe;
using Xunit;

namespace GP32.Link.Tests;

public sealed class ProtocolSmcIdTests
{
    [Fact]
    public void GetSmcId_SendsOneCommandAndReturnsLowercaseHexUnderRedaction()
    {
        var fake = new FakeTransport();
        var id = FakeTransport.Packet();
        for (var index = 0; index < Gp32Layout.IdHexLength; index++)
            id[index] = (byte)(0xA0 + index);
        fake.Reply(id);

        var result = new Gp32Protocol(fake).GetSmcId();

        Assert.Equal(32, result.Length);
        Assert.Equal("a0a1a2a3a4a5a6a7a8a9aaabacadaeaf", result);
        Assert.Single(fake.Writes);
        Assert.Equal((byte)Gp32Command.GetSmcId, fake.Writes[0][0]);
        Assert.Equal(1, fake.RedactedReadCount);
        Assert.Equal(0, fake.RedactDepth);
    }

    [Fact]
    public void GetSmcId_AllZeroReplyUsesTheCapacityOnlyCacheBucket()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Packet());

        var id = new Gp32Protocol(fake).GetSmcId();

        Assert.Equal(new string('0', Gp32Layout.IdHexLength * 2), id);
        Assert.Equal(FxeHeaderCache.CardKey(null, 32_000), FxeHeaderCache.CardKey(id, 32_000));
    }

    [Fact]
    public void GetSmcId_ReleasesRedactionAndFaultsWhenReadThrows()
    {
        var fake = new FakeTransport();
        fake.ThrowOnRead(new IOException("read failed"));
        var protocol = new Gp32Protocol(fake);

        Assert.Throws<IOException>(() => protocol.GetSmcId());

        Assert.Equal(0, fake.RedactDepth);
        Assert.Equal(1, fake.RedactedReadCount);
        Assert.True(protocol.IsFaulted);
    }
}
