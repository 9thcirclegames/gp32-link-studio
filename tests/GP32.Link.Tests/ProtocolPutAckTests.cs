using GP32.Link.Core.Protocol;
using Xunit;

namespace GP32.Link.Tests;

public sealed class ProtocolPutAckTests
{
    [Theory]
    [InlineData("dir")]
    [InlineData("size")]
    [InlineData("block-start-1")]
    [InlineData("block-end-1")]
    [InlineData("block-start-2")]
    [InlineData("block-end-2")]
    [InlineData("final")]
    public async Task WrongAcknowledgementFaultsTheProtocolAndBlocksFurtherWrites(string stage)
    {
        var fake = RepliesFailingAt(stage);
        var protocol = new Gp32Protocol(fake);

        await Assert.ThrowsAsync<Gp32ProtocolException>(() =>
            protocol.PutDataAsync(new byte[Gp32Limits.UploadBlockSize + 1], "GAME", "A.BIN"));

        Assert.True(protocol.IsFaulted);
        var writeCount = fake.Writes.Count;
        Assert.Throws<Gp32LinkFaultedException>(() => protocol.GetInfo());
        Assert.Equal(writeCount, fake.Writes.Count);
    }

    [Theory]
    [InlineData(Gp32Limits.UploadBlockSize - 1, 1)]
    [InlineData(Gp32Limits.UploadBlockSize, 1)]
    [InlineData(Gp32Limits.UploadBlockSize + 1, 2)]
    public async Task UploadBlockBoundariesUseTheExpectedNumberOfBlocks(int dataSize, int expectedBlocks)
    {
        var fake = SuccessfulReplies(dataSize);

        await new Gp32Protocol(fake).PutDataAsync(new byte[dataSize], "GAME", "A.BIN");

        var sizes = fake.Writes.Skip(5)
            .Select(packet => Gp32Packet.ReadUInt32(packet, 0))
            .Where(size => size == Gp32Limits.UploadBlockSize || size == Gp32Limits.UploadBlockSize - 1 || size == 1)
            .ToArray();
        var expectedSizes = Enumerable.Range(0, expectedBlocks)
            .Select(index => (uint)Math.Min(Gp32Limits.UploadBlockSize, dataSize - index * Gp32Limits.UploadBlockSize))
            .ToArray();
        Assert.Equal(expectedSizes, sizes);
        var dataPackets = (dataSize + Gp32UsbIdentity.PacketSize - 1) / Gp32UsbIdentity.PacketSize;
        Assert.Equal(5 + dataPackets + expectedBlocks + 1, fake.Writes.Count);
    }

    private static FakeTransport RepliesFailingAt(string failedStage)
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Info(uint.MaxValue));
        Reply(fake, "dir", failedStage, Gp32Command.PutDirAck);
        Reply(fake, "name", failedStage, Gp32Command.PutNameAck);
        Reply(fake, "size", failedStage, Gp32Command.PutSizeAck);
        for (var block = 1; block <= 2; block++)
        {
            Reply(fake, $"block-start-{block}", failedStage, Gp32Command.PutBlockAck);
            Reply(fake, $"block-end-{block}", failedStage, Gp32Command.PutSizeAck);
        }
        Reply(fake, "final", failedStage, Gp32Command.PutEnd);
        return fake;
    }

    private static void Reply(FakeTransport fake, string stage, string failedStage, Gp32Command expected) =>
        fake.Reply((byte)(stage == failedStage ? Gp32Command.Refused : expected));

    private static FakeTransport SuccessfulReplies(int dataSize)
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Info(uint.MaxValue));
        fake.Reply((byte)Gp32Command.PutDirAck);
        fake.Reply((byte)Gp32Command.PutNameAck);
        fake.Reply((byte)Gp32Command.PutSizeAck);
        var blocks = (dataSize + Gp32Limits.UploadBlockSize - 1) / Gp32Limits.UploadBlockSize;
        for (var block = 0; block < blocks; block++)
        {
            fake.Reply((byte)Gp32Command.PutBlockAck);
            fake.Reply((byte)Gp32Command.PutSizeAck);
        }
        fake.Reply((byte)Gp32Command.PutEnd);
        return fake;
    }
}
