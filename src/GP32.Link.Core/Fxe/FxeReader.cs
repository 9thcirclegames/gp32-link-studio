namespace GP32.Link.Core.Fxe;

public enum FxePayloadKind
{
    /// <summary>Too short, unreadable, or a signature this app does not know.</summary>
    Unknown,

    /// <summary>A plain GXB/AXF program: the payload starts with the GPA signature or the GXB header (0E 00 00 EA).</summary>
    NotCrunched,

    /// <summary>Self-extracting FXP0/FXP2/FXP3 program made by b2fxec.</summary>
    Crunched,
}

/// <param name="Problem">Size consistency of the header against the real file; anything but None blocks editing.</param>
/// <param name="PayloadTag">The FXPn magic when the payload is crunched.</param>
public sealed record FxeInspection(
    FxeHeader Header, long FileLength, FxeProblem Problem, FxePayloadKind PayloadKind, string? PayloadTag)
{
    public bool IsConsistent => Problem == FxeProblem.None;
}

public static class FxeReader
{
    /// <summary>Reads just the 1124-byte header. Never touches the key or the payload.</summary>
    public static FxeHeader ReadHeader(string path)
    {
        using var stream = Open(path, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return ReadHeader(stream);
    }

    public static FxeHeader ReadHeader(Stream stream)
    {
        var buffer = new byte[FxeLayout.HeaderSize];
        int read;
        try
        {
            read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        }
        catch (IOException ex)
        {
            throw new FxeException(FxeProblem.ReadFailed, ex.Message, ex);
        }

        return FxeHeader.Parse(buffer.AsSpan(0, read));
    }

    /// <summary>Header plus size consistency and a look at the first 4 decrypted payload bytes.</summary>
    public static FxeInspection Inspect(string path)
    {
        using var stream = Open(path, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var header = ReadHeader(stream);
        var length = stream.Length;
        var problem = header.CheckSizes(length);
        if (problem != FxeProblem.None)
            return new FxeInspection(header, length, problem, FxePayloadKind.Unknown, null);

        var (kind, tag) = DetectPayload(stream, header);
        return new FxeInspection(header, length, FxeProblem.None, kind, tag);
    }

    internal static FileStream Open(string path, FileAccess access, FileShare share)
    {
        try
        {
            return new FileStream(path, FileMode.Open, access, share);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new FxeException(
                access == FileAccess.Read ? FxeProblem.ReadFailed : FxeProblem.FileNotWritable, ex.Message, ex);
        }
    }

    private static (FxePayloadKind Kind, string? Tag) DetectPayload(Stream stream, FxeHeader header)
    {
        const int Probe = 4;
        if (header.PayloadSize < Probe)
            return (FxePayloadKind.Unknown, null);

        try
        {
            // Only the first Probe payload bytes are decrypted, so at most Probe key bytes are needed.
            var keyLength = header.KeySize;
            Span<byte> key = stackalloc byte[Probe];
            var keyBytes = Math.Min(keyLength, Probe);
            stream.Position = FxeLayout.HeaderSize;
            if (stream.ReadAtLeast(key[..keyBytes], keyBytes, throwOnEndOfStream: false) < keyBytes)
                return (FxePayloadKind.Unknown, null);

            Span<byte> head = stackalloc byte[Probe];
            stream.Position = FxeLayout.HeaderSize + (long)keyLength;
            if (stream.ReadAtLeast(head, Probe, throwOnEndOfStream: false) < Probe)
                return (FxePayloadKind.Unknown, null);

            for (var i = 0; i < Probe; i++)
                head[i] ^= (byte)(key[i % keyLength] ^ FxeLayout.KeyMask);

            if (head[0] == (byte)'F' && head[1] == (byte)'X' && head[2] == (byte)'P' && head[3] is (byte)'0' or (byte)'2' or (byte)'3')
                return (FxePayloadKind.Crunched, $"FXP{(char)head[3]}");

            if (head[0] == (byte)'G' && head[1] == (byte)'P' && head[2] == (byte)'A')
                return (FxePayloadKind.NotCrunched, null);

            // A plain GXB program: the GP32 executable header, bytes 0E 00 00 EA (little-endian 0xEA00000E).
            if (head[0] == 0x0E && head[1] == 0x00 && head[2] == 0x00 && head[3] == 0xEA)
                return (FxePayloadKind.NotCrunched, null);

            return (FxePayloadKind.Unknown, null);
        }
        catch (IOException)
        {
            return (FxePayloadKind.Unknown, null);
        }
    }
}
