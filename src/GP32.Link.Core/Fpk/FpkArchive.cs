using System.Buffers.Binary;
using System.Text;

namespace GP32.Link.Core.Fpk;

/// <summary>A single file or directory inside an FPK archive.</summary>
public record FpkEntry(bool IsDirectory, string Directory, string Name, long Offset, long Size);

/// <summary>Metadata of an FPK package.</summary>
public record FpkMeta(string ShortName, string LongName, string Author, string RootPath, long TotalSize, List<FpkEntry> Entries);

/// <summary>
/// Reads GP32 .fpk package archives. The layout assumes a 13-byte root-path field, entry types '0', '1' and '2', and an
/// entry table beginning at offset 136, with the count at 136 and the first entry at 140. These assumptions come from
/// the original format implementation and have not been verified against real archives. Entry names and directories
/// are untrusted text; any future extractor must keep output inside its target folder.
/// </summary>
public sealed class FpkArchive : IDisposable
{
    private const int MagicOffset = 0;
    private const int MagicLength = 8;
    private const int ShortNameOffset = 8;
    private const int ShortNameLength = 13;
    private const int LongNameOffset = 21;
    private const int LongNameLength = 64;
    private const int AuthorOffset = 85;
    private const int AuthorLength = 36;
    private const int RootLengthOffset = 121;
    private const int RootSkipOffset = 122;
    private const int RootPathOffset = 123;
    private const int RootPathFieldLength = 13;
    private const int EntryTableOffset = 136;
    private const int EntryCountOffset = EntryTableOffset;
    private const int EntryCountLength = 4;
    private const int FirstEntryOffset = 140;
    private const uint MaxEntries = 100_000;
    private const int CopyBufferSize = 80 * 1024;

    private static readonly byte[] Magic = "GPKG\0\0\0\0"u8.ToArray();

    private readonly FileStream _stream;
    private readonly long _length;

    public FpkArchive(string path)
    {
        _stream = File.OpenRead(path);
        try
        {
            _length = _stream.Length;
            if (_length < MagicLength)
                throw InvalidArchive("file troppo corto per il magic");

            _stream.Position = MagicOffset;
            if (!ReadExactBytes(MagicLength).AsSpan().SequenceEqual(Magic))
                throw InvalidArchive("magic «GPKG» non trovato");
        }
        catch
        {
            _stream.Dispose();
            throw;
        }
    }

    /// <summary>Read FPK metadata from the archive header.</summary>
    public FpkMeta ReadMeta()
    {
        try
        {
            return ReadMetaCore();
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (EndOfStreamException)
        {
            throw InvalidArchive("il file è troncato");
        }
        catch (IndexOutOfRangeException)
        {
            throw InvalidArchive("struttura non valida");
        }
        catch (ArgumentOutOfRangeException)
        {
            throw InvalidArchive("dimensione o offset non valido");
        }
        catch (OutOfMemoryException)
        {
            throw InvalidArchive("dimensioni non valide");
        }
    }

    private FpkMeta ReadMetaCore()
    {
        _stream.Position = ShortNameOffset;
        var shortName = ReadFixedString(ShortNameLength);
        _stream.Position = LongNameOffset;
        var longName = ReadFixedString(LongNameLength);
        _stream.Position = AuthorOffset;
        var author = ReadFixedString(AuthorLength);

        _stream.Position = RootLengthOffset;
        var rootLength = Math.Min((int)ReadByteOrThrow(), RootPathFieldLength);
        _stream.Position = RootSkipOffset;
        ReadByteOrThrow();
        _stream.Position = RootPathOffset;
        var rootBytes = ReadExactBytes(RootPathFieldLength);
        var rootPath = Encoding.ASCII.GetString(rootBytes, 0, rootLength).TrimEnd('\0');

        _stream.Position = EntryCountOffset;
        var count = ReadUInt32LittleEndian();
        _stream.Position = FirstEntryOffset;
        var remainingBytes = _length - _stream.Position;
        if (count > MaxEntries || count > (ulong)remainingBytes)
            throw InvalidArchive("numero di voci non valido");

        var entries = new List<FpkEntry>();
        long totalSize = 0;

        for (uint i = 0; i < count; i++)
        {
            var type = ReadByteOrThrow();
            if (type == (byte)'2')
                break;
            if (type is not ((byte)'0') and not ((byte)'1'))
                throw InvalidArchive("tipo di voce sconosciuto");

            var directory = ReadLenString();
            var name = ReadLenString();
            if (ContainsUnsafePathText(directory) || ContainsUnsafePathText(name))
                throw InvalidArchive("directory o nome non valido");

            long offset = 0;
            long size = 0;
            if (type == (byte)'1')
            {
                size = ReadUInt32LittleEndian();
                offset = _stream.Position;
                if (size > _length - offset)
                    throw InvalidArchive("dimensione del file oltre i dati disponibili");

                _stream.Position += size;
                totalSize = checked(totalSize + size);
            }

            entries.Add(new FpkEntry(type == (byte)'0', directory, name, offset, size));
        }

        return new FpkMeta(shortName, longName, author, rootPath, totalSize, entries);
    }

    /// <summary>Extract a file from the archive to a stream.</summary>
    public void ExtractFile(FpkEntry entry, Stream output)
    {
        if (entry.IsDirectory)
            throw new InvalidOperationException("Cannot extract a directory.");
        if (entry.Offset < 0 || entry.Size < 0 || entry.Offset > _length || entry.Size > _length - entry.Offset)
            throw new ArgumentException("La voce è fuori dai limiti dell'archivio FPK.", nameof(entry));

        _stream.Position = entry.Offset;
        var buffer = new byte[CopyBufferSize];
        var remaining = entry.Size;
        while (remaining > 0)
        {
            var chunkLength = (int)Math.Min(buffer.Length, remaining);
            ReadExactly(buffer.AsSpan(0, chunkLength));
            output.Write(buffer, 0, chunkLength);
            remaining -= chunkLength;
        }
    }

    private string ReadFixedString(int length) => Encoding.ASCII.GetString(ReadExactBytes(length)).TrimEnd('\0');

    private string ReadLenString()
    {
        var length = ReadByteOrThrow();
        return ReadFixedString(length);
    }

    private byte[] ReadExactBytes(int length)
    {
        var bytes = new byte[length];
        ReadExactly(bytes);
        return bytes;
    }

    private void ReadExactly(Span<byte> buffer)
    {
        var position = _stream.Position;
        if (position < 0 || position > _length || buffer.Length > _length - position)
            throw InvalidArchive("il file è troncato");

        var read = 0;
        while (read < buffer.Length)
        {
            var count = _stream.Read(buffer[read..]);
            if (count == 0)
                throw InvalidArchive("il file è troncato");
            read += count;
        }
    }

    private byte ReadByteOrThrow()
    {
        if (_stream.Position < 0 || _stream.Position >= _length)
            throw InvalidArchive("il file è troncato");

        var value = _stream.ReadByte();
        if (value < 0)
            throw InvalidArchive("il file è troncato");
        return (byte)value;
    }

    private uint ReadUInt32LittleEndian()
    {
        Span<byte> bytes = stackalloc byte[EntryCountLength];
        ReadExactly(bytes);
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
    }

    private static bool ContainsUnsafePathText(string value)
    {
        if (value.IndexOf('\0') >= 0 || value.Any(char.IsControl))
            return true;

        return value.Split('/', '\\').Any(segment => segment == "..");
    }

    private static InvalidDataException InvalidArchive(string detail) => new($"File FPK non valido: {detail}.");

    public void Dispose() => _stream.Dispose();
}
