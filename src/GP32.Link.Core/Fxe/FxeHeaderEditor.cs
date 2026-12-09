using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace GP32.Link.Core.Fxe;

[Flags]
public enum FxeFields
{
    None = 0,
    Title = 1,
    Author = 2,
    Icon = 4,
}

/// <summary>A field left null stays as it is. A field equal to the current value is not rewritten.</summary>
public sealed record FxeHeaderEdit(string? Title = null, string? Author = null, byte[]? Icon = null);

/// <param name="Changed">The fields actually rewritten; None means nothing was written.</param>
/// <param name="BackupPath">The copy of the original header, or null when nothing changed.</param>
public sealed record FxeSaveResult(FxeFields Changed, string? BackupPath);

public interface IFxeFileOperations
{
    FileStream CreateTemp(string path);

    (long Length, DateTime LastWriteUtc) GetStamp(string path);

    void Replace(string source, string destination, string backup);

    void Move(string source, string destination);
}

public sealed class DefaultFxeFileOperations : IFxeFileOperations
{
    public FileStream CreateTemp(string path) =>
        new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

    public (long Length, DateTime LastWriteUtc) GetStamp(string path)
    {
        var info = new FileInfo(path);
        info.Refresh();
        return (info.Length, info.LastWriteTimeUtc);
    }

    public void Replace(string source, string destination, string backup) =>
        File.Replace(source, destination, backup, ignoreMetadataErrors: false);

    public void Move(string source, string destination) => File.Move(source, destination);
}

/// <summary>
/// Edits title, author and icon of a .fxe at the same path, replacing it atomically. Only bytes 12..1115
/// can change: the size fields, the key and the payload are never rewritten, so a crunched or plain program
/// stays exactly as it was.
/// </summary>
public static class FxeHeaderEditor
{
    private const int MaxBackupNameLength = 100;

    /// <summary>Latin-1 so each character is one byte; control characters would corrupt the NUL-terminated field.</summary>
    public static FxeProblem CheckText(string value)
    {
        if (value.Length > FxeLayout.NameLength)
            return FxeProblem.TextTooLong;
        foreach (var c in value)
            if (c > 0xFF || char.IsControl(c))
                return FxeProblem.TextInvalidChars;
        return FxeProblem.None;
    }

    /// <summary>
    /// Validates the edit, checks the file, copies the original 1124-byte header into
    /// <paramref name="backupDirectory"/>, writes and verifies a complete temporary copy, then atomically
    /// replaces the file at the same path.
    /// </summary>
    public static FxeSaveResult ApplyInPlace(
        string path, FxeHeaderEdit edit, string backupDirectory, IFxeFileOperations? files = null)
    {
        ValidateIcon(edit);
        files ??= new DefaultFxeFileOperations();
        var targetPath = ResolveTargetPath(path);

        using var stream = FxeReader.Open(targetPath, FileAccess.ReadWrite, FileShare.Read);
        (long Length, DateTime LastWriteUtc) originalStamp;
        try
        {
            originalStamp = files.GetStamp(targetPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new FxeException(FxeProblem.FileNotWritable, ex.Message, ex);
        }

        var original = new byte[FxeLayout.HeaderSize];
        var header = FxeReader.ReadHeader(stream);
        header.Raw.CopyTo(original);

        long length;
        try
        {
            length = stream.Length;
        }
        catch (IOException ex)
        {
            throw new FxeException(FxeProblem.ReadFailed, ex.Message, ex);
        }

        if (header.CheckSizes(length) != FxeProblem.None)
            throw new FxeException(FxeProblem.InvalidSizes, "The declared key and payload sizes do not match the file.");

        var updated = (byte[])original.Clone();
        var changed = Patch(updated, header, edit);
        if (changed == FxeFields.None)
            return new FxeSaveResult(FxeFields.None, null);

        var backupPath = WriteBackup(path, original, backupDirectory);
        var directory = Path.GetDirectoryName(targetPath)!;
        var tempPath = Path.Combine(directory, $"~{Guid.NewGuid():N}.tmp");
        var oldCopyPath = Path.Combine(directory, $"~{Guid.NewGuid():N}.old");
        string? preservedRecoveryPath = null;

        try
        {
            byte[] tailHash;
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                try
                {
                    using var temp = files.CreateTemp(tempPath);
                    temp.Write(updated, 0, updated.Length);

                    var buffer = new byte[80 * 1024];
                    while (true)
                    {
                        int read;
                        try
                        {
                            read = stream.Read(buffer, 0, buffer.Length);
                        }
                        catch (IOException ex)
                        {
                            throw new FxeException(FxeProblem.ReadFailed, ex.Message, ex, backupPath);
                        }

                        if (read == 0)
                            break;

                        hash.AppendData(buffer.AsSpan(0, read));
                        temp.Write(buffer, 0, read);
                    }

                    temp.Flush(true);
                }
                catch (UnauthorizedAccessException ex)
                {
                    throw new FxeException(FxeProblem.FileNotWritable, ex.Message, ex, backupPath);
                }
                catch (IOException ex)
                {
                    throw new FxeException(FxeProblem.WriteFailed, ex.Message, ex, backupPath);
                }

                tailHash = hash.GetHashAndReset();
            }

            try
            {
                stream.Dispose();
            }
            catch (IOException ex)
            {
                throw new FxeException(FxeProblem.ReadFailed, ex.Message, ex, backupPath);
            }

            if (!VerifyTemp(tempPath, updated, length, tailHash))
                throw new FxeException(
                    FxeProblem.VerifyFailedRestored,
                    "The temporary file does not match the header and preserved data read from the original.",
                    backupPath: backupPath);

            (long Length, DateTime LastWriteUtc) currentStamp;
            try
            {
                currentStamp = files.GetStamp(targetPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new FxeException(FxeProblem.FileChanged, ex.Message, ex, backupPath);
            }

            if (currentStamp != originalStamp)
                throw new FxeException(FxeProblem.FileChanged, "The file changed while its replacement was being prepared.", backupPath: backupPath);

            try
            {
                File.SetAttributes(tempPath, File.GetAttributes(targetPath));
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new FxeException(FxeProblem.FileNotWritable, ex.Message, ex, backupPath);
            }
            catch (IOException ex)
            {
                throw new FxeException(FxeProblem.WriteFailed, ex.Message, ex, backupPath);
            }

            // Replace creates a new file object, so hard links are intentionally broken. LastWriteTime is the
            // save time so Explorer and sync tools see the edit. The temp's attributes are copied above, and
            // metadata merge failures are not ignored so a replacement cannot silently inherit its ACL.
            // This fail-closed behavior is UNVERIFIED on Windows; if FAT/exFAT/SMB edits fail because metadata
            // cannot be merged, relax ignoreMetadataErrors only after testing on Windows.
            // A same-folder full copy needs writable directory space; otherwise the original remains untouched.
            Exception? replaceFailure = null;
            for (var retry = 0; retry <= 3; retry++)
            {
                try
                {
                    files.Replace(tempPath, targetPath, oldCopyPath);
                    replaceFailure = null;
                    break;
                }
                catch (IOException ex) when (IsSharingViolation(ex) && retry < 3)
                {
                    // A scanner can briefly hold the newly written temp on Windows; confirm this retry on Windows.
                    Thread.Sleep(150);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    replaceFailure = ex;
                    break;
                }
            }

            if (replaceFailure is not null)
            {
                if (File.Exists(targetPath))
                    throw MapWriteFailure(replaceFailure, backupPath);

                try
                {
                    files.Move(tempPath, targetPath);
                    TryDelete(oldCopyPath);
                    return new FxeSaveResult(changed, backupPath);
                }
                catch (Exception moveError) when (moveError is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    var oldCopyRestored = false;
                    if (File.Exists(oldCopyPath))
                    {
                        try
                        {
                            files.Move(oldCopyPath, targetPath);
                            oldCopyRestored = true;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                        {
                            // Keep the surviving complete copy for manual recovery.
                        }
                    }

                    if (oldCopyRestored)
                        throw new FxeException(FxeProblem.WriteFailed, replaceFailure.Message, replaceFailure, backupPath);

                    preservedRecoveryPath = File.Exists(oldCopyPath)
                        ? oldCopyPath
                        : File.Exists(tempPath) ? tempPath : null;
                    throw new FxeException(
                        FxeProblem.VerifyFailedNotRestored,
                        $"The original path is missing and automatic recovery failed: {moveError.Message}",
                        moveError,
                        backupPath,
                        preservedRecoveryPath);
                }
            }

            TryDelete(oldCopyPath);
            return new FxeSaveResult(changed, backupPath);
        }
        finally
        {
            if (!string.Equals(tempPath, preservedRecoveryPath, StringComparison.Ordinal))
                TryDelete(tempPath);
            if (!string.Equals(oldCopyPath, preservedRecoveryPath, StringComparison.Ordinal))
                TryDelete(oldCopyPath);
        }
    }

    private static string ResolveTargetPath(string path)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            return new FileInfo(fullPath).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? fullPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new FxeException(FxeProblem.FileNotWritable, ex.Message, ex);
        }
    }

    private static bool VerifyTemp(string path, byte[] expectedHeader, long expectedLength, byte[] expectedTailHash)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length != expectedLength)
                return false;

            var header = new byte[FxeLayout.HeaderSize];
            if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) != header.Length
                || !header.AsSpan().SequenceEqual(expectedHeader))
                return false;

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[80 * 1024];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) != 0)
                hash.AppendData(buffer.AsSpan(0, read));

            return CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), expectedTailHash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsSharingViolation(IOException exception) =>
        (exception.HResult & 0xFFFF) is 32 or 33;

    private static FxeException MapWriteFailure(Exception exception, string backupPath) =>
        new(
            exception is UnauthorizedAccessException ? FxeProblem.FileNotWritable : FxeProblem.WriteFailed,
            exception.Message,
            exception,
            backupPath);

    private static void ValidateIcon(FxeHeaderEdit edit)
    {
        if (edit.Icon is not null && edit.Icon.Length != FxeLayout.IconLength)
            throw new FxeException(FxeProblem.IconInvalid, "The icon must be 1024 palette indices.");
    }

    // A text equal to the current one is skipped without validation: the file may hold bytes the editor would refuse.
    private static FxeFields Patch(byte[] header, FxeHeader original, FxeHeaderEdit edit)
    {
        var changed = FxeFields.None;

        if (PutText(header, FxeLayout.TitlePos, edit.Title, original.Title))
            changed |= FxeFields.Title;

        if (PutText(header, FxeLayout.AuthorPos, edit.Author, original.Author))
            changed |= FxeFields.Author;

        if (edit.Icon is not null && !edit.Icon.AsSpan().SequenceEqual(original.Icon))
        {
            edit.Icon.CopyTo(header, FxeLayout.IconPos);
            changed |= FxeFields.Icon;
        }

        return changed;
    }

    private static bool PutText(byte[] header, int pos, string? value, string current)
    {
        if (value is null || string.Equals(value, current, StringComparison.Ordinal))
            return false;

        var problem = CheckText(value);
        if (problem != FxeProblem.None)
            throw new FxeException(problem, $"Invalid text for a header field: {problem}.");

        Array.Clear(header, pos, FxeLayout.NameLength);
        Encoding.Latin1.GetBytes(value, header.AsSpan(pos, FxeLayout.NameLength));
        return true;
    }

    private static string WriteBackup(string sourcePath, byte[] header, string backupDirectory)
    {
        try
        {
            Directory.CreateDirectory(backupDirectory);
            var name = SanitizeFileName(Path.GetFileName(sourcePath));
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

            for (var attempt = 0; attempt < 100; attempt++)
            {
                var suffix = attempt == 0 ? "" : $"_{attempt}";
                var file = Path.Combine(backupDirectory, $"{stamp}_{name}{suffix}.hdr");
                try
                {
                    using var backup = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    backup.Write(header);
                    backup.Flush(true);
                    return file;
                }
                catch (IOException) when (File.Exists(file))
                {
                    // Same second, same name: try the next suffix.
                }
            }

            throw new IOException("Could not find a free backup file name.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new FxeException(FxeProblem.BackupFailed, ex.Message, ex);
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        return sb.Length > MaxBackupNameLength ? sb.ToString(0, MaxBackupNameLength) : sb.ToString();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                try
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
