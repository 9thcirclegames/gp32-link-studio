using GP32.Link.Core.Fpk;
using GP32.Link.Core.Fxe;
using GP32.Link.Core.Protocol;
using Xunit;

namespace GP32.Link.Tests;

public class ProtocolTests
{
    [Fact]
    public void SplitGpPath_RootFile_ReturnsNullDir()
    {
        // "gp:\FILE" → dir part is "gp:" which must normalize to root (null), not "gp:\gp:"
        var (dir, name) = Gp32Protocol.SplitGpPath(@"gp:\DONKEY~1.7Z");
        Assert.Null(dir);
        Assert.Equal("DONKEY~1.7Z", name);
    }

    [Fact]
    public void SplitGpPath_SubdirFile_ReturnsDir()
    {
        var (dir, name) = Gp32Protocol.SplitGpPath(@"gp:\gpmm\gpmm.fxe");
        Assert.Equal(@"gp:\gpmm", dir);
        Assert.Equal("gpmm.fxe", name);
    }

    [Fact]
    public void SplitGpPath_NoSeparator_ReturnsNullDir()
    {
        var (dir, name) = Gp32Protocol.SplitGpPath("file.txt");
        Assert.Null(dir);
        Assert.Equal("file.txt", name);
    }

    [Fact]
    public void MkGpPath_NullPath_ReturnsRoot()
    {
        // Original mk_gppath(NULL) returns lowercase "gp:\"
        Assert.Equal(@"gp:\", Gp32Protocol.MkGpPath(null, false));
        Assert.Equal(@"gp:\", Gp32Protocol.MkGpPath("", true));
    }

    [Fact]
    public void MkGpPath_UnixStyle_GeneratesLowercasePrefix()
    {
        // Original snprintf("gp:\\%s") generates lowercase prefix, preserves rest as-is
        Assert.Equal(@"gp:\gp32\games", Gp32Protocol.MkGpPath("/gp32/games", false));
        Assert.Equal(@"gp:\gp32\games\", Gp32Protocol.MkGpPath("/gp32/games", true));
    }

    [Fact]
    public void MkGpPath_AlreadyGpFormat_PreservesCaseSensitive()
    {
        // Original strncmp(directory, "gp:\\", 4) is case-sensitive: lowercase preserved as-is
        Assert.Equal(@"gp:\test", Gp32Protocol.MkGpPath(@"gp:\test", false));
        Assert.Equal(@"gp:\test\", Gp32Protocol.MkGpPath(@"gp:\test", true));
        // Uppercase "GP:\" does NOT match strncmp("gp:\\",4) → falls through to prefix generation
        Assert.Equal(@"gp:\GP:\TEST", Gp32Protocol.MkGpPath(@"GP:\TEST", false));
    }

    [Fact]
    public void UsbIdentity_HasCorrectVidPid()
    {
        Assert.Equal(0x0EB6, Gp32UsbIdentity.VendorId);
        Assert.Equal(0x3232, Gp32UsbIdentity.ProductId);
        Assert.Equal(0x03, Gp32UsbIdentity.EndpointOut);
        Assert.Equal(0x81, Gp32UsbIdentity.EndpointIn);
        Assert.Equal(0x100, Gp32UsbIdentity.PacketSize);
    }

    [Theory]
    [InlineData(Gp32Command.EndLinkMode, 0x10)]
    [InlineData(Gp32Command.GetSmcInfo, 0x20)]
    [InlineData(Gp32Command.GetFile, 0x70)]
    [InlineData(Gp32Command.PutInit, 0xD0)]
    [InlineData(Gp32Command.RunExe, 0xEE)]
    public void CommandValues_MatchOriginal(Gp32Command cmd, byte expected)
    {
        Assert.Equal(expected, (byte)cmd);
    }
}

public class FxeDecryptTests
{
    [Fact]
    public void Decrypt_NonFxeFile_ReturnsOriginal()
    {
        var data = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 };
        var result = FxeDecrypt.Decrypt(data, out int size);
        Assert.Equal(data.Length, size);
        Assert.Equal(data, result);
    }

    [Fact]
    public void Decrypt_EncryptedFxe_DecryptsPayload()
    {
        // Build a minimal encrypted FXE: "fxe " magic + size + key + encrypted payload
        var payload = new byte[] { 0xAA, 0xBB, 0xCC, 0xDD };
        var key = new byte[] { 0x11, 0x22 };

        // Encrypt: XOR payload with repeating key
        var encrypted = new byte[payload.Length];
        for (int i = 0; i < payload.Length; i++)
            encrypted[i] = (byte)(payload[i] ^ key[i % key.Length]);

        // Build file: magic(4) + padding to 0x45C + size(4) + keysize(4) + key^0xFF + encrypted
        var file = new byte[0x464 + key.Length + encrypted.Length];
        file[0] = (byte)'f'; file[1] = (byte)'x'; file[2] = (byte)'e'; file[3] = (byte)' ';
        BitConverter.GetBytes(payload.Length).CopyTo(file, 0x45C);
        BitConverter.GetBytes(key.Length).CopyTo(file, 0x460);
        for (int i = 0; i < key.Length; i++)
            file[0x464 + i] = (byte)(key[i] ^ 0xFF);
        encrypted.CopyTo(file, 0x464 + key.Length);

        var result = FxeDecrypt.Decrypt(file, out int size);
        Assert.Equal(payload.Length, size);
        Assert.Equal(payload, result);
    }
}

public class FpkArchiveTests
{
    [Fact]
    public void Constructor_InvalidMagic_Throws()
    {
        var tmp = Path.GetTempFileName();
        File.WriteAllBytes(tmp, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07 });
        Assert.Throws<InvalidDataException>(() => new FpkArchive(tmp));
        File.Delete(tmp);
    }
}
