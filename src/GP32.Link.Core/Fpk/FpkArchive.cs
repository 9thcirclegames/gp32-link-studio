using System.Text;

namespace GP32.Link.Core.Fpk;

/// <summary>A single file or directory inside an FPK archive.</summary>
public record FpkEntry(bool IsDirectory, string Directory, string Name, long Offset, long Size);

/// <summary>Metadata of an FPK package.</summary>
public record FpkMeta(string ShortName, string LongName, string Author, string RootPath, uint TotalSize, List<FpkEntry> Entries);

/// <summary>
/// Reader for GP32 .fpk package archives.
/// Ported from fpk.c (original by Patrick Mauritz, 2004).
/// FPK magic: "GPKG\0\0\0\0" at offset 0.
/// </summary>
public sealed class FpkArchive : IDisposable
{
    private static readonly byte[] Magic = "GPKG\0\0\0\0"u8.ToArray();

    private readonly FileStream _stream;
    private readonly BinaryReader _reader;

    public FpkArchive(string path)
    {
        _stream = File.OpenRead(path);
        _reader = new BinaryReader(_stream, Encoding.ASCII);

        // Verify magic
        var magic = _reader.ReadBytes(8);
        if (!magic.AsSpan().SequenceEqual(Magic))
        {
            Dispose();
            throw new InvalidDataException("File FPK non valido: magic 'GPKG' non trovato.");
        }
    }

    /// <summary>Read FPK metadata (header at offset 8).</summary>
    public FpkMeta ReadMeta()
    {
        _stream.Seek(8, SeekOrigin.Begin);

        var shortName = ReadFixedString(13);
        var longName  = ReadFixedString(64);
        var author    = ReadFixedString(36);

        int rootLen = _reader.ReadByte();
        _reader.ReadByte(); // skip
        var rootPath = ReadFixedString(rootLen);

        // Directory entries start at offset 136
        _stream.Seek(136, SeekOrigin.Begin);
        uint count = ReadLE32();

        var entries = new List<FpkEntry>((int)count);
        uint totalSize = 0;

        for (int i = 0; i < count; i++)
        {
            byte type = _reader.ReadByte();
            if (type == (byte)'2') break; // terminator

            string dir = ReadLenString();
            string name = ReadLenString();

            long offset = 0, size = 0;
            if (type == (byte)'0') // directory
            {
                offset = 0;
            }
            else if (type == (byte)'1') // file
            {
                size = ReadLE32();
                offset = _stream.Position;
                _stream.Seek(size, SeekOrigin.Current);
                totalSize += (uint)size;
            }

            entries.Add(new FpkEntry(type == (byte)'0', dir, name, offset, size));
        }

        return new FpkMeta(shortName, longName, author, rootPath, totalSize, entries);
    }

    /// <summary>Extract a file from the archive to a stream.</summary>
    public void ExtractFile(FpkEntry entry, Stream output)
    {
        if (entry.IsDirectory)
            throw new InvalidOperationException("Cannot extract a directory.");

        _stream.Seek(entry.Offset, SeekOrigin.Begin);
        var buffer = _reader.ReadBytes((int)entry.Size);
        output.Write(buffer, 0, buffer.Length);
    }

    private string ReadFixedString(int len)
    {
        var bytes = _reader.ReadBytes(len);
        return Encoding.ASCII.GetString(bytes).TrimEnd('\0');
    }

    private string ReadLenString()
    {
        int len = _reader.ReadByte();
        return ReadFixedString(len);
    }

    private uint ReadLE32()
    {
        var b = _reader.ReadBytes(4);
        return (uint)(b[0] | (b[1] << 8) | (b[2] << 16) | (b[3] << 24));
    }

    public void Dispose()
    {
        _reader.Dispose();
        _stream.Dispose();
    }
}
