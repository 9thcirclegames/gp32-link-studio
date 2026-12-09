using GP32.Link.Core.Protocol;
using Xunit;

namespace GP32.Link.Tests;

public sealed class ProtocolReconnectTests
{
    [Theory]
    [InlineData(121)]
    [InlineData(1460)]
    [InlineData(1167)]
    [InlineData(433)]
    [InlineData(31)]
    [InlineData(22)]
    [InlineData(1117)]
    [InlineData(995)]
    [InlineData(6)]
    [InlineData(9876)]
    public void WriteFailureAfterFirstPacketFaultsSessionForEveryWin32Class(int errorCode)
    {
        var exception = UsbLinkException.FromWin32("WritePipe", errorCode);
        var transport = new FailOnSecondWriteTransport(exception);
        var protocol = new Gp32Protocol(transport);

        Assert.Same(exception, Assert.Throws<UsbLinkException>(() => protocol.ListDirectory(null)));

        Assert.Single(transport.Writes);
        Assert.Equal((byte)Gp32Command.DirList, transport.Writes[0][0]);
        Assert.True(protocol.IsFaulted);
        Assert.True(protocol.RequiresReconnect(exception));

        Assert.Throws<Gp32LinkFaultedException>(() => protocol.GetInfo());
        Assert.Single(transport.Writes);
    }

    [Fact]
    public void ShortTransferAfterFirstPacketFaultsSession()
    {
        var exception = UsbLinkException.ShortTransfer("WritePipe", 7, Gp32UsbIdentity.PacketSize);
        var transport = new FailOnSecondWriteTransport(exception);
        var protocol = new Gp32Protocol(transport);

        Assert.Same(exception, Assert.Throws<UsbLinkException>(() => protocol.ListDirectory(null)));

        Assert.Single(transport.Writes);
        Assert.True(protocol.IsFaulted);
        Assert.True(protocol.RequiresReconnect(exception));
    }

    private sealed class FailOnSecondWriteTransport(UsbLinkException exception) : IUsbTransport
    {
        private readonly List<byte[]> _writes = [];

        public bool IsConnected => true;
        public int ReadTimeoutMs { get; set; } = UsbTransport.DefaultTimeoutMs;
        public IReadOnlyList<byte[]> Writes => _writes;

        public void Write(ReadOnlySpan<byte> packet)
        {
            if (_writes.Count == 1)
                throw exception;
            _writes.Add(packet.ToArray());
        }

        public byte[] Read() => throw new InvalidOperationException("The test transport has no scripted replies.");
        public IDisposable RedactReplies() => EmptyScope.Instance;

        private sealed class EmptyScope : IDisposable
        {
            public static EmptyScope Instance { get; } = new();
            public void Dispose() { }
        }
    }
}
