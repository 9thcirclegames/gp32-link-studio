using GP32.Link.Core.Protocol;
using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public class PacketTests
{
    [Fact]
    public void Command_CreatesPaddedPacketWithOpcode()
    {
        var packet = Gp32Packet.Command(Gp32Command.DirList);

        Assert.Equal(Gp32UsbIdentity.PacketSize, packet.Length);
        Assert.Equal((byte)Gp32Command.DirList, packet[0]);
        Assert.All(packet.Skip(1), value => Assert.Equal(0, value));
        Assert.Equal((byte)Gp32Command.Ack, Gp32Packet.Ack()[0]);
    }

    [Fact]
    public void Path_UsesLengthPrefixAndZeroPadding()
    {
        var path = Gp32Packet.Path(@"gp:\GAME\");

        Assert.Equal(9, path[0]);
        Assert.Equal("gp:\\GAME\\", System.Text.Encoding.ASCII.GetString(path, 1, path[0]));
        Assert.All(path.Skip(path[0] + 1), value => Assert.Equal(0, value));
    }

    [Fact]
    public void Path_Accepts254BytesAndRejectsLongOrNonPrintableText()
    {
        Assert.Equal(254, Gp32Packet.Path(new string('A', 254))[0]);

        foreach (var value in new[] { new string('A', 255), "é", "한", "bad\npath" })
        {
            var exception = Assert.Throws<ArgumentException>(() => Gp32Packet.Path(value));
            Assert.Contains("non valido", exception.Message);
            Assert.DoesNotContain('\n', exception.Message);
        }
    }

    [Fact]
    public void Name_UsesThePutFilenameWireFormat()
    {
        var packet = Gp32Packet.Name("GAME.FXE");

        Assert.Equal(8, packet[0]);
        Assert.Equal("GAME.FXE", System.Text.Encoding.ASCII.GetString(packet, 1, packet[0]));
        Assert.All(packet.Skip(packet[0] + 1), value => Assert.Equal(0, value));
    }

    [Fact]
    public void UInt32_ReadsAndWritesLittleEndianWithBoundsChecks()
    {
        var packet = new byte[Gp32UsbIdentity.PacketSize];
        Gp32Packet.WriteUInt32(packet, 252, 0x12345678);

        Assert.Equal(new byte[] { 0x78, 0x56, 0x34, 0x12 }, packet.Skip(252).ToArray());
        Assert.Equal(0x12345678u, Gp32Packet.ReadUInt32(packet, 252));
        Assert.Throws<Gp32ProtocolException>(() => Gp32Packet.ReadUInt32(packet, 253));
        Assert.Throws<ArgumentException>(() => Gp32Packet.WriteUInt32(packet, 253, 0));
    }

    [Fact]
    public void ParseDirEntry_ParsesValidEntryAndMaximumName()
    {
        var entry = Gp32Packet.ParseDirEntry(DirectoryEntry("GAME.FXE", Gp32Layout.FileKind, 0x12345678));
        Assert.Equal(new FileEntry(false, "GAME.FXE", 0x12345678), entry);

        var longEntry = Gp32Packet.ParseDirEntry(DirectoryEntry(new string('A', 249), Gp32Layout.DirectoryKind, 0xA1B2C3D4));
        Assert.True(longEntry.IsDirectory);
        Assert.Equal(249, longEntry.Name.Length);
        Assert.Equal(0xA1B2C3D4u, longEntry.Size);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(250)]
    [InlineData(255)]
    public void ParseDirEntry_RejectsInvalidNameLengths(byte nameLength)
    {
        var packet = new byte[Gp32UsbIdentity.PacketSize];
        packet[0] = (byte)Gp32Command.DirEntry;
        packet[Gp32Layout.DirectoryEntryKindOffset] = Gp32Layout.FileKind;
        packet[Gp32Layout.DirectoryEntryNameLengthOffset] = nameLength;

        AssertProtocolError(packet);
    }

    [Fact]
    public void ParseDirEntry_RejectsUnknownKind()
    {
        var packet = DirectoryEntry("FILE", Gp32Layout.FileKind, 0);
        packet[Gp32Layout.DirectoryEntryKindOffset] = 2;

        AssertProtocolError(packet);
    }

    [Theory]
    [InlineData((byte)'\\')]
    [InlineData((byte)'/')]
    [InlineData((byte)':')]
    [InlineData((byte)0)]
    [InlineData((byte)'\n')]
    [InlineData((byte)0x80)]
    public void ParseDirEntry_RejectsUnsafeNameBytes(byte nameByte)
    {
        var packet = DirectoryEntry("AB", Gp32Layout.FileKind, 0);
        packet[Gp32Layout.DirectoryEntryNameOffset] = nameByte;

        AssertProtocolError(packet);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public void ParseDirEntry_AllowsDotNames(string name)
    {
        var entry = Gp32Packet.ParseDirEntry(DirectoryEntry(name, Gp32Layout.DirectoryKind, 0));

        Assert.Equal(name, entry.Name);
        Assert.True(entry.IsDirectory);
    }

    [Fact]
    public void AsciiZ_MasksControlAndNonAsciiBytes()
    {
        byte[] packet = { (byte)'A', 1, (byte)'B', 0, 0x80 };

        Assert.Equal("A?B", Gp32Packet.AsciiZ(packet, 0, packet.Length));
    }

    [Fact]
    public void ProtocolConstants_KeepPathAndListingLimitsConsistent()
    {
        Assert.Equal(2047, Gp32Limits.MaxListingEntries);
        Assert.Equal(65_536, Gp32Limits.MaxListingPackets);
        Assert.Equal(254, Gp32Limits.MaxTextBytes);
        Assert.True(4 + Gp32Names.MaxRelativePathLength + 1 <= Gp32Limits.MaxTextBytes);
    }

    private static byte[] DirectoryEntry(string name, byte kind, uint size)
    {
        var packet = new byte[Gp32UsbIdentity.PacketSize];
        packet[0] = (byte)Gp32Command.DirEntry;
        packet[Gp32Layout.DirectoryEntryKindOffset] = kind;
        packet[Gp32Layout.DirectoryEntryNameLengthOffset] = (byte)name.Length;
        for (int i = 0; i < name.Length; i++)
            packet[Gp32Layout.DirectoryEntryNameOffset + i] = (byte)name[i];
        Gp32Packet.WriteUInt32(packet, Gp32Layout.DirectoryEntryNameOffset + name.Length, size);
        return packet;
    }

    private static void AssertProtocolError(byte[] packet)
    {
        var exception = Assert.Throws<Gp32ProtocolException>(() => Gp32Packet.ParseDirEntry(packet));
        Assert.All(exception.Message, character => Assert.False(char.IsControl(character)));
    }
}
