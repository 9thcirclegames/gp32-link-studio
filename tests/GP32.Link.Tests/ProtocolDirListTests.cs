using System.Text;
using GP32.Link.Core.Protocol;
using Xunit;

namespace GP32.Link.Tests;

public sealed class ProtocolDirListTests
{
    [Fact]
    public void ListDirectory_SendsCommandAndPathAsSeparatePackets()
    {
        var fake = new FakeTransport();
        fake.Reply((byte)Gp32Command.DirEnd);

        var listing = new Gp32Protocol(fake).ListDirectory("GAME");

        Assert.Empty(listing.Entries);
        Assert.Equal((byte)Gp32Command.DirList, fake.Writes[0][0]);
        Assert.Equal(9, fake.Writes[1][0]);
        Assert.Equal("gp:\\GAME\\", Encoding.ASCII.GetString(fake.Writes[1], 1, fake.Writes[1][0]));
        Assert.Equal(2, fake.Writes.Count);
        Assert.Equal(0, fake.RemainingReads);
    }

    [Theory]
    [InlineData((byte)Gp32Command.DirEnd)]
    [InlineData((byte)Gp32Command.Refused)]
    public void ListDirectory_AcceptsBothTerminators(byte terminator)
    {
        var fake = new FakeTransport();
        fake.Reply(terminator);

        var result = new Gp32Protocol(fake).ListDirectory(null);

        Assert.Empty(result.Entries);
        Assert.False(result.IsTruncated);
        Assert.Equal(2, fake.Writes.Count);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0xFE)]
    public void ListDirectory_UnexpectedOpcodeFaults(byte opcode)
    {
        var fake = new FakeTransport();
        fake.Reply(opcode);
        var protocol = new Gp32Protocol(fake);

        Assert.Throws<Gp32ProtocolException>(() => protocol.ListDirectory(null));

        Assert.True(protocol.IsFaulted);
        Assert.Equal((byte)Gp32Command.DirList, fake.Writes[0][0]);
    }

    [Fact]
    public void ListDirectory_AcksEveryEntryAndDropsDotEntries()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Entry(Gp32Layout.DirectoryKind, "."));
        fake.Reply(FakeTransport.Entry(Gp32Layout.DirectoryKind, ".."));
        fake.Reply(FakeTransport.Entry(Gp32Layout.FileKind, "A.FXE", 42));
        fake.Reply((byte)Gp32Command.DirEnd);

        var result = new Gp32Protocol(fake).ListDirectory(null);

        Assert.Equal([new FileEntry(false, "A.FXE", 42)], result.Entries);
        Assert.Equal(3, fake.Writes.Count(packet => packet[0] == (byte)Gp32Command.Ack));
        Assert.Equal(0, fake.RemainingReads);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(250)]
    [InlineData(255)]
    public void ListDirectory_InvalidNameLengthFaults(byte nameLength)
    {
        var packet = FakeTransport.Packet((byte)Gp32Command.DirEntry);
        packet[Gp32Layout.DirectoryEntryKindOffset] = Gp32Layout.FileKind;
        packet[Gp32Layout.DirectoryEntryNameLengthOffset] = nameLength;
        var fake = new FakeTransport();
        fake.Reply(packet);
        var protocol = new Gp32Protocol(fake);

        Assert.Throws<Gp32ProtocolException>(() => protocol.ListDirectory(null));

        Assert.True(protocol.IsFaulted);
        Assert.DoesNotContain(fake.Writes, write => write[0] == (byte)Gp32Command.Ack);
    }

    [Fact]
    public void ListDirectory_AcceptsMaximumNameLength()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Entry(Gp32Layout.FileKind, new string('A', 249)));
        fake.Reply((byte)Gp32Command.DirEnd);

        var result = new Gp32Protocol(fake).ListDirectory(null);

        Assert.Equal(249, Assert.Single(result.Entries).Name.Length);
        Assert.Single(fake.Writes.Skip(2));
    }

    [Fact]
    public void ListDirectory_RejectsBadKindAndEscapesUnsafeName()
    {
        var badKind = new FakeTransport();
        badKind.Reply(FakeTransport.Entry(2, "FILE"));
        var kindProtocol = new Gp32Protocol(badKind);
        Assert.Throws<Gp32ProtocolException>(() => kindProtocol.ListDirectory(null));
        Assert.True(kindProtocol.IsFaulted);

        var badName = new FakeTransport();
        badName.Reply(FakeTransport.Entry(Gp32Layout.FileKind, "BAD\nNAME"));
        var nameProtocol = new Gp32Protocol(badName);
        var exception = Assert.Throws<Gp32ProtocolException>(() => nameProtocol.ListDirectory(null));
        Assert.True(nameProtocol.IsFaulted);
        Assert.DoesNotContain('\n', exception.Message);
        Assert.DoesNotContain('\r', exception.Message);
    }

    [Fact]
    public void ListDirectory_OverCapDrainsEntriesAndMarksTruncated()
    {
        var fake = new FakeTransport();
        var entry = FakeTransport.Entry(Gp32Layout.FileKind, "A");
        for (var index = 0; index < Gp32Limits.MaxListingEntries + 3; index++)
            fake.Reply(entry);
        fake.Reply((byte)Gp32Command.DirEnd);

        var result = new Gp32Protocol(fake).ListDirectory(null);

        Assert.Equal(Gp32Limits.MaxListingEntries, result.Entries.Count);
        Assert.True(result.IsTruncated);
        Assert.Equal(Gp32Limits.MaxListingEntries + 3, fake.Writes.Count(packet => packet[0] == (byte)Gp32Command.Ack));
        Assert.Equal(0, fake.RemainingReads);
    }

    [Fact]
    public void ListDirectory_ExactlyAtCapIsNotTruncated()
    {
        var fake = new FakeTransport();
        var entry = FakeTransport.Entry(Gp32Layout.FileKind, "A");
        for (var index = 0; index < Gp32Limits.MaxListingEntries; index++)
            fake.Reply(entry);
        fake.Reply((byte)Gp32Command.DirEnd);

        var result = new Gp32Protocol(fake).ListDirectory(null);

        Assert.Equal(Gp32Limits.MaxListingEntries, result.Entries.Count);
        Assert.False(result.IsTruncated);
        Assert.Equal(Gp32Limits.MaxListingEntries, fake.Writes.Count(packet => packet[0] == (byte)Gp32Command.Ack));
    }

    [Fact]
    public void ListDirectory_WithoutTerminatorHitsPacketLimit()
    {
        var fake = new FakeTransport();
        var entry = FakeTransport.Entry(Gp32Layout.FileKind, "A");
        for (var index = 0; index <= Gp32Limits.MaxListingPackets; index++)
            fake.Reply(entry);
        var protocol = new Gp32Protocol(fake);

        Assert.Throws<Gp32ProtocolException>(() => protocol.ListDirectory(null));

        Assert.True(protocol.IsFaulted);
        Assert.Equal(0, fake.RemainingReads);
    }

    [Fact]
    public void DirList_IsAThinListDirectoryWrapper()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Entry(Gp32Layout.FileKind, "GAME.FXE"));
        fake.Reply((byte)Gp32Command.DirEnd);
        var result = new Gp32Protocol(fake).ListDirectory(null);

        var wrapperFake = new FakeTransport();
        wrapperFake.Reply(FakeTransport.Entry(Gp32Layout.FileKind, "GAME.FXE"));
        wrapperFake.Reply((byte)Gp32Command.DirEnd);
        var entries = new Gp32Protocol(wrapperFake).DirList(null);

        Assert.Equal(result.Entries, entries);
    }

    [Fact]
    public void GetInfo_ValidatesReplyOpcodeAndFields()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Info(123));
        var info = new Gp32Protocol(fake).GetInfo();
        Assert.Equal(new SmcInfo(2_000, 1_000, 123), info);

        var bad = new FakeTransport();
        bad.Reply((byte)Gp32Command.Refused);
        var protocol = new Gp32Protocol(bad);
        Assert.Throws<Gp32ProtocolException>(() => protocol.GetInfo());
        Assert.True(protocol.IsFaulted);
    }

    [Fact]
    public void GetIds_RedactsFourReadsAndMasksTextControls()
    {
        var fake = new FakeTransport();
        fake.Reply(Enumerable.Range(0, Gp32UsbIdentity.PacketSize).Select(value => (byte)value).ToArray());
        fake.Reply(Enumerable.Repeat((byte)0xAB, Gp32UsbIdentity.PacketSize).ToArray());
        var user = FakeTransport.Packet();
        user[0] = (byte)'A';
        user[1] = 1;
        user[2] = (byte)'B';
        user[3] = 0;
        user[4] = (byte)'X';
        fake.Reply(user);
        var pass = FakeTransport.Packet();
        pass[0] = (byte)'P';
        pass[1] = 0;
        fake.Reply(pass);

        var ids = new Gp32Protocol(fake).GetIds();

        Assert.Equal(4, fake.RedactedReadCount);
        Assert.Equal(0, fake.RedactDepth);
        Assert.Equal("000102030405060708090a0b0c0d0e0f", ids.PduId);
        Assert.Equal(string.Concat(Enumerable.Repeat("ab", Gp32Layout.IdHexLength)), ids.SmcId);
        Assert.Equal("A?B", ids.User);
        Assert.Equal("P", ids.Pass);
    }

    [Fact]
    public void GetIds_ReleasesRedactionWhenAReadThrows()
    {
        var fake = new FakeTransport();
        fake.Reply(FakeTransport.Packet());
        fake.ThrowOnRead(new IOException("read failed"));
        var protocol = new Gp32Protocol(fake);

        Assert.Throws<IOException>(() => protocol.GetIds());

        Assert.Equal(0, fake.RedactDepth);
        Assert.Equal(2, fake.RedactedReadCount);
        Assert.True(protocol.IsFaulted);
    }
}
