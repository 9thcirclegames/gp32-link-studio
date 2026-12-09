using GP32.Link.Core.Fxe;
using Xunit;

namespace GP32.Link.Tests;

internal static class FxeFixture
{
    public static byte[] Icon(int seed = 1)
    {
        var icon = new byte[FxeLayout.IconLength];
        for (var i = 0; i < icon.Length; i++)
            icon[i] = (byte)((i * 7 + seed) & 0xFF);
        return icon;
    }

    /// <summary>Builds an .fxe by the documented layout. <paramref name="key"/> is the effective key (before the 0xFF flip).</summary>
    public static byte[] Build(
        string title = "Demo Game",
        string author = "Someone",
        byte[]? icon = null,
        byte[]? payload = null,
        byte[]? key = null,
        string reserved = "**StoneCracker**",
        byte[]? titleBytes = null)
    {
        payload ??= [1, 2, 3, 4, 5, 250];
        key ??= [0, 0, 0, 0];
        icon ??= Icon();

        var file = new byte[FxeLayout.HeaderSize + key.Length + payload.Length];
        "fxe "u8.CopyTo(file);
        BitConverter.GetBytes(file.Length).CopyTo(file, 4);
        BitConverter.GetBytes(0x454).CopyTo(file, FxeLayout.InfoSizePos);
        (titleBytes ?? System.Text.Encoding.Latin1.GetBytes(title)).CopyTo(file, FxeLayout.TitlePos);
        System.Text.Encoding.Latin1.GetBytes(author).CopyTo(file, FxeLayout.AuthorPos);
        System.Text.Encoding.ASCII.GetBytes(reserved).CopyTo(file, FxeLayout.ReservedPos);
        icon.CopyTo(file, FxeLayout.IconPos);
        BitConverter.GetBytes(payload.Length).CopyTo(file, FxeLayout.PayloadSizePos);
        BitConverter.GetBytes(key.Length).CopyTo(file, FxeLayout.KeySizePos);
        for (var i = 0; i < key.Length; i++)
            file[FxeLayout.HeaderSize + i] = (byte)(key[i] ^ 0xFF);
        for (var i = 0; i < payload.Length; i++)
            file[FxeLayout.HeaderSize + key.Length + i] = (byte)(payload[i] ^ key[i % key.Length]);
        return file;
    }

    public static byte[] Crunched(string magic = "FXP3") =>
        [.. System.Text.Encoding.ASCII.GetBytes(magic), 9, 8, 7, 6, 5, 4, 3, 2];

    public static byte[] Plain() => [.. "GPAC"u8.ToArray(), 1, 2, 3, 4, 5, 6, 7, 8];
}

internal sealed class TempDir : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "gp32-fxe-tests", Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Root);

    public string Write(string name, byte[] data)
    {
        var path = Path.Combine(Root, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

public class FxeHeaderTests
{
    [Fact]
    public void Layout_MatchesTheDocumentedOffsets()
    {
        Assert.Equal(1124, FxeLayout.HeaderSize);
        Assert.Equal((12, 44, 76, 92), (FxeLayout.TitlePos, FxeLayout.AuthorPos, FxeLayout.ReservedPos, FxeLayout.IconPos));
        Assert.Equal((1116, 1120), (FxeLayout.PayloadSizePos, FxeLayout.KeySizePos));
        Assert.Equal((12, 1116), (FxeLayout.EditableStart, FxeLayout.EditableEnd));
    }

    [Fact]
    public void Parse_TooShort_Throws()
    {
        var ex = Assert.Throws<FxeException>(() => FxeHeader.Parse(new byte[FxeLayout.HeaderSize - 1]));
        Assert.Equal(FxeProblem.TooShort, ex.Problem);
    }

    [Fact]
    public void Parse_BadSignature_Throws()
    {
        var data = FxeFixture.Build();
        data[0] = (byte)'g';
        var ex = Assert.Throws<FxeException>(() => FxeHeader.Parse(data));
        Assert.Equal(FxeProblem.BadSignature, ex.Problem);
    }

    [Fact]
    public void Parse_ReadsDocumentedFields()
    {
        var icon = FxeFixture.Icon(9);
        var data = FxeFixture.Build("Title X", "Author Y", icon, key: [1, 2, 3]);

        var header = FxeHeader.Parse(data);

        Assert.Equal("Title X", header.Title);
        Assert.Equal("Author Y", header.Author);
        Assert.Equal("**StoneCracker**", header.ReservedText);
        Assert.Equal(icon, header.Icon.ToArray());
        Assert.Equal(0x454, header.InfoSize);
        Assert.Equal(data.Length, header.DeclaredTotal);
        Assert.Equal(6, header.PayloadSize);
        Assert.Equal(3, header.KeySize);
    }

    [Fact]
    public void Parse_FullWidthTitle_HasNoTerminatorAndIsReadWhole()
    {
        var title = new string('A', FxeLayout.NameLength);
        var header = FxeHeader.Parse(FxeFixture.Build(title, "B"));
        Assert.Equal(title, header.Title);
        Assert.Equal("B", header.Author);
    }

    [Fact]
    public void ReservedText_NonPrintable_IsHex()
    {
        var data = FxeFixture.Build(reserved: "");
        data[FxeLayout.ReservedPos] = 0x01;
        Assert.Equal("01000000000000000000000000000000", FxeHeader.Parse(data).ReservedText);
    }

    [Fact]
    public void ReservedText_AllZero_IsEmpty()
    {
        Assert.Equal("", FxeHeader.Parse(FxeFixture.Build(reserved: "")).ReservedText);
    }

    [Fact]
    public void CheckSizes_AcceptsTrailingBytes_AndRejectsBrokenSizes()
    {
        var data = FxeFixture.Build();
        var header = FxeHeader.Parse(data);
        Assert.Equal(FxeProblem.None, header.CheckSizes(data.Length));
        Assert.Equal(FxeProblem.None, header.CheckSizes(data.Length + 100));
        Assert.Equal(FxeProblem.InvalidSizes, header.CheckSizes(data.Length - 1));

        var zeroKey = (byte[])data.Clone();
        BitConverter.GetBytes(0).CopyTo(zeroKey, FxeLayout.KeySizePos);
        Assert.Equal(FxeProblem.InvalidSizes, FxeHeader.Parse(zeroKey).CheckSizes(zeroKey.Length));

        var negativePayload = (byte[])data.Clone();
        BitConverter.GetBytes(-1).CopyTo(negativePayload, FxeLayout.PayloadSizePos);
        Assert.Equal(FxeProblem.InvalidSizes, FxeHeader.Parse(negativePayload).CheckSizes(negativePayload.Length));

        var hugeKey = (byte[])data.Clone();
        BitConverter.GetBytes(int.MaxValue).CopyTo(hugeKey, FxeLayout.KeySizePos);
        Assert.Equal(FxeProblem.InvalidSizes, FxeHeader.Parse(hugeKey).CheckSizes(hugeKey.Length));
    }
}

public class FxeReaderTests
{
    public static TheoryData<string, byte[], byte[], FxePayloadKind, string?> Payloads => new()
    {
        { "FXP3, key 4xFF", FxeFixture.Crunched("FXP3"), [0, 0, 0, 0], FxePayloadKind.Crunched, "FXP3" },
        { "FXP0, key 1 byte", FxeFixture.Crunched("FXP0"), [0x5A], FxePayloadKind.Crunched, "FXP0" },
        { "FXP2, key 3 bytes", FxeFixture.Crunched("FXP2"), [1, 2, 3], FxePayloadKind.Crunched, "FXP2" },
        { "GPA, key 5 bytes", FxeFixture.Plain(), [9, 8, 7, 6, 5], FxePayloadKind.NotCrunched, null },
        { "GXB header, key 4 bytes", [0x0E, 0x00, 0x00, 0xEA, 1, 2, 3, 4, 5, 6, 7, 8], [0, 0, 0, 0], FxePayloadKind.NotCrunched, null },
        { "GXB header, key 3 bytes", [0x0E, 0x00, 0x00, 0xEA, 1, 2, 3, 4, 5, 6, 7, 8], [0x12, 0x34, 0x56], FxePayloadKind.NotCrunched, null },
        { "too short", [1, 2, 3], [0, 0, 0, 0], FxePayloadKind.Unknown, null },
        { "unknown FXP variant", FxeFixture.Crunched("FXP9"), [0, 0, 0, 0], FxePayloadKind.Unknown, null },
        { "unknown signature", [0xEA, 0, 0, 0x18, 1, 2, 3, 4], [7], FxePayloadKind.Unknown, null },
    };

    [Theory]
    [MemberData(nameof(Payloads))]
    public void Inspect_ClassifiesPayload(string label, byte[] payload, byte[] key, FxePayloadKind kind, string? tag)
    {
        using var dir = new TempDir();
        var path = dir.Write("a.fxe", FxeFixture.Build(payload: payload, key: key));

        var inspection = FxeReader.Inspect(path);

        Assert.True(inspection.IsConsistent, label);
        Assert.Equal(kind, inspection.PayloadKind);
        Assert.Equal(tag, inspection.PayloadTag);
    }

    [Fact]
    public void Inspect_InconsistentSizes_ReportsProblemAndStillReadsHeader()
    {
        using var dir = new TempDir();
        var data = FxeFixture.Build(title: "Broken");
        var path = dir.Write("a.fxe", data[..^3]);

        var inspection = FxeReader.Inspect(path);

        Assert.Equal(FxeProblem.InvalidSizes, inspection.Problem);
        Assert.False(inspection.IsConsistent);
        Assert.Equal(FxePayloadKind.Unknown, inspection.PayloadKind);
        Assert.Equal("Broken", inspection.Header.Title);
    }

    [Fact]
    public void ReadHeader_MissingFile_ReportsReadFailed()
    {
        using var dir = new TempDir();
        var ex = Assert.Throws<FxeException>(() => FxeReader.ReadHeader(Path.Combine(dir.Root, "nope.fxe")));
        Assert.Equal(FxeProblem.ReadFailed, ex.Problem);
    }

    [Fact]
    public void ReadHeader_ShortFile_ReportsTooShort()
    {
        using var dir = new TempDir();
        var path = dir.Write("a.fxe", new byte[100]);
        Assert.Equal(FxeProblem.TooShort, Assert.Throws<FxeException>(() => FxeReader.ReadHeader(path)).Problem);
    }

    [Fact]
    public void ReadHeader_WorksWhileAnotherHandleHoldsTheFileOpen()
    {
        using var dir = new TempDir();
        var path = dir.Write("a.fxe", FxeFixture.Build(title: "Open"));
        using var other = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        Assert.Equal("Open", FxeReader.ReadHeader(path).Title);
    }
}

public class FxeIconTests
{
    [Fact]
    public void Palette_MatchesTheKnownGp32Entries()
    {
        var p = FxeIcon.Palette;
        Assert.Equal(768, p.Length);
        Assert.Equal((0, 127, 84), (p[17 * 3], p[17 * 3 + 1], p[17 * 3 + 2]));
        Assert.Equal((255, 255, 255), (p[255 * 3], p[255 * 3 + 1], p[255 * 3 + 2]));
    }

    [Fact]
    public void RawLayout_IsColumnMajorBottomUp()
    {
        var indexed = new byte[FxeIcon.RawLength];
        indexed[0 * 32 + 0] = 11;   // top-left
        indexed[2 * 32 + 5] = 77;   // row 2, column 5
        indexed[31 * 32 + 31] = 99; // bottom-right

        var raw = FxeIcon.IndexedToRaw(indexed);

        Assert.Equal(11, raw[0 * 32 + 31]);
        Assert.Equal(77, raw[5 * 32 + 29]);
        Assert.Equal(99, raw[31 * 32 + 0]);
        Assert.Equal(indexed, FxeIcon.RawToIndexed(raw));
    }

    [Fact]
    public void RawToIndexed_And_IndexedToRaw_AreInverse()
    {
        var raw = FxeFixture.Icon(3);
        Assert.Equal(raw, FxeIcon.IndexedToRaw(FxeIcon.RawToIndexed(raw)));
    }

    [Fact]
    public void ToBgra32_UsesPaletteColoursAndFullAlpha()
    {
        var indexed = new byte[FxeIcon.RawLength];
        indexed[0] = 17;
        var bgra = FxeIcon.ToBgra32(FxeIcon.IndexedToRaw(indexed));

        Assert.Equal(FxeIcon.BgraLength, bgra.Length);
        Assert.Equal(new byte[] { 84, 127, 0, 255 }, bgra[..4]);
    }

    [Fact]
    public void NearestIndex_ForEveryPaletteColour_ReturnsThatColour()
    {
        var p = FxeIcon.Palette.ToArray();
        for (var i = 0; i < 256; i++)
        {
            var found = FxeIcon.NearestIndex(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]);
            Assert.Equal((p[i * 3], p[i * 3 + 1], p[i * 3 + 2]), (p[found * 3], p[found * 3 + 1], p[found * 3 + 2]));
        }
    }

    [Fact]
    public void FromBgra32_PaletteColours_AreKeptExactly()
    {
        var p = FxeIcon.Palette.ToArray();
        var bgra = new byte[FxeIcon.BgraLength];
        for (var i = 0; i < FxeIcon.RawLength; i++)
        {
            var c = i % 256;
            bgra[i * 4] = p[c * 3 + 2];
            bgra[i * 4 + 1] = p[c * 3 + 1];
            bgra[i * 4 + 2] = p[c * 3];
            bgra[i * 4 + 3] = 255;
        }

        Assert.Equal(bgra, FxeIcon.ToBgra32(FxeIcon.FromBgra32(bgra)));
    }

    [Fact]
    public void FromBgra32_TransparentPixels_BecomeWhite()
    {
        var bgra = new byte[FxeIcon.BgraLength]; // all zero: transparent black
        var back = FxeIcon.ToBgra32(FxeIcon.FromBgra32(bgra));
        Assert.All(Enumerable.Range(0, FxeIcon.RawLength), i => Assert.Equal(new byte[] { 255, 255, 255, 255 }, back[(i * 4)..(i * 4 + 4)]));
    }

    [Fact]
    public void FromBgra32_HalfTransparentRed_IsComposedOverWhite()
    {
        var bgra = new byte[FxeIcon.BgraLength];
        bgra[2] = 255;
        bgra[3] = 128;
        var indexed = FxeIcon.RawToIndexed(FxeIcon.FromBgra32(bgra));
        Assert.Equal(FxeIcon.NearestIndex(255, 127, 127), indexed[0]);
    }

    [Fact]
    public void FromBgra32_WrongLength_Throws() =>
        Assert.Throws<ArgumentException>(() => FxeIcon.FromBgra32(new byte[16]));

    private static byte[] MakeBmp(byte[] indexedTopDown, int bpp = 8, int compression = 0, int width = 32, int height = 32,
        int colorsUsed = 0, Action<byte[]>? tweak = null)
    {
        var bmp = new byte[54 + 1024 + 1024];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2);
        BitConverter.GetBytes(54 + 1024).CopyTo(bmp, 10);
        BitConverter.GetBytes(40).CopyTo(bmp, 14);
        BitConverter.GetBytes(width).CopyTo(bmp, 18);
        BitConverter.GetBytes(height).CopyTo(bmp, 22);
        BitConverter.GetBytes((short)1).CopyTo(bmp, 26);
        BitConverter.GetBytes((short)bpp).CopyTo(bmp, 28);
        BitConverter.GetBytes(compression).CopyTo(bmp, 30);
        BitConverter.GetBytes(colorsUsed).CopyTo(bmp, 46);
        var p = FxeIcon.Palette.ToArray();
        for (var i = 0; i < 256; i++)
        {
            bmp[54 + i * 4] = p[i * 3 + 2];
            bmp[54 + i * 4 + 1] = p[i * 3 + 1];
            bmp[54 + i * 4 + 2] = p[i * 3];
        }

        for (var r = 0; r < 32; r++)
            for (var c = 0; c < 32; c++)
                bmp[54 + 1024 + r * 32 + c] = indexedTopDown[(31 - r) * 32 + c];
        tweak?.Invoke(bmp);
        return bmp;
    }

    private static byte[] Pattern()
    {
        var indexed = new byte[FxeIcon.RawLength];
        for (var i = 0; i < indexed.Length; i++)
            indexed[i] = (byte)(i % 200);
        return indexed;
    }

    [Fact]
    public void TryFromGp32Bmp_ExactFormat_CopiesIndicesWithoutLoss()
    {
        var indexed = Pattern();
        Assert.True(FxeIcon.TryFromGp32Bmp(MakeBmp(indexed), out var raw));
        Assert.Equal(FxeIcon.IndexedToRaw(indexed), raw);
    }

    [Fact]
    public void TryFromGp32Bmp_PaletteMismatchOnAUsedIndex_IsRefused()
    {
        var bmp = MakeBmp(Pattern(), tweak: b => b[54 + 5 * 4] ^= 0x40);
        Assert.False(FxeIcon.TryFromGp32Bmp(bmp, out _));
    }

    [Fact]
    public void TryFromGp32Bmp_PaletteMismatchOnAnUnusedIndex_IsAccepted()
    {
        var bmp = MakeBmp(Pattern(), tweak: b => b[54 + 250 * 4] ^= 0x40);
        Assert.True(FxeIcon.TryFromGp32Bmp(bmp, out _));
    }

    [Fact]
    public void TryFromGp32Bmp_OtherFormats_AreRefused()
    {
        var indexed = Pattern();
        Assert.False(FxeIcon.TryFromGp32Bmp(MakeBmp(indexed, bpp: 24), out _));
        Assert.False(FxeIcon.TryFromGp32Bmp(MakeBmp(indexed, compression: 1), out _));
        Assert.False(FxeIcon.TryFromGp32Bmp(MakeBmp(indexed, width: 31), out _));
        Assert.False(FxeIcon.TryFromGp32Bmp(MakeBmp(indexed, height: 64), out _));
        Assert.False(FxeIcon.TryFromGp32Bmp(MakeBmp(indexed, colorsUsed: 100), out _));
        Assert.False(FxeIcon.TryFromGp32Bmp(MakeBmp(indexed)[..1500], out _));
        Assert.False(FxeIcon.TryFromGp32Bmp(new byte[10], out _));
        Assert.False(FxeIcon.TryFromGp32Bmp(MakeBmp(indexed, tweak: b => b[0] = (byte)'X'), out _));
    }

    [Fact]
    public void Downscale2x_AveragesBlocks()
    {
        var bgra = new byte[4 * 4 * 4];
        for (var i = 0; i < 16; i++)
            bgra[i * 4 + 3] = 255;
        bgra[0] = 100; // top-left pixel blue channel; the other three of the block stay 0
        var half = FxeIcon.Downscale2x(bgra, 4);

        Assert.Equal(2 * 2 * 4, half.Length);
        Assert.Equal(25, half[0]);
        Assert.Equal(255, half[3]);
    }

    [Fact]
    public void UpscaleNearest_RepeatsEachPixel()
    {
        byte[] bgra = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        var big = FxeIcon.UpscaleNearest(bgra, 2, 2);

        Assert.Equal(4 * 4 * 4, big.Length);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, big[..4]);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, big[4..8]);
        Assert.Equal(new byte[] { 5, 6, 7, 8 }, big[8..12]);
        Assert.Equal(new byte[] { 13, 14, 15, 16 }, big[^4..]);
    }
}

public class FxeHeaderEditorTests
{
    public static TheoryData<string, byte[], byte[]> PayloadsAndKeys => new()
    {
        { "crunched, key 4xFF", FxeFixture.Crunched(), [0, 0, 0, 0] },
        { "crunched, key 3 random", FxeFixture.Crunched("FXP2"), [0x12, 0x34, 0x56] },
        { "plain, key 1 byte", FxeFixture.Plain(), [0x5A] },
        { "plain, key 4xFF", FxeFixture.Plain(), [0, 0, 0, 0] },
    };

    private static FxeSaveResult Apply(TempDir dir, string path, FxeHeaderEdit edit) =>
        FxeHeaderEditor.ApplyInPlace(path, edit, Path.Combine(dir.Root, "backups"));

    [Theory]
    [MemberData(nameof(PayloadsAndKeys))]
    public void Edit_NeverTouchesKeySizesReservedOrPayload(string label, byte[] payload, byte[] key)
    {
        using var dir = new TempDir();
        var before = FxeFixture.Build(payload: payload, key: key);
        var path = dir.Write("a.fxe", before);

        var result = Apply(dir, path, new FxeHeaderEdit("New title", "New author", FxeFixture.Icon(42)));

        var after = File.ReadAllBytes(path);
        Assert.Equal(FxeFields.Title | FxeFields.Author | FxeFields.Icon, result.Changed);
        Assert.True(before.Length == after.Length, label);
        // Literal offsets on purpose: the documented layout, not the constants under test.
        Assert.Equal(before[..12], after[..12]);
        Assert.Equal(before[76..92], after[76..92]);
        Assert.Equal(before[1116..], after[1116..]);

        var header = FxeHeader.Parse(after);
        Assert.Equal("New title", header.Title);
        Assert.Equal("New author", header.Author);
        Assert.Equal(FxeFixture.Icon(42), header.Icon.ToArray());

        var decrypted = FxeDecrypt.Decrypt((byte[])after.Clone(), out _);
        Assert.Equal(payload, decrypted);
    }

    [Fact]
    public void Edit_OnlyTitle_LeavesAuthorAndIconAlone()
    {
        using var dir = new TempDir();
        var before = FxeFixture.Build();
        var path = dir.Write("a.fxe", before);

        var result = Apply(dir, path, new FxeHeaderEdit("Changed"));

        var after = File.ReadAllBytes(path);
        Assert.Equal(FxeFields.Title, result.Changed);
        Assert.Equal(before[FxeLayout.AuthorPos..], after[FxeLayout.AuthorPos..]);
        Assert.Equal("Changed", FxeHeader.Parse(after).Title);
    }

    [Fact]
    public void Edit_OnlyAuthor_AndOnlyIcon_ReportTheRightFields()
    {
        using var dir = new TempDir();
        var path = dir.Write("a.fxe", FxeFixture.Build());

        Assert.Equal(FxeFields.Author, Apply(dir, path, new FxeHeaderEdit(Author: "Other")).Changed);
        Assert.Equal(FxeFields.Icon, Apply(dir, path, new FxeHeaderEdit(Icon: FxeFixture.Icon(77))).Changed);
        var header = FxeReader.ReadHeader(path);
        Assert.Equal("Other", header.Author);
        Assert.Equal(FxeFixture.Icon(77), header.Icon.ToArray());
    }

    [Fact]
    public void Edit_WithNothingChanged_WritesNothingAndMakesNoBackup()
    {
        using var dir = new TempDir();
        var before = FxeFixture.Build();
        var path = dir.Write("a.fxe", before);

        var result = Apply(dir, path, new FxeHeaderEdit("Demo Game", "Someone", FxeFixture.Icon()));

        Assert.Equal(FxeFields.None, result.Changed);
        Assert.Null(result.BackupPath);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(Directory.Exists(Path.Combine(dir.Root, "backups")));
    }

    [Fact]
    public void Edit_WritesABackupHoldingTheOriginalHeader()
    {
        using var dir = new TempDir();
        var before = FxeFixture.Build();
        var path = dir.Write("game.fxe", before);

        var result = Apply(dir, path, new FxeHeaderEdit("Changed"));

        Assert.NotNull(result.BackupPath);
        Assert.StartsWith(Path.Combine(dir.Root, "backups"), result.BackupPath);
        Assert.EndsWith("_game.fxe.hdr", result.BackupPath);
        Assert.Equal(before[..FxeLayout.HeaderSize], File.ReadAllBytes(result.BackupPath!));
    }

    [Fact]
    public void Edit_TwiceInTheSameSecond_KeepsBothBackups()
    {
        using var dir = new TempDir();
        var path = dir.Write("game.fxe", FxeFixture.Build());

        var first = Apply(dir, path, new FxeHeaderEdit("One"));
        var second = Apply(dir, path, new FxeHeaderEdit("Two"));

        Assert.NotEqual(first.BackupPath, second.BackupPath);
        Assert.True(File.Exists(first.BackupPath));
        Assert.True(File.Exists(second.BackupPath));
    }

    [Fact]
    public void Edit_TitleOf32Characters_IsStoredWithoutTerminator()
    {
        using var dir = new TempDir();
        var path = dir.Write("a.fxe", FxeFixture.Build());
        var title = new string('Z', 32);

        Apply(dir, path, new FxeHeaderEdit(title));

        var after = File.ReadAllBytes(path);
        Assert.Equal(title, FxeHeader.Parse(after).Title);
        Assert.Equal((byte)'Z', after[FxeLayout.AuthorPos - 1]);
    }

    [Fact]
    public void Edit_ShorterTitle_IsZeroPadded()
    {
        using var dir = new TempDir();
        var path = dir.Write("a.fxe", FxeFixture.Build(title: new string('Q', 32)));

        Apply(dir, path, new FxeHeaderEdit("ab"));

        var after = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { (byte)'a', (byte)'b', 0, 0 }, after[FxeLayout.TitlePos..(FxeLayout.TitlePos + 4)]);
        Assert.All(after[(FxeLayout.TitlePos + 2)..FxeLayout.AuthorPos], b => Assert.Equal(0, b));
    }

    [Fact]
    public void Edit_Latin1Text_RoundTripsAsOneByte()
    {
        using var dir = new TempDir();
        var path = dir.Write("a.fxe", FxeFixture.Build());

        Apply(dir, path, new FxeHeaderEdit("Café Ñ"));

        var after = File.ReadAllBytes(path);
        Assert.Equal(0xE9, after[FxeLayout.TitlePos + 3]);
        Assert.Equal("Café Ñ", FxeHeader.Parse(after).Title);
    }

    [Theory]
    [InlineData("123456789012345678901234567890123", FxeProblem.TextTooLong)]
    [InlineData("Snowman \u2603", FxeProblem.TextInvalidChars)]
    [InlineData("tab\there", FxeProblem.TextInvalidChars)]
    [InlineData("nul\0here", FxeProblem.TextInvalidChars)]
    [InlineData("next\u0085line", FxeProblem.TextInvalidChars)]
    public void Edit_InvalidText_IsRefusedAndTheFileIsUntouched(string text, FxeProblem expected)
    {
        using var dir = new TempDir();
        var before = FxeFixture.Build();
        var path = dir.Write("a.fxe", before);

        var ex = Assert.Throws<FxeException>(() => Apply(dir, path, new FxeHeaderEdit(text)));

        Assert.Equal(expected, ex.Problem);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(Directory.Exists(Path.Combine(dir.Root, "backups")));
    }

    [Fact]
    public void Edit_UnchangedTitleWithBytesTheEditorWouldRefuse_IsPreserved()
    {
        // A title stored in another code page can read as Latin-1 text with control characters; untouched, it must survive.
        byte[] titleBytes = [0xC7, 0xD1, 0xB1, 0xDB, 0x81, 0x90];
        using var dir = new TempDir();
        var before = FxeFixture.Build(titleBytes: titleBytes);
        var path = dir.Write("a.fxe", before);
        var current = FxeHeader.Parse(before).Title;

        Apply(dir, path, new FxeHeaderEdit(current, "New author"));

        var after = File.ReadAllBytes(path);
        Assert.Equal(titleBytes, after[FxeLayout.TitlePos..(FxeLayout.TitlePos + titleBytes.Length)]);
        Assert.Equal("New author", FxeHeader.Parse(after).Author);
    }

    [Fact]
    public void Edit_IconOfWrongLength_IsRefused()
    {
        using var dir = new TempDir();
        var before = FxeFixture.Build();
        var path = dir.Write("a.fxe", before);

        var ex = Assert.Throws<FxeException>(() => Apply(dir, path, new FxeHeaderEdit(Icon: new byte[1023])));

        Assert.Equal(FxeProblem.IconInvalid, ex.Problem);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void Edit_FileThatIsNotAnFxe_IsRefusedAndTheFileIsUntouched()
    {
        using var dir = new TempDir();
        var data = FxeFixture.Build();
        data[1] = (byte)'z';
        var path = dir.Write("a.fxe", data);
        var short_ = dir.Write("b.fxe", new byte[50]);

        Assert.Equal(FxeProblem.BadSignature, Assert.Throws<FxeException>(() => Apply(dir, path, new FxeHeaderEdit("X"))).Problem);
        Assert.Equal(FxeProblem.TooShort, Assert.Throws<FxeException>(() => Apply(dir, short_, new FxeHeaderEdit("X"))).Problem);
        Assert.Equal(data, File.ReadAllBytes(path));
        Assert.False(Directory.Exists(Path.Combine(dir.Root, "backups")));
    }

    [Fact]
    public void Edit_FileWithInconsistentSizes_IsRefused()
    {
        using var dir = new TempDir();
        var data = FxeFixture.Build();
        var path = dir.Write("a.fxe", data[..^2]);

        var ex = Assert.Throws<FxeException>(() => Apply(dir, path, new FxeHeaderEdit("X")));

        Assert.Equal(FxeProblem.InvalidSizes, ex.Problem);
        Assert.Equal(data[..^2], File.ReadAllBytes(path));
    }

    [Fact]
    public void Edit_WhenTheBackupCannotBeWritten_DoesNotWrite()
    {
        using var dir = new TempDir();
        var before = FxeFixture.Build();
        var path = dir.Write("a.fxe", before);
        var blocker = dir.Write("blocker", [1]);

        var ex = Assert.Throws<FxeException>(() =>
            FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("X"), Path.Combine(blocker, "backups")));

        Assert.Equal(FxeProblem.BackupFailed, ex.Problem);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void Edit_ReadOnlyFile_IsRefusedAndTheFileIsUntouched()
    {
        using var dir = new TempDir();
        var before = FxeFixture.Build();
        var path = dir.Write("a.fxe", before);
        File.SetAttributes(path, FileAttributes.ReadOnly);

        var ex = Assert.Throws<FxeException>(() => Apply(dir, path, new FxeHeaderEdit("X")));

        Assert.Equal(FxeProblem.FileNotWritable, ex.Problem);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void Edit_FileOpenForWritingElsewhere_IsRefused()
    {
        using var dir = new TempDir();
        var before = FxeFixture.Build();
        var path = dir.Write("a.fxe", before);

        // Windows refuses to share for writing (FileShare.Read on our side); elsewhere the lock is advisory.
        FxeException? failure = null;
        using (var other = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            try
            {
                Apply(dir, path, new FxeHeaderEdit("X"));
            }
            catch (FxeException ex)
            {
                failure = ex;
            }
        }

        // Read back only after the exclusive handle is closed: File.ReadAllBytes shares for reading only.
        var after = File.ReadAllBytes(path);
        if (failure is not null)
        {
            Assert.Equal(FxeProblem.FileNotWritable, failure.Problem);
            Assert.Equal(before, after);
        }
        else
        {
            Assert.Equal("X", FxeHeader.Parse(after).Title);
        }
    }
}

public class FxeHeaderCacheTests
{
    private static byte[] Header(string title) => FxeFixture.Build(title)[..FxeLayout.HeaderSize];

    [Fact]
    public void StoreThenGet_ReturnsTheSameHeader()
    {
        using var dir = new TempDir();
        var cache = new FxeHeaderCache(Path.Combine(dir.Root, "cache"));

        Assert.True(cache.Store(@"gp:\GAME\DEMO.FXE", 1234, Header("Cached")));

        Assert.True(cache.TryGet(@"gp:\GAME\DEMO.FXE", 1234, out var header));
        Assert.Equal("Cached", header!.Title);
    }

    [Fact]
    public void Get_IsCaseAndSlashInsensitive()
    {
        using var dir = new TempDir();
        var cache = new FxeHeaderCache(dir.Root);
        cache.Store(@"gp:\GAME\DEMO.FXE", 10, Header("A"));

        Assert.True(cache.TryGet("gp:/game/demo.fxe", 10, out _));
    }

    [Fact]
    public void Get_OtherSizeOrOtherPath_IsAMiss()
    {
        using var dir = new TempDir();
        var cache = new FxeHeaderCache(dir.Root);
        cache.Store(@"gp:\DEMO.FXE", 10, Header("A"));

        Assert.False(cache.TryGet(@"gp:\DEMO.FXE", 11, out _));
        Assert.False(cache.TryGet(@"gp:\OTHER.FXE", 10, out _));
    }

    [Fact]
    public void Store_Overwrites()
    {
        using var dir = new TempDir();
        var cache = new FxeHeaderCache(dir.Root);
        cache.Store(@"gp:\DEMO.FXE", 10, Header("Old"));
        cache.Store(@"gp:\DEMO.FXE", 10, Header("New"));

        Assert.True(cache.TryGet(@"gp:\DEMO.FXE", 10, out var header));
        Assert.Equal("New", header!.Title);
        Assert.Empty(Directory.GetFiles(dir.Root, "*.tmp"));
    }

    [Fact]
    public void Store_RefusesWhatIsNotAnFxeHeader()
    {
        using var dir = new TempDir();
        var cache = new FxeHeaderCache(dir.Root);

        Assert.False(cache.Store(@"gp:\A.FXE", 1, new byte[100]));
        Assert.False(cache.Store(@"gp:\A.FXE", 1, new byte[FxeLayout.HeaderSize]));
    }

    [Fact]
    public void Get_CorruptedEntry_IsAMiss()
    {
        using var dir = new TempDir();
        var cache = new FxeHeaderCache(dir.Root);
        cache.Store(@"gp:\A.FXE", 1, Header("A"));
        foreach (var file in Directory.GetFiles(dir.Root, "*.hdr"))
            File.WriteAllBytes(file, new byte[10]);

        Assert.False(cache.TryGet(@"gp:\A.FXE", 1, out _));
    }

    [Fact]
    public void Get_WhenTheDirectoryIsMissing_IsAMiss()
    {
        using var dir = new TempDir();
        Assert.False(new FxeHeaderCache(Path.Combine(dir.Root, "none")).TryGet(@"gp:\A.FXE", 1, out _));
    }
}
