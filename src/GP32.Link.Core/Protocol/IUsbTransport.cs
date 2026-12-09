namespace GP32.Link.Core.Protocol;

/// <summary>Transport for one fixed-size GP32 PC-Link packet per operation.</summary>
public interface IUsbTransport
{
    bool IsConnected { get; }
    int ReadTimeoutMs { get; set; }

    /// <summary>Sends exactly one 256-byte packet, padding shorter input with zeroes.</summary>
    void Write(ReadOnlySpan<byte> packet);

    /// <summary>Returns exactly one 256-byte packet and throws <see cref="UsbLinkException"/> on failure.</summary>
    byte[] Read();

    /// <summary>Suppresses received-packet hex dumps while the returned scope is active, for example when reading credentials.</summary>
    IDisposable RedactReplies();
}
