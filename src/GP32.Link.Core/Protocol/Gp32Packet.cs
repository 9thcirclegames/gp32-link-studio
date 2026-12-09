using System.Text;

namespace GP32.Link.Core.Protocol;

/// <summary>Builds and validates fixed-size GP32 PC-Link packets.</summary>
public static class Gp32Packet
{
    private const int EscapeLength = 32;

    public static byte[] Command(Gp32Command command)
    {
        var packet = new byte[Gp32UsbIdentity.PacketSize];
        packet[0] = (byte)command;
        return packet;
    }

    public static byte[] Ack() => Command(Gp32Command.Ack);

    /// <summary>Builds a length-prefixed path packet with printable ASCII bytes.</summary>
    public static byte[] Path(string gpPath) => TextPacket(gpPath, "Percorso");

    /// <summary>Builds the length-prefixed filename packet used by the put handshake.</summary>
    public static byte[] Name(string fileName) => TextPacket(fileName, "Nome file");

    public static uint ReadUInt32(byte[] packet, int offset)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (!HasRange(packet, offset, sizeof(uint)))
            throw ProtocolError("Campo a 32 bit fuori dai limiti del pacchetto.", packet);

        return (uint)(packet[offset]
            | (packet[offset + 1] << 8)
            | (packet[offset + 2] << 16)
            | (packet[offset + 3] << 24));
    }

    public static void WriteUInt32(byte[] packet, int offset, uint value)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (!HasRange(packet, offset, sizeof(uint)))
            throw new ArgumentException("Il campo a 32 bit non rientra nel pacchetto.", nameof(offset));

        packet[offset] = (byte)value;
        packet[offset + 1] = (byte)(value >> 8);
        packet[offset + 2] = (byte)(value >> 16);
        packet[offset + 3] = (byte)(value >> 24);
    }

    /// <summary>Parses and validates one directory-entry packet.</summary>
    public static FileEntry ParseDirEntry(byte[] packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (packet.Length != Gp32UsbIdentity.PacketSize)
            throw ProtocolError("Pacchetto di directory non valido: dimensione inattesa.", packet);

        byte kind = packet[Gp32Layout.DirectoryEntryKindOffset];
        if (kind is not (Gp32Layout.FileKind or Gp32Layout.DirectoryKind))
            throw ProtocolError("Pacchetto di directory non valido: tipo di voce sconosciuto.", packet);

        int nameLength = packet[Gp32Layout.DirectoryEntryNameLengthOffset];
        if (nameLength is < 1 or > 249)
            throw ProtocolError("Pacchetto di directory non valido: lunghezza del nome fuori limite.", packet);

        int nameOffset = Gp32Layout.DirectoryEntryNameOffset;
        int sizeOffset = nameOffset + nameLength;
        if (!HasRange(packet, sizeOffset, Gp32Layout.DirectoryEntrySizeLength))
            throw ProtocolError("Pacchetto di directory non valido: dimensione fuori limite.", packet);

        var nameChars = new char[nameLength];
        for (int i = 0; i < nameLength; i++)
        {
            byte value = packet[nameOffset + i];
            if (value is < 0x20 or > 0x7E or (byte)'\\' or (byte)'/' or (byte)':')
                throw ProtocolError("Pacchetto di directory non valido: nome non consentito.", packet);
            nameChars[i] = (char)value;
        }

        return new FileEntry(
            kind == Gp32Layout.DirectoryKind,
            new string(nameChars),
            ReadUInt32(packet, sizeOffset));
    }

    /// <summary>Reads a bounded NUL-terminated ASCII string and masks non-printable bytes.</summary>
    public static string AsciiZ(byte[] packet, int offset, int max)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (!HasRange(packet, offset, max))
            throw ProtocolError("Stringa del dispositivo fuori dai limiti del pacchetto.", packet);

        var result = new StringBuilder(max);
        for (int i = offset; i < offset + max; i++)
        {
            byte value = packet[i];
            if (value == 0)
                break;
            result.Append(value is >= 0x20 and <= 0x7E ? (char)value : '?');
        }
        return result.ToString();
    }

    /// <summary>Returns a printable excerpt suitable for diagnostics.</summary>
    public static string Escape(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        int length = Math.Min(value.Length, EscapeLength);
        var result = new StringBuilder(length + (value.Length > EscapeLength ? 3 : 0));
        for (int i = 0; i < length; i++)
        {
            char current = value[i];
            result.Append(current is >= ' ' and <= '~' ? current : '?');
        }
        if (value.Length > EscapeLength)
            result.Append("...");
        return result.ToString();
    }

    /// <summary>Returns a printable excerpt for raw device bytes.</summary>
    public static string Escape(byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        int length = Math.Min(value.Length, EscapeLength);
        var result = new StringBuilder(length + (value.Length > EscapeLength ? 3 : 0));
        for (int i = 0; i < length; i++)
        {
            byte current = value[i];
            result.Append(current is >= 0x20 and <= 0x7E ? (char)current : '?');
        }
        if (value.Length > EscapeLength)
            result.Append("...");
        return result.ToString();
    }

    private static byte[] TextPacket(string value, string label)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > Gp32Limits.MaxTextBytes || value.Any(c => c is < ' ' or > '~'))
            throw new ArgumentException(
                $"{label} non valido: sono ammessi al massimo {Gp32Limits.MaxTextBytes} byte ASCII stampabili; valore '{Escape(value)}'.",
                nameof(value));

        var packet = new byte[Gp32UsbIdentity.PacketSize];
        packet[0] = (byte)value.Length;
        for (int i = 0; i < value.Length; i++)
            packet[i + 1] = (byte)value[i];
        return packet;
    }

    private static bool HasRange(byte[] packet, int offset, int count) =>
        offset >= 0 && count >= 0 && offset <= packet.Length && count <= packet.Length - offset;

    private static Gp32ProtocolException ProtocolError(string message, byte[] packet) =>
        new(message, packet.Length == 0 ? null : packet[0]);
}
