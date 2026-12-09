using System.Buffers.Binary;
using System.Text;
using GP32.Link.Core.Fpk;
using Xunit;

namespace GP32.Link.Tests;

public sealed class FpkArchiveFuzzTests
{
    [Fact]
    public void ReadMeta_FixedSeedMutationsOnlyReturnDataErrorsOrValidMetadata()
    {
        using var tempDir = new TempDir();
        var path = tempDir.Write("mutated.fpk", BuildArchive());
        var valid = File.ReadAllBytes(path);
        var random = new Random(20261209);

        for (var index = 0; index < 2_000; index++)
        {
            var mutated = (byte[])valid.Clone();
            if ((index & 1) == 0)
            {
                var byteIndex = random.Next(mutated.Length);
                mutated[byteIndex] ^= (byte)(1 << random.Next(8));
            }
            else
            {
                mutated = mutated[..random.Next(mutated.Length)];
            }

            File.WriteAllBytes(path, mutated);
            var exception = Record.Exception(() =>
            {
                using var archive = new FpkArchive(path);
                archive.ReadMeta();
            });

            Assert.True(exception is null or InvalidDataException,
                $"Mutation {index} escaped as {exception?.GetType().FullName}: {exception?.Message}");
        }
    }

    private static byte[] BuildArchive()
    {
        var header = new byte[140];
        "GPKG\0\0\0\0"u8.CopyTo(header);
        header[121] = 4;
        Encoding.ASCII.GetBytes("gp:\\").CopyTo(header, 123);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(136, 4), 1);

        using var archive = new MemoryStream();
        archive.Write(header);
        archive.WriteByte((byte)'1');
        archive.WriteByte(0); // directory length
        archive.WriteByte(4);
        archive.Write("GAME"u8);
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, 4);
        archive.Write(size);
        archive.Write([1, 2, 3, 4]);
        return archive.ToArray();
    }
}
