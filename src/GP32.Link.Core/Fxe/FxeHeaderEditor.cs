using System.Globalization;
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

/// <summary>
/// Edits title, author and icon of a .fxe in place. Only bytes 12..1115 can change: the size fields, the key
/// and the payload are never rewritten, so a crunched or plain program stays exactly as it was.
/// </summary>
public static class FxeHeaderEditor
{
    private const int MaxBackupNameLength = 100;

    /// <summary>
    /// Latin-1 so each character is one byte; C0 controls would corrupt the NUL-terminated field. C1 characters
    /// (U+0080..U+009F) stay allowed: a title in another code page reads as those bytes and must be editable without loss.
    /// </summary>
    public static FxeProblem CheckText(string value)
    {
        if (value.Length > FxeLayout.NameLength)
            return FxeProblem.TextTooLong;
        foreach (var c in value)
            if (c > 0xFF || c < 0x20 || c == 0x7F)
                return FxeProblem.TextInvalidChars;
        return FxeProblem.None;
    }

    /// <summary>
    /// Validates the edit, checks the file, copies the original 1124-byte header into
    /// <paramref name="backupDirectory"/>, writes the changed fields with one write, then reads the header back.
    /// If the read-back differs the original bytes are put back.
    /// </summary>
    public static FxeSaveResult ApplyInPlace(string path, FxeHeaderEdit edit, string backupDirectory)
    {
        ValidateIcon(edit);

        using var stream = FxeReader.Open(path, FileAccess.ReadWrite, FileShare.Read);
        var original = new byte[FxeLayout.HeaderSize];
        var header = FxeReader.ReadHeader(stream);
        header.Raw.CopyTo(original);

        var length = stream.Length;
        if (header.CheckSizes(length) != FxeProblem.None)
            throw new FxeException(FxeProblem.InvalidSizes, "The declared key and payload sizes do not match the file.");

        var updated = (byte[])original.Clone();
        var changed = Patch(updated, header, edit);
        if (changed == FxeFields.None)
            return new FxeSaveResult(FxeFields.None, null);

        var backupPath = WriteBackup(path, original, backupDirectory);

        try
        {
            stream.Position = FxeLayout.EditableStart;
            stream.Write(updated, FxeLayout.EditableStart, FxeLayout.EditableEnd - FxeLayout.EditableStart);
            stream.Flush(true);
        }
        catch (IOException ex)
        {
            var restored = TryRestore(stream, original);
            throw new FxeException(
                restored ? FxeProblem.WriteFailed : FxeProblem.VerifyFailedNotRestored, ex.Message, ex, backupPath);
        }

        if (!ReadBackMatches(stream, updated, length))
        {
            var restored = TryRestore(stream, original);
            throw new FxeException(
                restored ? FxeProblem.VerifyFailedRestored : FxeProblem.VerifyFailedNotRestored,
                "The header read back does not match what was written.", backupPath: backupPath);
        }

        return new FxeSaveResult(changed, backupPath);
    }

    // A read error while verifying counts as a mismatch: the written bytes are unproven, so they are rolled back.
    private static bool ReadBackMatches(FileStream stream, byte[] expected, long length)
    {
        try
        {
            var check = new byte[FxeLayout.HeaderSize];
            stream.Position = 0;
            var read = stream.ReadAtLeast(check, check.Length, throwOnEndOfStream: false);
            return read == check.Length && stream.Length == length && check.AsSpan().SequenceEqual(expected);
        }
        catch (IOException)
        {
            return false;
        }
    }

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

    private static bool TryRestore(FileStream stream, byte[] original)
    {
        try
        {
            stream.Position = FxeLayout.EditableStart;
            stream.Write(original, FxeLayout.EditableStart, FxeLayout.EditableEnd - FxeLayout.EditableStart);
            stream.Flush(true);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
