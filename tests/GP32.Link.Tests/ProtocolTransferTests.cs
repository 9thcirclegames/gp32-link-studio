using GP32.Link.Core.Fxe;
using GP32.Link.Core.Protocol;
using Xunit;

namespace GP32.Link.Tests;

public sealed class ProtocolTransferTests
{
    [Fact]
    public async Task GetFile_Transfers300BytesInPacketsAndEndsTransaction()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.UInt32(300));
        fake.Reply(FakeTransport.UInt32(300));
        fake.Reply(Enumerable.Repeat((byte)0x11, Gp32UsbIdentity.PacketSize).ToArray());
        fake.Reply(Enumerable.Repeat((byte)0x22, Gp32UsbIdentity.PacketSize).ToArray());
        using var output = new MemoryStream();

        await new Gp32Protocol(fake).GetFileAsync("X.BIN", output);

        Assert.Equal(300, output.Length);
        Assert.All(output.ToArray()[..256], value => Assert.Equal(0x11, value));
        Assert.All(output.ToArray()[256..], value => Assert.Equal(0x22, value));
        Assert.Equal(new byte[]
        {
            (byte)Gp32Command.GetFile,
            9,
            (byte)Gp32Command.GetSegment,
            (byte)Gp32Command.GetData,
            (byte)Gp32Command.Ack,
            (byte)Gp32Command.GetEnd,
        }, fake.Writes.Select(packet => packet[0]));
        Assert.Equal(0, fake.RemainingReads);
    }

    [Fact]
    public async Task GetFile_HandlesMultipleSegmentsWithAcksBetweenDataPackets()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.UInt32(500));
        fake.Reply(FakeTransport.UInt32(300));
        fake.Reply(FakeTransport.Packet());
        fake.Reply(FakeTransport.Packet());
        fake.Reply(FakeTransport.UInt32(200));
        fake.Reply(FakeTransport.Packet());
        using var output = new MemoryStream();

        await new Gp32Protocol(fake).GetFileAsync("X.BIN", output);

        Assert.Equal(500, output.Length);
        Assert.Equal(2, fake.Writes.Count(packet => packet[0] == (byte)Gp32Command.GetSegment));
        Assert.Equal(2, fake.Writes.Count(packet => packet[0] == (byte)Gp32Command.Ack));
        Assert.Equal((byte)Gp32Command.GetEnd, fake.Writes[^1][0]);
    }

    [Fact]
    public async Task GetFile_RefusedSizeIsMissingAndLeavesProtocolHealthy()
    {
        var fake = new FakeTransport();
        fake.Reply((byte)Gp32Command.Refused);
        fake.Reply(FakeTransport.Info());
        var protocol = new Gp32Protocol(fake);

        await Assert.ThrowsAsync<FileNotFoundException>(() => protocol.GetFileAsync("MISSING", new MemoryStream()));
        Assert.False(protocol.IsFaulted);
        Assert.Equal(new SmcInfo(2_000, 1_000, 1_000), protocol.GetInfo());
    }

    [Fact]
    public async Task GetFile_ZeroSegmentFailsAndFaultsInsteadOfLooping()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.UInt32(100));
        fake.Reply(FakeTransport.UInt32(0));
        var protocol = new Gp32Protocol(fake);

        await Assert.ThrowsAsync<Gp32ProtocolException>(() => protocol.GetFileAsync("X", new MemoryStream()));

        Assert.True(protocol.IsFaulted);
        Assert.Equal(0, fake.RemainingReads);
        Assert.DoesNotContain(fake.Writes, packet => packet[0] == (byte)Gp32Command.GetData);
    }

    [Fact]
    public async Task GetFile_SegmentLargerThanRemainingNeverWritesExcessBytes()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.UInt32(10));
        fake.Reply(FakeTransport.UInt32(11));
        var protocol = new Gp32Protocol(fake);
        using var output = new MemoryStream();

        await Assert.ThrowsAsync<Gp32ProtocolException>(() => protocol.GetFileAsync("X", output));

        Assert.Empty(output.ToArray());
        Assert.True(protocol.IsFaulted);
        Assert.DoesNotContain(fake.Writes, packet => packet[0] == (byte)Gp32Command.GetData);
    }

    [Fact]
    public async Task GetFile_TooLargeSizeFaults()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.UInt32(101));
        var protocol = new Gp32Protocol(fake);

        await Assert.ThrowsAsync<Gp32ProtocolException>(() => protocol.GetFileAsync("X", new MemoryStream(), maxSize: 100));

        Assert.True(protocol.IsFaulted);
    }

    [Fact]
    public async Task GetFile_EmptyFileSendsOnlyEndAfterSizeReply()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.UInt32(0));

        await new Gp32Protocol(fake).GetFileAsync("EMPTY", new MemoryStream());

        Assert.Equal((byte)Gp32Command.GetEnd, fake.Writes[^1][0]);
        Assert.DoesNotContain(fake.Writes, packet => packet[0] is (byte)Gp32Command.GetSegment or (byte)Gp32Command.GetData);
    }

    [Fact]
    public async Task GetFile_CancellationBeforeStartDoesNoIo()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var fake = new FakeTransport();
        var protocol = new Gp32Protocol(fake);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => protocol.GetFileAsync("X", new MemoryStream(), ct: cancellation.Token));

        Assert.Empty(fake.Writes);
        Assert.False(protocol.IsFaulted);
    }

    [Fact]
    public async Task GetFile_CancellationDuringDestinationWriteFaultsProtocol()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.UInt32(1));
        fake.Reply(FakeTransport.UInt32(1));
        fake.Reply(FakeTransport.Packet());
        using var cancellation = new CancellationTokenSource();
        var protocol = new Gp32Protocol(fake);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            protocol.GetFileAsync("X", new CancelOnWriteStream(cancellation), ct: cancellation.Token));

        Assert.True(protocol.IsFaulted);
        var writesBefore = fake.Writes.Count;
        Assert.Throws<Gp32LinkFaultedException>(() => protocol.GetInfo());
        Assert.Equal(writesBefore, fake.Writes.Count);
    }

    [Fact]
    public async Task GetFile_DestinationIOExceptionFaultsProtocol()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.UInt32(1));
        fake.Reply(FakeTransport.UInt32(1));
        fake.Reply(FakeTransport.Packet());
        var protocol = new Gp32Protocol(fake);

        await Assert.ThrowsAsync<IOException>(() => protocol.GetFileAsync("X", new ThrowOnWriteStream()));

        Assert.True(protocol.IsFaulted);
    }

    [Fact]
    public async Task PutData_UsesExact300BytePacketOrder()
    {
        var fake = UploadReplies();
        var data = Enumerable.Range(0, 300).Select(value => (byte)value).ToArray();

        await new Gp32Protocol(fake).PutDataAsync(data, "GAME", "TEST.BIN");

        Assert.Equal(9, fake.Writes.Count);
        Assert.Equal((byte)Gp32Command.GetSmcInfo, fake.Writes[0][0]);
        Assert.Equal((byte)Gp32Command.PutInit, fake.Writes[1][0]);
        Assert.Equal("gp:\\GAME\\", System.Text.Encoding.ASCII.GetString(fake.Writes[2], 1, fake.Writes[2][0]));
        Assert.Equal("TEST.BIN", System.Text.Encoding.ASCII.GetString(fake.Writes[3], 1, fake.Writes[3][0]));
        Assert.Equal(300u, Gp32Packet.ReadUInt32(fake.Writes[4], 0));
        Assert.Equal(300u, Gp32Packet.ReadUInt32(fake.Writes[5], 0));
        Assert.Equal(data[..256], fake.Writes[6]);
        Assert.Equal(data[256..], fake.Writes[7][..44]);
        Assert.All(fake.Writes[7][44..], value => Assert.Equal(0, value));
        Assert.All(fake.Writes[8], value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task PutData_SplitsAtUploadBlockSizePlusOne()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Info(uint.MaxValue));
        fake.Reply((byte)Gp32Command.PutDirAck);
        fake.Reply((byte)Gp32Command.PutNameAck);
        fake.Reply((byte)Gp32Command.PutSizeAck);
        fake.Reply((byte)Gp32Command.PutBlockAck);
        fake.Reply((byte)Gp32Command.PutSizeAck);
        fake.Reply((byte)Gp32Command.PutBlockAck);
        fake.Reply((byte)Gp32Command.PutSizeAck);
        fake.Reply((byte)Gp32Command.PutEnd);

        await new Gp32Protocol(fake).PutDataAsync(new byte[Gp32Limits.UploadBlockSize + 1], "GAME", "BIG.BIN");

        Assert.Equal(Gp32UsbIdentity.PacketSize, fake.Writes[5].Length);
        Assert.Equal((uint)Gp32Limits.UploadBlockSize, Gp32Packet.ReadUInt32(fake.Writes[5], 0));
        var secondBlockIndex = 5 + Gp32Limits.UploadBlockSize / Gp32UsbIdentity.PacketSize + 1;
        Assert.Equal(1u, Gp32Packet.ReadUInt32(fake.Writes[secondBlockIndex], 0));
    }

    [Fact]
    public async Task PutData_InsufficientSpaceThrowsWithoutFault()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Info(0));
        fake.Reply(FakeTransport.Info(0));
        var protocol = new Gp32Protocol(fake);

        await Assert.ThrowsAsync<IOException>(() => protocol.PutDataAsync([1], "GAME", "A.BIN"));

        Assert.False(protocol.IsFaulted);
        Assert.Single(fake.Writes);
        await Assert.ThrowsAsync<IOException>(() => protocol.PutDataAsync([1], "GAME", "A.BIN"));
        Assert.Equal(2, fake.Writes.Count);
    }

    [Fact]
    public async Task PutData_WrongNameAckFaults()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Info());
        fake.Reply((byte)Gp32Command.PutDirAck);
        fake.Reply((byte)Gp32Command.Refused);
        var protocol = new Gp32Protocol(fake);

        await Assert.ThrowsAsync<Gp32ProtocolException>(() => protocol.PutDataAsync([1], "GAME", "A.BIN"));

        Assert.True(protocol.IsFaulted);
    }

    [Fact]
    public async Task PutData_ValidatesNameAndPathBeforeWriting()
    {
        var fake = new FakeTransport();
        var protocol = new Gp32Protocol(fake);

        await Assert.ThrowsAsync<ArgumentException>(() => protocol.PutDataAsync([1], "GAME", "toolongname.txt"));
        await Assert.ThrowsAsync<ArgumentException>(() => protocol.PutDataAsync([1], new string('A', 252), "A.BIN"));

        Assert.Empty(fake.Writes);
    }

    [Theory]
    [InlineData("mkdir")]
    [InlineData("rmdir")]
    public void DirectoryCommands_AckAndCleanlyRefuse(string command)
    {
        var accepted = new FakeTransport();
        accepted.Reply(command == "mkdir" ? (byte)Gp32Command.MkDirAck : (byte)Gp32Command.RmDirAck);
        var acceptedProtocol = new Gp32Protocol(accepted);
        if (command == "mkdir") acceptedProtocol.MkDir("GAME"); else acceptedProtocol.RmDir("GAME");
        Assert.False(acceptedProtocol.IsFaulted);

        var refused = new FakeTransport();
        refused.Reply((byte)Gp32Command.Refused);
        var refusedProtocol = new Gp32Protocol(refused);
        var exception = Assert.Throws<Gp32ProtocolException>(() =>
        {
            if (command == "mkdir") refusedProtocol.MkDir("GAME"); else refusedProtocol.RmDir("GAME");
        });
        Assert.Equal((byte)Gp32Command.Refused, exception.Reply);
        Assert.False(refusedProtocol.IsFaulted);
    }

    [Fact]
    public void DirectoryCommand_UnexpectedReplyFaults()
    {
        var fake = new FakeTransport();
        fake.Reply((byte)Gp32Command.DirEnd);
        var protocol = new Gp32Protocol(fake);

        Assert.Throws<Gp32ProtocolException>(() => protocol.MkDir("GAME"));

        Assert.True(protocol.IsFaulted);
    }

    [Fact]
    public void RmFile_AckAndRefusalAreCleanAndMissingOrDirectoryKeepExistingSemantics()
    {
        var accepted = RmFake((byte)Gp32Command.RmFileAck, Gp32Layout.FileKind);
        var acceptedProtocol = new Gp32Protocol(accepted);
        acceptedProtocol.RmFile(@"gp:\GAME.FXE");
        Assert.False(acceptedProtocol.IsFaulted);

        var refused = RmFake((byte)Gp32Command.Refused, Gp32Layout.FileKind);
        var refusedProtocol = new Gp32Protocol(refused);
        var refusal = Assert.Throws<Gp32ProtocolException>(() => refusedProtocol.RmFile(@"gp:\GAME.FXE"));
        Assert.Equal((byte)Gp32Command.Refused, refusal.Reply);
        Assert.False(refusedProtocol.IsFaulted);

        var missing = new FakeTransport();
        missing.Reply((byte)Gp32Command.DirEnd);
        Assert.Throws<FileNotFoundException>(() => new Gp32Protocol(missing).RmFile(@"gp:\MISSING.FXE"));

        var directory = new FakeTransport();
        directory.Reply(FakeTransport.Entry(Gp32Layout.DirectoryKind, "GAME"));
        directory.Reply((byte)Gp32Command.DirEnd);
        Assert.Throws<InvalidOperationException>(() => new Gp32Protocol(directory).RmFile(@"gp:\GAME"));
    }

    [Theory]
    [InlineData((byte)Gp32Command.Refused)]
    [InlineData((byte)Gp32Command.BadPath)]
    public void RunData_RefusalIsClean(byte refusal)
    {
        var fake = new FakeTransport();
        fake.Reply(refusal);
        var protocol = new Gp32Protocol(fake);

        var exception = Assert.Throws<Gp32ProtocolException>(() => protocol.RunData([1, 2, 3]));

        Assert.Equal(refusal, exception.Reply);
        Assert.False(protocol.IsFaulted);
        Assert.Equal(2, fake.Writes.Count);
    }

    [Fact]
    public void RunData_SendsHeaderAndPayloadPackets()
    {
        var fake = new FakeTransport();
        fake.Reply((byte)0x42); // Success opcode is undocumented and remains unverified.
        var data = Enumerable.Range(0, 300).Select(value => (byte)value).ToArray();

        new Gp32Protocol(fake).RunData(data);

        Assert.Equal(4, fake.Writes.Count);
        Assert.Equal((byte)Gp32Command.RunExe, fake.Writes[0][0]);
        Assert.Equal(300u, Gp32Packet.ReadUInt32(fake.Writes[1], Gp32Layout.RunSizeOffset));
        Assert.Equal(Gp32Layout.RunDummyPathLength, fake.Writes[1][Gp32Layout.RunDummyPathLengthOffset]);
        Assert.Equal("gp:/", System.Text.Encoding.ASCII.GetString(fake.Writes[1], Gp32Layout.RunDummyPathOffset, Gp32Layout.RunDummyPathLength));
        Assert.Equal(data[..256], fake.Writes[2]);
        Assert.Equal(data[256..], fake.Writes[3][..44]);
        Assert.All(fake.Writes[3][44..], value => Assert.Equal(0, value));
    }

    [Fact]
    public void RunData_RejectsEmptyPayloadBeforeIo()
    {
        var fake = new FakeTransport();
        var protocol = new Gp32Protocol(fake);

        Assert.Throws<ArgumentException>(() => protocol.RunData([]));

        Assert.Empty(fake.Writes);
        Assert.False(protocol.IsFaulted);
    }

    [Fact]
    public void RunFileBytes_DecryptsFxeAndPassesPlainBytesThrough()
    {
        var payload = new byte[] { 0xAA, 0xBB, 0xCC, 0xDD };
        var key = new byte[] { 0x11, 0x22 };
        var file = BuildFxe(payload, key);
        var fxeTransport = new FakeTransport();
        fxeTransport.Reply((byte)0x00);
        new Gp32Protocol(fxeTransport).RunFileBytes(file);
        Assert.Equal(payload, fxeTransport.Writes[2][..payload.Length]);

        var plain = new byte[] { 1, 2, 3, 4 };
        var plainTransport = new FakeTransport();
        plainTransport.Reply((byte)0x00);
        new Gp32Protocol(plainTransport).RunFileBytes(plain);
        Assert.Equal(plain, plainTransport.Writes[2][..plain.Length]);
    }

    [Fact]
    public void RunFileBytes_RejectsPayloadAboveExecutableLimitBeforeIo()
    {
        var fake = new FakeTransport();
        var data = new byte[checked((int)Gp32Limits.MaxExecutableSize + 1)];

        Assert.Throws<InvalidDataException>(() => new Gp32Protocol(fake).RunFileBytes(data));

        Assert.Empty(fake.Writes);
    }

    [Fact]
    public void RunFileBytes_AcceptsPayloadExactlyAtExecutableLimit()
    {
        var fake = new FakeTransport();
        fake.Reply((byte)0x00);
        var data = new byte[checked((int)Gp32Limits.MaxExecutableSize)];

        new Gp32Protocol(fake).RunFileBytes(data);

        var writes = fake.Writes;
        Assert.Equal((byte)Gp32Command.RunExe, writes[0][0]);
        Assert.Equal(Gp32Limits.MaxExecutableSize, Gp32Packet.ReadUInt32(writes[1], Gp32Layout.RunSizeOffset));
        Assert.Equal(2 + Gp32Limits.MaxExecutableSize / Gp32UsbIdentity.PacketSize, writes.Count);
    }

    [Fact]
    public void RunFile_RejectsGpPathAndHandlesLocalFiles()
    {
        var fake = new FakeTransport();
        var protocol = new Gp32Protocol(fake);
        Assert.Throws<ArgumentException>(() => protocol.RunFile("GP:\\X.FXE"));
        Assert.Empty(fake.Writes);

        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert.Throws<FileNotFoundException>(() => protocol.RunFile(missing));
        Assert.Empty(fake.Writes);

        var local = Path.GetTempFileName();
        try
        {
            var bytes = new byte[] { 7, 8, 9 };
            File.WriteAllBytes(local, bytes);
            fake.Reply((byte)0x00);
            protocol.RunFile(local);
            Assert.Equal(bytes, fake.Writes[2][..bytes.Length]);
        }
        finally
        {
            File.Delete(local);
        }
    }

    [Fact]
    public void RunFile_RejectsOversizedLocalFileBeforeReadingOrWriting()
    {
        var fake = new FakeTransport();
        var local = Path.GetTempFileName();
        try
        {
            using (var stream = new FileStream(local, FileMode.Create, FileAccess.Write))
                stream.SetLength(Gp32Limits.MaxExecutableSize + 1);

            Assert.Throws<IOException>(() => new Gp32Protocol(fake).RunFile(local));

            Assert.Empty(fake.Writes);
        }
        finally
        {
            File.Delete(local);
        }
    }

    [Fact]
    public async Task PutFile_RejectsOversizedLocalFileBeforeReadingOrWriting()
    {
        var fake = new FakeTransport();
        var local = Path.GetTempFileName();
        try
        {
            using (var stream = new FileStream(local, FileMode.Create, FileAccess.Write))
                stream.SetLength(Gp32Limits.MaxFileSize + 1);

            await Assert.ThrowsAsync<IOException>(() => new Gp32Protocol(fake).PutFileAsync(local, "GAME"));

            Assert.Empty(fake.Writes);
        }
        finally
        {
            File.Delete(local);
        }
    }

    [Fact]
    public void RunFileBytes_RejectsMalformedFxeBeforeIo()
    {
        var malformed = new byte[FxeLayout.HeaderSize];
        "fxe "u8.CopyTo(malformed);
        BitConverter.GetBytes(1).CopyTo(malformed, FxeLayout.PayloadSizePos);
        var original = (byte[])malformed.Clone();
        var fake = new FakeTransport();
        var protocol = new Gp32Protocol(fake);

        var exception = Assert.Throws<FxeException>(() => protocol.RunFileBytes(malformed));

        Assert.Equal(FxeProblem.InvalidSizes, exception.Problem);
        Assert.Equal(original, malformed);
        Assert.Empty(fake.Writes);
        Assert.False(protocol.IsFaulted);
    }

    [Fact]
    public void Format_RestoresTimeoutOnSuccessAndOnFailure()
    {
        var success = new FakeTransport();
        success.Reply((byte)Gp32Command.Format2);
        success.Reply((byte)Gp32Command.Format3);
        new Gp32Protocol(success).Format();
        Assert.Equal([120_000, 1_000], success.TimeoutAssignments);
        Assert.Equal(1_000, success.ReadTimeoutMs);

        var failure = new FakeTransport();
        failure.Reply((byte)Gp32Command.Refused);
        var protocol = new Gp32Protocol(failure);
        Assert.Throws<Gp32ProtocolException>(() => protocol.Format());
        Assert.Equal([120_000, 1_000], failure.TimeoutAssignments);
        Assert.Equal(1_000, failure.ReadTimeoutMs);
        Assert.True(protocol.IsFaulted);
    }

    private static FakeTransport UploadReplies()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Info());
        fake.Reply((byte)Gp32Command.PutDirAck);
        fake.Reply((byte)Gp32Command.PutNameAck);
        fake.Reply((byte)Gp32Command.PutSizeAck);
        fake.Reply((byte)Gp32Command.PutBlockAck);
        fake.Reply((byte)Gp32Command.PutSizeAck);
        fake.Reply((byte)Gp32Command.PutEnd);
        return fake;
    }

    private static FakeTransport RmFake(byte reply, byte kind)
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Entry(kind, "GAME.FXE"));
        fake.Reply((byte)Gp32Command.DirEnd);
        fake.Reply(reply);
        return fake;
    }

    private static byte[] BuildFxe(byte[] payload, byte[] key)
    {
        var file = new byte[FxeLayout.HeaderSize + key.Length + payload.Length];
        "fxe "u8.CopyTo(file);
        BitConverter.GetBytes(payload.Length).CopyTo(file, FxeLayout.PayloadSizePos);
        BitConverter.GetBytes(key.Length).CopyTo(file, FxeLayout.KeySizePos);
        for (var index = 0; index < key.Length; index++)
            file[FxeLayout.HeaderSize + index] = (byte)(key[index] ^ FxeLayout.KeyMask);
        for (var index = 0; index < payload.Length; index++)
            file[FxeLayout.HeaderSize + key.Length + index] = (byte)(payload[index] ^ key[index % key.Length]);
        return file;
    }

    private sealed class CancelOnWriteStream(CancellationTokenSource cancellation) : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private sealed class ThrowOnWriteStream : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException(new IOException("destination failed"));
    }
}
