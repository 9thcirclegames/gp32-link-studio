using System.Text;
using GP32.Link.Core.Fxe;
using Xunit;

namespace GP32.Link.Tests;

public sealed class FxeHeaderEditorAtomicTests
{
    [Fact]
    public void Edit_AtTheMomentOfTheSwap_OriginalIsIntactAndTheTempIsComplete()
    {
        using var dir = new TestDirectory();
        var before = BuildFile(payloadLength: 300 * 1024, trailing: [8, 7, 6]);
        var path = dir.Write("game.fxe", before);
        var operations = new FakeFileOperations();
        var replaceCalled = false;
        operations.ReplaceOverride = (source, destination, backup) =>
        {
            replaceCalled = true;
            Assert.Equal(before, File.ReadAllBytes(destination));
            var temp = File.ReadAllBytes(source);
            Assert.Equal(before.Length, temp.Length);
            Assert.Equal("New title", FxeHeader.Parse(temp).Title);
            Assert.Equal(before[FxeLayout.HeaderSize..], temp[FxeLayout.HeaderSize..]);
            operations.Real.Replace(source, destination, backup);
        };

        FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("New title"), dir.Backups, operations);

        Assert.True(replaceCalled);
    }

    [Fact]
    public void Edit_PreservesTrailingBytesAndALargePayload()
    {
        using var dir = new TestDirectory();
        var before = BuildFile(payloadLength: 300 * 1024, trailing: [0xA1, 0xB2, 0xC3, 0xD4]);
        var path = dir.Write("game.fxe", before);

        FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups);

        var after = File.ReadAllBytes(path);
        Assert.Equal(before.Length, after.Length);
        Assert.Equal(before[..12], after[..12]);
        Assert.Equal(before[1116..], after[1116..]);
        Assert.Equal("Changed", FxeHeader.Parse(after).Title);
    }

    [Fact]
    public void Edit_ReplaceThrowsIOException_LeavesOriginalAndNoTemp()
    {
        using var dir = new TestDirectory();
        var before = BuildFile();
        var path = dir.Write("game.fxe", before);
        var operations = new FakeFileOperations
        {
            ReplaceOverride = (_, _, _) => throw new IOException("replace failed"),
        };

        var error = Assert.Throws<FxeException>(() =>
            FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups, operations));

        Assert.Equal(FxeProblem.WriteFailed, error.Problem);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(dir.Backups, "*.hdr"));
        AssertNoTempOrOld(dir.Root);
    }

    [Fact]
    public void Edit_ReplaceThrowsUnauthorized_IsFileNotWritable()
    {
        using var dir = new TestDirectory();
        var path = dir.Write("game.fxe", BuildFile());
        var operations = new FakeFileOperations
        {
            ReplaceOverride = (_, _, _) => throw new UnauthorizedAccessException("replace denied"),
        };

        var error = Assert.Throws<FxeException>(() =>
            FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups, operations));

        Assert.Equal(FxeProblem.FileNotWritable, error.Problem);
    }

    [Fact]
    public void Edit_SharingViolationTwiceThenSuccess_Retries()
    {
        using var dir = new TestDirectory();
        var path = dir.Write("game.fxe", BuildFile());
        var operations = new FakeFileOperations();
        var attempts = 0;
        operations.ReplaceOverride = (source, destination, backup) =>
        {
            attempts++;
            if (attempts <= 2)
                throw new IOException("sharing violation", unchecked((int)0x80070020));
            operations.Real.Replace(source, destination, backup);
        };

        FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups, operations);

        Assert.Equal(3, attempts);
        Assert.Equal("Changed", FxeReader.ReadHeader(path).Title);
    }

    [Fact]
    public void Edit_CreateTempFails_IsWriteFailed()
    {
        using var dir = new TestDirectory();
        var path = dir.Write("game.fxe", BuildFile());
        var operations = new FakeFileOperations
        {
            CreateTempOverride = _ => throw new IOException("cannot create temp"),
        };

        var error = Assert.Throws<FxeException>(() =>
            FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups, operations));

        Assert.Equal(FxeProblem.WriteFailed, error.Problem);
        AssertNoTempOrOld(dir.Root);
    }

    [Fact]
    public void Edit_TempWriteFailsMidway_CleansUp()
    {
        using var dir = new TestDirectory();
        var path = dir.Write("game.fxe", BuildFile(payloadLength: 300 * 1024));
        var operations = new FakeFileOperations
        {
            CreateTempOverride = temp => new FailingFileStream(temp, FxeLayout.HeaderSize + 500),
        };

        var error = Assert.Throws<FxeException>(() =>
            FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups, operations));

        Assert.Equal(FxeProblem.WriteFailed, error.Problem);
        AssertNoTempOrOld(dir.Root);
    }

    [Fact]
    public void Edit_TempSilentlyCorrupted_IsVerifyFailedRestored()
    {
        using var dir = new TestDirectory();
        var before = BuildFile(payloadLength: 300 * 1024);
        var path = dir.Write("game.fxe", before);
        var operations = new FakeFileOperations
        {
            CreateTempOverride = temp => new CorruptingFileStream(temp),
        };

        var error = Assert.Throws<FxeException>(() =>
            FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups, operations));

        Assert.Equal(FxeProblem.VerifyFailedRestored, error.Problem);
        Assert.Equal(before, File.ReadAllBytes(path));
        AssertNoTempOrOld(dir.Root);
    }

    [Fact]
    public void Edit_TempSilentlyCorruptedInTheTail_IsVerifyFailedRestored()
    {
        using var dir = new TestDirectory();
        var before = BuildFile(payloadLength: 300 * 1024);
        var path = dir.Write("game.fxe", before);
        var operations = new FakeFileOperations
        {
            CreateTempOverride = temp => new CorruptingTailFileStream(temp),
        };

        var error = Assert.Throws<FxeException>(() =>
            FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups, operations));

        Assert.Equal(FxeProblem.VerifyFailedRestored, error.Problem);
        Assert.Equal(before, File.ReadAllBytes(path));
        var backup = Assert.Single(Directory.GetFiles(dir.Backups, "*.hdr"));
        Assert.Equal(before[..FxeLayout.HeaderSize], File.ReadAllBytes(backup));
        AssertNoTempOrOld(dir.Root);
    }

    [Fact]
    public void Edit_FileChangedBeforeTheSwap_IsFileChanged()
    {
        using var dir = new TestDirectory();
        var before = BuildFile();
        var path = dir.Write("game.fxe", before);
        var operations = new FakeFileOperations();
        var stampCalls = 0;
        operations.GetStampOverride = target =>
        {
            var stamp = operations.Real.GetStamp(target);
            stampCalls++;
            return stampCalls == 1 ? stamp : (stamp.Length + 1, stamp.LastWriteUtc);
        };

        var error = Assert.Throws<FxeException>(() =>
            FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups, operations));

        Assert.Equal(FxeProblem.FileChanged, error.Problem);
        Assert.Equal(before, File.ReadAllBytes(path));
        AssertNoTempOrOld(dir.Root);
    }

    [Fact]
    public void Edit_ReplaceDeletesTargetThenFails_MovesTheTempIn()
    {
        using var dir = new TestDirectory();
        var path = dir.Write("game.fxe", BuildFile());
        var operations = new FakeFileOperations
        {
            ReplaceOverride = (_, destination, _) =>
            {
                File.Delete(destination);
                throw new IOException("target disappeared");
            },
        };

        var result = FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups, operations);

        Assert.Equal(FxeFields.Title, result.Changed);
        Assert.Equal("Changed", FxeReader.ReadHeader(path).Title);
    }

    [Fact]
    public void Edit_ReplaceDeletesTargetThenFailsAndMoveFails_ReportsRecoveryPath()
    {
        using var dir = new TestDirectory();
        var path = dir.Write("game.fxe", BuildFile());
        var operations = new FakeFileOperations
        {
            ReplaceOverride = (_, destination, _) =>
            {
                File.Delete(destination);
                throw new IOException("target disappeared");
            },
            MoveOverride = (_, _) => throw new IOException("move failed"),
        };

        var error = Assert.Throws<FxeException>(() =>
            FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups, operations));

        Assert.Equal(FxeProblem.VerifyFailedNotRestored, error.Problem);
        Assert.NotNull(error.RecoveryPath);
        Assert.True(File.Exists(error.RecoveryPath));
        Assert.Equal("Changed", FxeReader.ReadHeader(error.RecoveryPath!).Title);
        Assert.NotNull(error.BackupPath);
        Assert.True(File.Exists(error.BackupPath));
    }

    [Fact]
    public void Edit_LastWriteTimeIsTheSaveTime()
    {
        using var dir = new TestDirectory();
        var path = dir.Write("game.fxe", BuildFile());
        File.SetLastWriteTimeUtc(path, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        FxeHeaderEditor.ApplyInPlace(path, new FxeHeaderEdit("Changed"), dir.Backups);

        Assert.InRange(File.GetLastWriteTimeUtc(path), DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddSeconds(5));
    }

    [SymlinkFact]
    public void Edit_ThroughASymlink_EditsTheTarget()
    {
        using var dir = new TestDirectory();
        var before = BuildFile();
        var target = dir.Write("game.fxe", before);
        var link = Path.Combine(dir.Root, "alias.fxe");
        File.CreateSymbolicLink(link, target);

        FxeHeaderEditor.ApplyInPlace(link, new FxeHeaderEdit("Changed"), dir.Backups);

        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.Equal("Changed", FxeReader.ReadHeader(target).Title);
    }

    private static byte[] BuildFile(int payloadLength = 16, byte[]? trailing = null)
    {
        trailing ??= [];
        const int keyLength = 4;
        var bytes = new byte[FxeLayout.HeaderSize + keyLength + payloadLength + trailing.Length];
        "fxe "u8.CopyTo(bytes);
        BitConverter.GetBytes(bytes.Length).CopyTo(bytes, 4);
        BitConverter.GetBytes(0x454).CopyTo(bytes, FxeLayout.InfoSizePos);
        Encoding.Latin1.GetBytes("Original title").CopyTo(bytes, FxeLayout.TitlePos);
        Encoding.Latin1.GetBytes("Author").CopyTo(bytes, FxeLayout.AuthorPos);
        Encoding.ASCII.GetBytes("**StoneCracker**").CopyTo(bytes, FxeLayout.ReservedPos);
        for (var i = 0; i < FxeLayout.IconLength; i++)
            bytes[FxeLayout.IconPos + i] = (byte)(i * 13 + 3);
        BitConverter.GetBytes(payloadLength).CopyTo(bytes, FxeLayout.PayloadSizePos);
        BitConverter.GetBytes(keyLength).CopyTo(bytes, FxeLayout.KeySizePos);
        for (var i = FxeLayout.HeaderSize; i < bytes.Length - trailing.Length; i++)
            bytes[i] = (byte)(i * 29 + 11);
        trailing.CopyTo(bytes, bytes.Length - trailing.Length);
        return bytes;
    }

    private static void AssertNoTempOrOld(string directory)
    {
        Assert.Empty(Directory.GetFiles(directory, "~*.tmp"));
        Assert.Empty(Directory.GetFiles(directory, "~*.old"));
    }

    private sealed class FakeFileOperations : IFxeFileOperations
    {
        public DefaultFxeFileOperations Real { get; } = new();
        public Func<string, FileStream>? CreateTempOverride { get; init; }
        public Func<string, (long Length, DateTime LastWriteUtc)>? GetStampOverride { get; set; }
        public Action<string, string, string>? ReplaceOverride { get; set; }
        public Action<string, string>? MoveOverride { get; set; }

        public FileStream CreateTemp(string path) => CreateTempOverride?.Invoke(path) ?? Real.CreateTemp(path);

        public (long Length, DateTime LastWriteUtc) GetStamp(string path) =>
            GetStampOverride?.Invoke(path) ?? Real.GetStamp(path);

        public void Replace(string source, string destination, string backup) =>
            (ReplaceOverride ?? Real.Replace)(source, destination, backup);

        public void Move(string source, string destination) =>
            (MoveOverride ?? Real.Move)(source, destination);
    }

    private sealed class FailingFileStream : FileStream
    {
        private readonly int _failAfterBytes;
        private int _written;

        public FailingFileStream(string path, int failAfterBytes)
            : base(path, FileMode.CreateNew, FileAccess.Write, FileShare.None) => _failAfterBytes = failAfterBytes;

        public override void Write(byte[] buffer, int offset, int count)
        {
            var allowed = Math.Min(count, Math.Max(0, _failAfterBytes - _written));
            if (allowed > 0)
                base.Write(buffer, offset, allowed);
            _written += allowed;
            if (allowed < count)
                throw new IOException("simulated partial write failure");
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            var allowed = Math.Min(buffer.Length, Math.Max(0, _failAfterBytes - _written));
            if (allowed > 0)
                base.Write(buffer[..allowed]);
            _written += allowed;
            if (allowed < buffer.Length)
                throw new IOException("simulated partial write failure");
        }
    }

    private sealed class CorruptingFileStream : FileStream
    {
        private bool _corrupted;

        public CorruptingFileStream(string path)
            : base(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)
        {
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (!_corrupted && count > 20)
            {
                var copy = buffer.AsSpan(offset, count).ToArray();
                copy[20] ^= 0xFF;
                _corrupted = true;
                base.Write(copy, 0, copy.Length);
                return;
            }
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!_corrupted && buffer.Length > 20)
            {
                var copy = buffer.ToArray();
                copy[20] ^= 0xFF;
                _corrupted = true;
                base.Write(copy.AsSpan());
                return;
            }
            base.Write(buffer);
        }
    }

    private sealed class CorruptingTailFileStream : FileStream
    {
        private bool _corrupted;

        public CorruptingTailFileStream(string path)
            : base(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)
        {
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            var corruptPosition = FxeLayout.HeaderSize + 4L;
            if (!_corrupted && Position <= corruptPosition && Position + count > corruptPosition)
            {
                var copy = buffer.AsSpan(offset, count).ToArray();
                copy[(int)(corruptPosition - Position)] ^= 0xFF;
                _corrupted = true;
                base.Write(copy, 0, copy.Length);
                return;
            }
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            var corruptPosition = FxeLayout.HeaderSize + 4L;
            if (!_corrupted && Position <= corruptPosition && Position + buffer.Length > corruptPosition)
            {
                var copy = buffer.ToArray();
                copy[(int)(corruptPosition - Position)] ^= 0xFF;
                _corrupted = true;
                base.Write(copy.AsSpan());
                return;
            }
            base.Write(buffer);
        }
    }

    private sealed class TestDirectory : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "gp32-fxe-atomic-tests", Guid.NewGuid().ToString("N"));
        public string Backups => Path.Combine(Root, "backups");

        public TestDirectory() => Directory.CreateDirectory(Root);

        public string Write(string name, byte[] bytes)
        {
            var path = Path.Combine(Root, name);
            File.WriteAllBytes(path, bytes);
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
}
