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

    /// <summary>Bulk OUT endpoint (host → device).</summary>
    public const byte EndpointOut = 0x03;

    /// <summary>Bulk IN endpoint (device → host).</summary>
    public const byte EndpointIn  = 0x81;

    /// <summary>Packet size used by the PC-Link protocol.</summary>
    public const int PacketSize = 0x100;
}
