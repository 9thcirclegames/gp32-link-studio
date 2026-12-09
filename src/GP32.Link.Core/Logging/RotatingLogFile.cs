using System.Security;
using System.Text;

namespace GP32.Link.Core.Logging;

public sealed class RotatingLogFile
{
    // Bound best-effort appends when an archive destination blocks rotation.
    private const long FailedRotationSizeLimitFactor = 2;

    private readonly string _path;
    private readonly long _maxBytes;
    private readonly int _archives;
    private readonly SemaphoreSlim _appendGate = new(1, 1);

    public RotatingLogFile(string path, long maxBytes, int archives)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(archives);
        _path = path;
        _maxBytes = maxBytes;
        _archives = archives;
    }

    public async Task<bool> AppendAsync(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        await _appendGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(_path));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var bytes = Encoding.UTF8.GetBytes(line + Environment.NewLine);
            var rotationFailed = false;
            var existingLength = 0L;
            try
            {
                existingLength = File.Exists(_path) ? new FileInfo(_path).Length : 0;
                if (existingLength > 0 && existingLength > _maxBytes - bytes.LongLength)
                {
                    try
                    {
                        Rotate();
                    }
                    catch (Exception ex) when (IsFileAccessFailure(ex))
                    {
                        rotationFailed = true;
                    }
                }
            }
            catch (Exception ex) when (IsFileAccessFailure(ex))
            {
                // Rotation is best effort; the new line must still be attempted in the active file.
            }

            if (rotationFailed
                && _maxBytes <= long.MaxValue / FailedRotationSizeLimitFactor
                && existingLength >= _maxBytes * FailedRotationSizeLimitFactor)
                return false;

            await using var stream = new FileStream(
                _path, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, useAsync: true);
            await stream.WriteAsync(bytes).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (IsFileAccessFailure(ex))
        {
            return false;
        }
        finally
        {
            _appendGate.Release();
        }
    }

    public IReadOnlyList<string> ReadTail(int maxLines, long maxBytes)
    {
        if (maxLines <= 0 || maxBytes <= 0)
            return Array.Empty<string>();

        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, stream.Length - maxBytes);
            var dropPartialLine = false;
            var previousByte = -1;
            if (start > 0)
            {
                stream.Position = start - 1;
                previousByte = stream.ReadByte();
                dropPartialLine = previousByte is not ('\n' or '\r');
            }

            stream.Position = start;
            if (previousByte == '\r' && stream.ReadByte() == '\n')
                start++;
            stream.Position = start;
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, 4096, leaveOpen: true);
            if (dropPartialLine && reader.ReadLine() is null)
                return Array.Empty<string>();

            var lines = new Queue<string>(Math.Min(maxLines, 256));
            while (reader.ReadLine() is { } line)
            {
                lines.Enqueue(line);
                if (lines.Count > maxLines)
                    lines.Dequeue();
            }
            return lines.ToArray();
        }
        catch (Exception ex) when (IsFileAccessFailure(ex))
        {
            return Array.Empty<string>();
        }
    }

    private void Rotate()
    {
        if (!File.Exists(_path))
            return;

        if (_archives == 0)
        {
            File.Delete(_path);
            return;
        }

        for (var index = _archives; index >= 1; index--)
        {
            var source = index == 1 ? _path : $"{_path}.{index - 1}";
            if (File.Exists(source))
                File.Move(source, $"{_path}.{index}", overwrite: true);
        }
    }

    private static bool IsFileAccessFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or SecurityException;
}
