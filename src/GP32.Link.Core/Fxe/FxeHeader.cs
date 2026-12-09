using System.Buffers.Binary;
using System.Text;

namespace GP32.Link.Core.Fxe;

/// <summary>Byte layout of the fixed 1124-byte .fxe header (see docs/FXE_FORMAT.md).</summary>
public static class FxeLayout
{
    public const string Signature = "fxe ";
    public const int HeaderSize = 0x464;
    public const int InfoSizePos = 8;
    public const int TitlePos = 12;
    public const int AuthorPos = 44;
    public const int ReservedPos = 76;
    public const int IconPos = 92;
    public const int PayloadSizePos = 1116;
    public const int KeySizePos = 1120;
    public const int NameLength = 32;
    public const int ReservedLength = 16;
    public const int IconLength = 1024;

    /// <summary>First byte the editor may change: the start of the title.</summary>
    public const int EditableStart = TitlePos;

    /// <summary>One past the last byte the editor may change: the end of the icon.</summary>
    public const int EditableEnd = IconPos + IconLength;

    /// <summary>The XOR mask applied to the stored key.</summary>
    public const byte KeyMask = 0xFF;

    /// <summary>The largest file b2fxec writes (0xC780000, about 208 MB); anything bigger is not a valid .fxe.</summary>
    public const long MaxFileSize = 0xC780000;
}

public enum FxeProblem
{
    None,
    ReadFailed,
    TooShort,
    BadSignature,
    InvalidSizes,
    TextTooLong,
    TextInvalidChars,
    IconInvalid,
    FileNotWritable,
    BackupFailed,
    WriteFailed,
    VerifyFailedRestored,
    VerifyFailedNotRestored,
    FileChanged,
}

/// <summary>Failure while reading or editing a .fxe; <see cref="Problem"/> lets the UI pick a localized text.</summary>
public sealed class FxeException : Exception
{
    public FxeProblem Problem { get; }

    /// <summary>The header copy taken before writing, set when a failed write may have left the file changed.</summary>
    public string? BackupPath { get; }

    /// <summary>The recovery copy containing the original file, when a failed write could not be restored.</summary>
    public string? RecoveryPath { get; }

    public FxeException(
        FxeProblem problem,
        string message,
        Exception? inner = null,
        string? backupPath = null,
        string? recoveryPath = null)
        : base(message, inner)
    {
        Problem = problem;
        BackupPath = backupPath;
        RecoveryPath = recoveryPath;
    }
}

/// <summary>Read-only view of the 1124-byte .fxe header. Text fields are Latin-1 so every byte round-trips.</summary>
public sealed class FxeHeader
{
    private readonly byte[] _raw;

    private FxeHeader(byte[] raw) => _raw = raw;

    public ReadOnlySpan<byte> Raw => _raw;

    public string Title => ReadText(FxeLayout.TitlePos);

    public string Author => ReadText(FxeLayout.AuthorPos);

    public ReadOnlySpan<byte> Reserved => _raw.AsSpan(FxeLayout.ReservedPos, FxeLayout.ReservedLength);

    /// <summary>The 32x32 icon in the file layout (palette indices, column-major, bottom-up).</summary>
    public ReadOnlySpan<byte> Icon => _raw.AsSpan(FxeLayout.IconPos, FxeLayout.IconLength);

    public int DeclaredTotal => ReadInt(4);

    public int InfoSize => ReadInt(FxeLayout.InfoSizePos);

    public int PayloadSize => ReadInt(FxeLayout.PayloadSizePos);

    public int KeySize => ReadInt(FxeLayout.KeySizePos);

    /// <summary>The reserved bytes as ASCII when printable (b2fxec writes "**StoneCracker**"), otherwise as hex.</summary>
    public string ReservedText
    {
        get
        {
            var span = Reserved;
            var end = span.Length;
            while (end > 0 && span[end - 1] == 0) end--;
            if (end == 0) return "";
            foreach (var b in span[..end])
                if (b is < 0x20 or > 0x7E)
                    return Convert.ToHexString(span);
            return Encoding.ASCII.GetString(span[..end]);
        }
    }

    public static bool HasSignature(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && data[..4].SequenceEqual("fxe "u8);

    public static FxeHeader Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < FxeLayout.HeaderSize)
            throw new FxeException(FxeProblem.TooShort, "File is too short to be an FXE.");
        if (!HasSignature(data))
            throw new FxeException(FxeProblem.BadSignature, "Not an FXE file (missing 'fxe ' signature).");
        return new FxeHeader(data[..FxeLayout.HeaderSize].ToArray());
    }

    /// <summary>
    /// Checks the declared key and payload sizes against the real file length. Trailing bytes are tolerated;
    /// a missing or zero-length key is rejected because decrypting would divide by zero.
    /// </summary>
    public FxeProblem CheckSizes(long fileLength)
    {
        int key = KeySize, payload = PayloadSize;
        if (key <= 0 || payload < 0 || fileLength > FxeLayout.MaxFileSize)
            return FxeProblem.InvalidSizes;
        return FxeLayout.HeaderSize + (long)key + payload > fileLength ? FxeProblem.InvalidSizes : FxeProblem.None;
    }

    private int ReadInt(int pos) => BinaryPrimitives.ReadInt32LittleEndian(_raw.AsSpan(pos, 4));

    private string ReadText(int pos)
    {
        var field = _raw.AsSpan(pos, FxeLayout.NameLength);
        var end = field.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? field : field[..end]);
    }
}
