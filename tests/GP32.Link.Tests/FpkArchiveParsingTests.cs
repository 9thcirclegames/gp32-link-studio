using System.Buffers.Binary;
using System.Text;
using GP32.Link.Core.Fpk;
using Xunit;

namespace GP32.Link.Tests;

public class FpkArchiveParsingTests
{
    [Fact]
    public void ReadMeta_ValidArchive_ReturnsMetadataAndEntries()
    {
        var archiveBytes = BuildArchive(
        [
            new FixtureEntry((byte)'0', "", "folder", []),
            new FixtureEntry((byte)'1', "folder", "game.bin", [1, 2, 3, 4, 5])
        ], rootPath: "gp:\\game");
        using var tempDir = new TempDir();
        var path = tempDir.Write("valid.fpk", archiveBytes);
        using var archive = new FpkArchive(path);

        var meta = archive.ReadMeta();

        Assert.Equal("Short name", meta.ShortName);
        Assert.Equal("Long package name", meta.LongName);
        Assert.Equal("Test author", meta.Author);
        Assert.Equal("gp:\\game", meta.RootPath);
        Assert.Equal(5L, (long)meta.TotalSize);
        Assert.Collection(meta.Entries,
            directory =>
            {
                Assert.True(directory.IsDirectory);
                Assert.Equal("", directory.Directory);
                Assert.Equal("folder", directory.Name);
            },
            file =>
            {
                Assert.False(file.IsDirectory);
                Assert.Equal("folder", file.Directory);
                Assert.Equal("game.bin", file.Name);
                Assert.Equal(5L, file.Size);
            });
    }

    [Fact]
    public void ExtractFile_ReturnsTheEntryBytes()
    {
        var payload = new byte[] { 1, 2, 3, 4, 5 };
        using var tempDir = new TempDir();
        var path = tempDir.Write("payload.fpk", BuildArchive([new FixtureEntry((byte)'1', "", "game.bin", payload)]));
        using var archive = new FpkArchive(path);
        var entry = Assert.Single(archive.ReadMeta().Entries);
        using var output = new MemoryStream();

        archive.ExtractFile(entry, output);

        Assert.Equal(payload, output.ToArray());
    }

    [Fact]
    public void ExtractFile_EmptyFile_WritesNothing()
    {
        using var tempDir = new TempDir();
        var path = tempDir.Write("empty.fpk", BuildArchive([new FixtureEntry((byte)'1', "", "empty.bin", [])]));
        using var archive = new FpkArchive(path);
        var entry = Assert.Single(archive.ReadMeta().Entries);
        using var output = new MemoryStream();

        archive.ExtractFile(entry, output);

        Assert.Empty(output.ToArray());
    }

    [Fact]
    public void ExtractFile_Directory_Throws()
    {
        using var tempDir = new TempDir();
        var path = tempDir.Write("directory.fpk", BuildArchive([new FixtureEntry((byte)'0', "", "folder", [])]));
        using var archive = new FpkArchive(path);
        var entry = Assert.Single(archive.ReadMeta().Entries);

        Assert.Throws<InvalidOperationException>(() => archive.ExtractFile(entry, new MemoryStream()));
    }

    [Fact]
    public void Constructor_FileShorterThanTheMagic_ThrowsInvalidData()
    {
        using var tempDir = new TempDir();
        var path = tempDir.Write("short.fpk", [0x47, 0x50, 0x4B, 0x47, 0, 0, 0]);

        Assert.Throws<InvalidDataException>(() => new FpkArchive(path));

        File.Delete(path);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(0xFFFFFFFFu)]
    [InlineData(0x7FFFFFFFu)]
    public void ReadMeta_EntryCountBeyondWhatTheFileCanHold_ThrowsInvalidData(uint count)
    {
        using var tempDir = new TempDir();
        var path = tempDir.Write("count.fpk", BuildArchive([], declaredCount: count));
        using var archive = new FpkArchive(path);

        Assert.Throws<InvalidDataException>(() => archive.ReadMeta());
    }

    [Fact]
    public void ReadMeta_MoreEntriesThanTheCap_ThrowsInvalidData()
    {
        using var tempDir = new TempDir();
        var path = tempDir.Write("many-entries.fpk", BuildArchive([], declaredCount: 100_001, trailingBytes: 100_000));
        using var archive = new FpkArchive(path);

        Assert.Throws<InvalidDataException>(() => archive.ReadMeta());
    }

    [Fact]
    public void ReadMeta_FileEntryLargerThanTheRemainingBytes_ThrowsInvalidData()
    {
        foreach (var declaredSize in new uint[] { 0xFFFFFFF0u, 4u })
        {
            using var tempDir = new TempDir();
            var path = tempDir.Write("oversized-entry.fpk", BuildArchive(
                [new FixtureEntry((byte)'1', "", "large.bin", [1, 2, 3], declaredSize)]));
            using var archive = new FpkArchive(path);

            Assert.Throws<InvalidDataException>(() => archive.ReadMeta());
        }
    }

    [Fact]
    public void ReadMeta_ArchiveCutAtAnyLength_OnlyEverThrowsInvalidData()
    {
        var validArchive = BuildArchive([new FixtureEntry((byte)'1', "", "game.bin", [1, 2, 3, 4, 5, 6, 7])]);
        using var tempDir = new TempDir();

        for (var prefixLength = 0; prefixLength < validArchive.Length; prefixLength++)
        {
            var path = tempDir.Write($"prefix-{prefixLength}.fpk", validArchive[..prefixLength]);
            Assert.Throws<InvalidDataException>(() =>
            {
                using var archive = new FpkArchive(path);
                archive.ReadMeta();
            });
        }
    }

    [Fact]
    public void ReadMeta_UnknownEntryType_ThrowsInvalidData()
    {
        using var tempDir = new TempDir();
        var path = tempDir.Write("unknown-type.fpk", BuildArchive([new FixtureEntry((byte)'3', "", "unknown", [])]));
        using var archive = new FpkArchive(path);

        Assert.Throws<InvalidDataException>(() => archive.ReadMeta());
    }

    [Theory]
    [InlineData(true, @"..\x")]
    [InlineData(true, "a/../b")]
    [InlineData(true, "..")]
    [InlineData(false, @"..\x")]
    [InlineData(false, "a/../b")]
    [InlineData(false, "..")]
    [InlineData(true, "bad\u0001name")]
    [InlineData(false, "bad\u0001name")]
    [InlineData(true, "bad\0name")]
    [InlineData(false, "bad\0name")]
    public void ReadMeta_EntryNamesWithTraversalOrControlCharacters_ThrowInvalidData(bool inDirectory, string value)
    {
        var entry = inDirectory
            ? new FixtureEntry((byte)'0', value, "safe", [])
            : new FixtureEntry((byte)'0', "safe", value, []);
        using var tempDir = new TempDir();
        var path = tempDir.Write("unsafe-name.fpk", BuildArchive([entry]));
        using var archive = new FpkArchive(path);

        Assert.Throws<InvalidDataException>(() => archive.ReadMeta());
    }

    [Fact]
    public void ReadMeta_RootLengthBeyondTheField_IsClamped()
    {
        using var tempDir = new TempDir();
        var path = tempDir.Write("long-root.fpk", BuildArchive([], rootLength: byte.MaxValue, rootPath: "abcdefghijklmn"));
        using var archive = new FpkArchive(path);

        var meta = archive.ReadMeta();

        Assert.Equal("abcdefghijklm", meta.RootPath);
        Assert.True(meta.RootPath.Length <= 13);
    }

    [Fact]
    public void ReadMeta_TotalSizeIsTheSumOfFileSizes()
    {
        using var tempDir = new TempDir();
        var path = tempDir.Write("total-size.fpk", BuildArchive(
        [
            new FixtureEntry((byte)'1', "", "first.bin", [1, 2, 3]),
            new FixtureEntry((byte)'0', "", "folder", []),
            new FixtureEntry((byte)'1', "", "second.bin", [4, 5])
        ]));
        using var archive = new FpkArchive(path);

        var meta = archive.ReadMeta();

        Assert.Equal(5L, (long)meta.TotalSize);
    }

    [Fact]
    public void ExtractFile_EntryOutsideTheArchive_Throws()
    {
        using var tempDir = new TempDir();
        var archiveBytes = BuildArchive([new FixtureEntry((byte)'1', "", "game.bin", [1, 2, 3])]);
        var path = tempDir.Write("outside.fpk", archiveBytes);
        using var archive = new FpkArchive(path);

        Assert.Throws<ArgumentException>(() => archive.ExtractFile(new FpkEntry(false, "", "negative.bin", -1, 0), new MemoryStream()));
        Assert.Throws<ArgumentException>(() => archive.ExtractFile(new FpkEntry(false, "", "outside.bin", archiveBytes.Length - 1, 100_000), new MemoryStream()));
    }

    private static byte[] BuildArchive(
        FixtureEntry[] entries,
        uint? declaredCount = null,
        byte? rootLength = null,
        string rootPath = "gp:\\",
        int trailingBytes = 0)
    {
        var bytes = new byte[140];
        "GPKG\0\0\0\0"u8.CopyTo(bytes);
        Encoding.ASCII.GetBytes("Short name").CopyTo(bytes, 8);
        Encoding.ASCII.GetBytes("Long package name").CopyTo(bytes, 21);
        Encoding.ASCII.GetBytes("Test author").CopyTo(bytes, 85);
        var rootBytes = Encoding.ASCII.GetBytes(rootPath);
        bytes[121] = rootLength ?? (byte)Math.Min(rootBytes.Length, 13);
        bytes[122] = 0;
        rootBytes.AsSpan(0, Math.Min(rootBytes.Length, 13)).CopyTo(bytes.AsSpan(123, 13));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(136, 4), declaredCount ?? (uint)entries.Length);

        using var output = new MemoryStream();
        var size = new byte[4];
        output.Write(bytes);
        foreach (var entry in entries)
        {
            output.WriteByte(entry.Type);
            WriteLengthPrefixedString(output, entry.Directory);
            WriteLengthPrefixedString(output, entry.Name);
            if (entry.Type == (byte)'1')
            {
                BinaryPrimitives.WriteUInt32LittleEndian(size, entry.DeclaredSize ?? (uint)entry.Data.Length);
                output.Write(size);
                output.Write(entry.Data);
            }
        }

        if (trailingBytes > 0)
            output.Write(new byte[trailingBytes]);
        return output.ToArray();
    }

    private static void WriteLengthPrefixedString(Stream output, string value)
    {
        var encoded = Encoding.ASCII.GetBytes(value);
        output.WriteByte((byte)encoded.Length);
        output.Write(encoded);
    }

    private sealed record FixtureEntry(byte Type, string Directory, string Name, byte[] Data, uint? DeclaredSize = null);
}
