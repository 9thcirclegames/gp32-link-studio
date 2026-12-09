namespace GP32.Link.Core.Protocol;

/// <summary>
/// USB command opcodes used by the GP32 PC-Link protocol.
/// All packets are 0x100 (256) bytes. First byte is the command code.
/// Ported from gp32cmds.c (original gplink by Patrick Mauritz / Orion_ 2014).
/// </summary>
public enum Gp32Command : byte
{
    // System
    EndLinkMode   = 0x10,
    GetSmcInfo    = 0x20,
    SmcInfoReply  = 0x21,
    GetUser       = 0x42,
    GetPass       = 0x43,

    // File download (get)
    GetFile       = 0x70,
    GetSegment    = 0x71,
    GetData       = 0x72,
    GetEnd        = 0x73,

    // Format SMC
    Format1       = 0x80,
    Format2       = 0x81,
    Format3       = 0x82,

    // Directory listing
    DirList       = 0x95,
    DirEntry      = 0x96,
    DirEnd        = 0x97,

    // File upload (put)
    PutInit       = 0xD0,
    PutDirAck     = 0xD1,
    PutNameAck    = 0xD7,
    PutSizeAck    = 0xD2,
    PutBlockAck   = 0xD3,
    PutEnd        = 0xD4,

    // Directory operations
    MkDir         = 0xA0,
    MkDirAck      = 0xA1,
    RmDir         = 0xB0,
    RmDirAck      = 0xB1,

    // File delete
    RmFile        = 0xC0,
    RmFileAck     = 0xC1,

    // IDs
    GetPduId      = 0xE1,
    GetSmcId      = 0xE0,

    // Run executable
    RunExe        = 0xEE,

    // Error replies
    BadPath       = 0xFE,
    Refused       = 0xFF,

    // Acknowledge / continue
    Ack           = 0x03,
}

/// <summary>
/// USB device identity for the GP32 in PC-Link mode.
/// </summary>
public static class Gp32UsbIdentity
{
    public const ushort VendorId  = 0x0EB6;
    public const ushort ProductId = 0x3232;

    /// <summary>Device hardware ID formatted from the VID and PID constants.</summary>
    public static string HardwareId => $"VID_{VendorId:X4}&PID_{ProductId:X4}";

    /// <summary>Bulk OUT endpoint (host → device).</summary>
    public const byte EndpointOut = 0x03;

    /// <summary>Bulk IN endpoint (device → host).</summary>
    public const byte EndpointIn  = 0x81;

    /// <summary>Packet size used by the PC-Link protocol.</summary>
    public const int PacketSize = 0x100;
}

/// <summary>Safety bounds used by the GP32 PC-Link protocol.</summary>
public static class Gp32Limits
{
    public const int MaxListingEntries = 2047;
    public const int MaxListingPackets = 65_536;
    public const int UploadBlockSize = 256 * 1024;
    public const long MaxFileSize = 256L * 1024 * 1024;
    // The GP32 has 8 MB of RAM, so a program larger than 16 MiB cannot run; this conservative cap is UNVERIFIED on hardware
    // and bounds Run's memory use while the card file is buffered, copied and decrypted.
    public const long MaxExecutableSize = 16L * 1024 * 1024;

    /// <summary>Leaves the length byte and a trailing NUL in a packet; the 255-byte limit is unverified.</summary>
    public const int MaxTextBytes = Gp32UsbIdentity.PacketSize - 2;
}

/// <summary>Offsets and markers in GP32 PC-Link packets.</summary>
public static class Gp32Layout
{
    public const int InfoCapacityOffset = 1;
    public const int InfoBytesUsedOffset = 5;
    public const int InfoBytesFreeOffset = 9;

    public const int DirectoryEntryKindOffset = 1;
    public const int DirectoryEntryNameLengthOffset = 2;
    public const int DirectoryEntryNameOffset = 3;
    public const int DirectoryEntrySizeLength = 4;
    public const byte FileKind = 0;
    public const byte DirectoryKind = 1;

    public const int IdHexLength = 16;

    public const int RunSizeOffset = 0;
    public const int RunSizeLength = 4;
    public const int RunDummyPathLengthOffset = 4;
    public const int RunDummyPathLength = 4;
    public const int RunDummyPathOffset = 5;
    public const int RunHeaderSize = 9;
    public const string RunDummyPath = "gp:/";
}
