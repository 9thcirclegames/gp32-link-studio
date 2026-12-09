namespace GP32.Link.Core.Protocol;

/// <summary>Classification of a failed WinUSB operation.</summary>
public enum UsbErrorKind
{
    Other,
    Timeout,
    DeviceGone,
    DeviceFailure,
    Aborted,
    InvalidHandle,
    ShortTransfer,
}

/// <summary>
/// A failed or short USB transfer. Every instance requires reconnection because the protocol
/// position is unknown after a failed or incomplete transfer.
/// </summary>
public sealed class UsbLinkException : IOException
{
    private UsbLinkException(UsbErrorKind kind, int win32Error, string message)
        : base(message)
    {
        Kind = kind;
        Win32Error = win32Error;
    }

    public UsbErrorKind Kind { get; }
    public int Win32Error { get; }
    public bool IsTimeout => Kind == UsbErrorKind.Timeout;
    public bool IsDeviceGone => Kind == UsbErrorKind.DeviceGone;

    /// <summary>Creates a typed USB error from a Win32 error code.</summary>
    public static UsbLinkException FromWin32(string operation, int error)
    {
        var kind = Classify(error);
        return new UsbLinkException(kind, error,
            $"Errore USB durante '{Gp32Packet.Escape(operation)}' (codice Win32 {error}). È necessario riconnettere la GP32.");
    }

    /// <summary>Maps the Win32 errors used by WinUSB to stable link classifications.</summary>
    public static UsbErrorKind Classify(int error) => error switch
    {
        121 or 1460 => UsbErrorKind.Timeout,
        1167 or 433 => UsbErrorKind.DeviceGone,
        31 or 22 or 1117 => UsbErrorKind.DeviceFailure,
        995 => UsbErrorKind.Aborted,
        6 => UsbErrorKind.InvalidHandle,
        _ => UsbErrorKind.Other,
    };

    /// <summary>Creates an exception for a transfer that did not move one full packet.</summary>
    public static UsbLinkException ShortTransfer(string operation, int transferred, int expected) =>
        new(UsbErrorKind.ShortTransfer, 0,
            $"Trasferimento USB incompleto durante '{Gp32Packet.Escape(operation)}': {transferred}/{expected} byte (codice Win32 0). È necessario riconnettere la GP32.");

    /// <summary>Creates an exception for a GP32 that was not found during enumeration.</summary>
    public static UsbLinkException DeviceNotEnumerated(string operation) =>
        new(UsbErrorKind.DeviceGone, 0,
            $"GP32 non enumerata durante '{Gp32Packet.Escape(operation)}' (codice Win32 0). È necessario riconnettere la GP32.");
}

/// <summary>A malformed, refused, or unexpected GP32 protocol reply.</summary>
public sealed class Gp32ProtocolException : IOException
{
    public Gp32ProtocolException(string message, byte? reply = null)
        : base(message)
    {
        Reply = reply;
    }

    /// <summary>The offending reply or opcode, when available.</summary>
    public byte? Reply { get; }
}

/// <summary>A command was attempted after an earlier failure left the protocol mid-transaction.</summary>
public sealed class Gp32LinkFaultedException : IOException
{
    public Gp32LinkFaultedException(string reason)
        : base($"Collegamento GP32 non valido: {Gp32Packet.Escape(reason)}. È necessario riconnettere la GP32.")
    {
        Reason = reason;
    }

    /// <summary>The text describing the failure that left the protocol out of sync.</summary>
    public string Reason { get; }
}
