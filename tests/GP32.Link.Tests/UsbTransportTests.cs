using GP32.Link.Core.Protocol;
using Xunit;

namespace GP32.Link.Tests;

public class UsbTransportTests
{
    [Fact]
    public void Timeouts_DefaultToThirtySecondsAndRejectZeroOrNegativeValues()
    {
        using var transport = new UsbTransport();

        Assert.Equal(UsbTransport.DefaultTimeoutMs, transport.ReadTimeoutMs);
        Assert.Equal(UsbTransport.DefaultTimeoutMs, transport.WriteTimeoutMs);

        Assert.Throws<ArgumentOutOfRangeException>(() => transport.ReadTimeoutMs = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => transport.WriteTimeoutMs = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => transport.ReadTimeoutMs = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => transport.WriteTimeoutMs = -1);
    }

    [Fact]
    public void DisconnectAndDispose_AreIdempotent()
    {
        var transport = new UsbTransport();

        transport.Disconnect();
        transport.Disconnect();
        transport.Dispose();
        transport.Dispose();
    }

    [Fact]
    public void OperationsAfterDispose_ThrowObjectDisposedExceptionBeforeNativeCalls()
    {
        var transport = new UsbTransport();
        transport.Dispose();

        Assert.Throws<ObjectDisposedException>(() => transport.Connect());
        Assert.Throws<ObjectDisposedException>(() => transport.Read());
        Assert.Throws<ObjectDisposedException>(() => transport.Write(new byte[Gp32UsbIdentity.PacketSize]));
    }

    [Fact]
    public void ReadAndWriteBeforeConnect_ThrowInvalidOperationException()
    {
        using var transport = new UsbTransport();

        Assert.Throws<InvalidOperationException>(() => transport.Read());
        Assert.Throws<InvalidOperationException>(() => transport.Write(new byte[Gp32UsbIdentity.PacketSize]));
    }

    [Fact]
    public void Write_RejectsPacketsLargerThanOneProtocolPacketBeforeConnectionCheck()
    {
        using var transport = new UsbTransport();

        Assert.Throws<ArgumentException>(() => transport.Write(new byte[Gp32UsbIdentity.PacketSize + 1]));
    }

    [Fact]
    public void SendPath_ValidatesLongPathBeforeConnectionCheck()
    {
        using var transport = new UsbTransport();

        Assert.Throws<ArgumentException>(() => transport.SendPath(new string('A', 300)));
    }

    [Theory]
    [InlineData(300, false)]
    [InlineData(1, true)]
    public void SendCommandWithPath_ValidatesPathBeforeAnyWrite(int length, bool nonAscii)
    {
        using var transport = new UsbTransport();
        string path = new string(nonAscii ? 'é' : 'A', length);

        Assert.Throws<ArgumentException>(() => transport.SendCommandWithPath(Gp32Command.DirList, path));
    }

    [Fact]
    public void EchoToConsole_DefaultsToFalse()
    {
        using var transport = new UsbTransport();

        Assert.False(transport.EchoToConsole);
    }

    [Fact]
    public void FormatPacket_RedactedOutputOmitsPacketBytes()
    {
        var packet = Enumerable.Repeat((byte)0xA5, Gp32UsbIdentity.PacketSize).ToArray();

        string redacted = UsbTransport.FormatPacket(packet, redacted: true);
        string visible = UsbTransport.FormatPacket(packet, redacted: false);

        Assert.Contains("redacted, 256 bytes", redacted);
        Assert.DoesNotContain("A5", redacted);
        Assert.Contains("A5", visible);
    }

    [Fact]
    public void RedactReplies_NestsAndEachScopeDecrementsOnlyOnce()
    {
        using var transport = new UsbTransport();
        var outer = transport.RedactReplies();
        Assert.Equal(1, transport.ReplyRedactionDepth);

        var inner = transport.RedactReplies();
        Assert.Equal(2, transport.ReplyRedactionDepth);

        outer.Dispose();
        outer.Dispose();
        Assert.Equal(1, transport.ReplyRedactionDepth);

        inner.Dispose();
        Assert.Equal(0, transport.ReplyRedactionDepth);
    }

    [Fact]
    public void RedactReplies_ScopeIsReleasedWhenExceptionEscapesUsing()
    {
        using var transport = new UsbTransport();

        Action readWithScope = () =>
        {
            using (transport.RedactReplies())
            {
                Assert.Equal(1, transport.ReplyRedactionDepth);
                throw new InvalidOperationException("test");
            }
        };

        Assert.Throws<InvalidOperationException>(readWithScope);

        Assert.Equal(0, transport.ReplyRedactionDepth);
    }

    [Fact]
    public void Diagnostics_AreBoundedAndSinceUsesTotalCountCursor()
    {
        using var transport = new UsbTransport();
        int capacity = DiagLogBuffer.DiagLogCapacity;

        for (int i = 0; i < capacity + 2; i++)
            transport.LogDiagnostic($"line {i}");

        Assert.Equal(capacity, transport.DiagLog.Count);
        Assert.Equal(capacity + 2L, transport.DiagCount);
        Assert.Equal("[2 righe precedenti scartate]", transport.DiagSince(0)[0]);
        Assert.Equal($"line {capacity + 1}", transport.DiagLog[^1]);
        Assert.Equal(new[] { $"line {capacity}", $"line {capacity + 1}" }, transport.DiagSince(capacity));
        Assert.Empty(transport.DiagSince(transport.DiagCount));
    }
}
