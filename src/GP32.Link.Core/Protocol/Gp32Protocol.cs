namespace GP32.Link.Core.Protocol;

/// <summary>
/// High-level GP32 PC-Link protocol implementation.
/// Ported from gp32cmds.c (original gplink by Patrick Mauritz, 2004).
/// All operations use 256-byte packets via <see cref="UsbTransport"/>.
/// </summary>
public sealed class Gp32Protocol
{
    private const int Pkt = Gp32UsbIdentity.PacketSize;
    private readonly UsbTransport _usb;

    public Gp32Protocol(UsbTransport usb) => _usb = usb;

    // ── Helpers ──────────────────────────────────────────────

    private static uint ReadLE32(byte[] buf, int offset) =>
        (uint)(buf[offset] | (buf[offset + 1] << 8) | (buf[offset + 2] << 16) | (buf[offset + 3] << 24));

    private static void WriteLE32(byte[] buf, int offset, uint value)
    {
        buf[offset]     = (byte)(value & 0xFF);
        buf[offset + 1] = (byte)((value >> 8) & 0xFF);
        buf[offset + 2] = (byte)((value >> 16) & 0xFF);
        buf[offset + 3] = (byte)((value >> 24) & 0xFF);
    }

    /// <summary>
    /// Convert a PC path to GP32 format. Byte-identical port of mk_gppath() from gp32cmds.c:
    /// prefix is always lowercase "gp:\", user path case is preserved (strncmp is case-sensitive),
    /// trailing backslash added only when isDir and missing.
    /// </summary>
    public static string MkGpPath(string? path, bool isDir)
    {
        if (string.IsNullOrEmpty(path))
            return @"gp:\";

        // Case-sensitive check like strncmp(directory, "gp:\\", 4)
        if (path.StartsWith(@"gp:\"))
        {
            var p = path;
            if (isDir && !p.EndsWith('\\')) p += '\\';
            return p;
        }

        var p2 = path.TrimStart('/', '\\').Replace('/', '\\');
        var result = @"gp:\" + p2;
        if (isDir && !result.EndsWith('\\')) result += '\\';
        return result;
    }

    private void ExpectAck(byte[] response, Gp32Command expected, string operation)
    {
        if (response[0] != (byte)expected)
            throw new IOException(
                $"GP32 {operation}: atteso ACK 0x{(byte)expected:X2}, ricevuto 0x{response[0]:X2}");
    }

    // ── System commands ──────────────────────────────────────

    /// <summary>Get SMC info (capacity, used, free bytes). Command 0x20.</summary>
    public SmcInfo GetInfo()
    {
        _usb.SendCommand(Gp32Command.GetSmcInfo);
        var resp = _usb.Read();
        return new SmcInfo(
            Capacity:  ReadLE32(resp, 1),
            BytesUsed: ReadLE32(resp, 5),
            BytesFree: ReadLE32(resp, 9));
    }

    /// <summary>Get device IDs: PDUID, SMCID, USER, PASS.</summary>
    public Gp32Ids GetIds()
    {
        _usb.SendCommand(Gp32Command.GetPduId);
        var pdu = _usb.Read();

        _usb.SendCommand(Gp32Command.GetSmcId);
        var smc = _usb.Read();

        _usb.SendCommand(Gp32Command.GetUser);
        var user = _usb.Read();

        _usb.SendCommand(Gp32Command.GetPass);
        var pass = _usb.Read();

        string Hex(byte[] b, int len) => Convert.ToHexString(b.AsSpan(0, len)).ToLowerInvariant();

        return new Gp32Ids(
            PduId: Hex(pdu, 16),
            SmcId: Hex(smc, 16),
            User: System.Text.Encoding.ASCII.GetString(user).TrimEnd('\0'),
            Pass: System.Text.Encoding.ASCII.GetString(pass).TrimEnd('\0'));
    }

    /// <summary>End PC-Link mode on the GP32. Command 0x10.</summary>
    public void EndLinkMode() => _usb.SendCommand(Gp32Command.EndLinkMode);

    // ── Directory listing ────────────────────────────────────

    /// <summary>List contents of a GP32 directory. Command 0x95.</summary>
    public List<FileEntry> DirList(string? directory)
    {
        var entries = new List<FileEntry>();

        _usb.SendCommandWithPath(Gp32Command.DirList, MkGpPath(directory, isDir: true));

        while (true)
        {
            var resp = _usb.Read();
            if (resp[0] != (byte)Gp32Command.DirEntry)
                break;

            int nameLen = resp[2];
            string name = System.Text.Encoding.ASCII.GetString(resp, 3, nameLen);
            bool isDir = resp[1] == 1;
            int sizeOff = 3 + nameLen;
            uint size = ReadLE32(resp, sizeOff);

            entries.Add(new FileEntry(isDir, name, size));

            if (entries.Count >= 2047) break;

            // Send ACK to continue
            var ackPkt = new byte[Pkt];
            ackPkt[0] = (byte)Gp32Command.Ack;
            _usb.Write(ackPkt);
        }

        return entries;
    }

    // ── File download (get) ──────────────────────────────────

    /// <summary>Download a file from GP32 to a local stream. Commands 0x70-0x73.</summary>
    public async Task GetFileAsync(string gpSource, Stream destination, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        _usb.SendCommandWithPath(Gp32Command.GetFile, MkGpPath(gpSource, isDir: false));

        // Read file size — 0xFF means file not found
        var sizeResp = _usb.Read();
        if (sizeResp[0] == 0xFF)
            throw new FileNotFoundException($"File non trovato sulla GP32: {gpSource}");
        uint fileSize = ReadLE32(sizeResp, 0);

        long totalRead = 0;
        var buffer = new byte[Pkt];

        while (totalRead < fileSize)
        {
            ct.ThrowIfCancellationRequested();

            // Request next segment size (0x71)
            _usb.SendCommand(Gp32Command.GetSegment);
            var segResp = _usb.Read();
            uint segSize = ReadLE32(segResp, 0);

            // Request data (0x72)
            _usb.SendCommand(Gp32Command.GetData);

            uint segRead = 0;
            while (segRead < segSize)
            {
                int blockSize = (int)Math.Min(Pkt, segSize - segRead);
                var data = _usb.Read();
                await destination.WriteAsync(data.AsMemory(0, blockSize), ct);
                segRead += (uint)blockSize;
                totalRead += blockSize;
                progress?.Report(totalRead);

                if (totalRead < fileSize)
                {
                    var ackPkt = new byte[Pkt];
                    ackPkt[0] = (byte)Gp32Command.Ack;
                    _usb.Write(ackPkt);
                }
            }
        }

        // End transfer (0x73)
        _usb.SendCommand(Gp32Command.GetEnd);
    }

    // ── File upload (put) ────────────────────────────────────

    /// <summary>
    /// Convert a filename to DOS 8.3 format. Port of the -c conversion in gp_put() from gp32cmds.c:
    /// spaces→underscore, extra dots→underscore, if len>12 or no dot: first 6 chars + 2 random digits + extension.
    /// </summary>
    public static string ConvertTo83(string name)
    {
        var chars = name.ToCharArray();

        // spaces → underscore
        for (int i = 0; i < chars.Length; i++)
            if (chars[i] == ' ') chars[i] = '_';

        // keep only the last dot, others → underscore
        bool gotDot = false;
        for (int i = chars.Length - 1; i >= 0; i--)
        {
            if (chars[i] == '.')
            {
                if (!gotDot) gotDot = true;
                else chars[i] = '_';
            }
        }

        var bname = new string(chars);
        if (bname.Length > 12 || !gotDot)
        {
            var rng = new Random();
            var sb = new System.Text.StringBuilder(12);
            for (int i = 0; i < 6 && i < bname.Length; i++) sb.Append(bname[i]);
            sb.Append((char)('0' + rng.Next(10)));
            sb.Append((char)('0' + rng.Next(10)));
            int dotIdx = bname.IndexOf('.');
            if (dotIdx >= 0)
                sb.Append(bname[dotIdx..]);
            return sb.ToString();
        }
        return bname;
    }

    /// <summary>Upload data to a file on the GP32. Commands 0xD0-0xD4.</summary>
    public async Task PutFileAsync(string localPath, string gpDestinationDir, string? fileName = null, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        var data = await File.ReadAllBytesAsync(localPath, ct);
        var name = fileName ?? Path.GetFileName(localPath);
        name = ConvertTo83(name); // GP32 requires DOS 8.3 filenames
        await PutDataAsync(data, gpDestinationDir, name, progress, ct);
    }

    /// <summary>Upload raw data to GP32. Ported from gp_put_data() in gp32cmds.c.</summary>
    public async Task PutDataAsync(byte[] data, string gpDestinationDir, string fileName, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        // Check free space
        var info = GetInfo();
        if (info.BytesFree < (uint)data.Length)
            throw new IOException($"Spazio insufficiente sulla SMC: {info.BytesFree} bytes liberi, servono {data.Length}");

        // 0xD0 - init upload
        _usb.SendCommandWithPath(Gp32Command.PutInit, MkGpPath(gpDestinationDir, isDir: true));
        var dirAck = _usb.Read();
        ExpectAck(dirAck, Gp32Command.PutDirAck, "put dir");

        // Send filename
        var namePkt = new byte[Pkt];
        var nameBytes = System.Text.Encoding.ASCII.GetBytes(fileName);
        namePkt[0] = (byte)nameBytes.Length;
        Array.Copy(nameBytes, 0, namePkt, 1, Math.Min(nameBytes.Length, Pkt - 1));
        _usb.Write(namePkt);
        var nameAck = _usb.Read();
        ExpectAck(nameAck, Gp32Command.PutNameAck, "put name");

        // Send file size
        var sizePkt = new byte[Pkt];
        WriteLE32(sizePkt, 0, (uint)data.Length);
        _usb.Write(sizePkt);
        var sizeAck = _usb.Read();
        ExpectAck(sizeAck, Gp32Command.PutSizeAck, "put size");

        // Send data in blocks
        long done = 0;
        while (done < data.Length)
        {
            ct.ThrowIfCancellationRequested();

            int blockSize = (int)Math.Min(256 * 1024, data.Length - done);
            var blockPkt = new byte[Pkt];
            WriteLE32(blockPkt, 0, (uint)blockSize);
            _usb.Write(blockPkt);

            var blockAck = _usb.Read();
            ExpectAck(blockAck, Gp32Command.PutBlockAck, "put block");

            int sent = 0;
            while (sent < blockSize)
            {
                int chunk = Math.Min(Pkt, blockSize - sent);
                var dataPkt = new byte[Pkt];
                Array.Copy(data, done + sent, dataPkt, 0, chunk);
                _usb.Write(dataPkt);
                sent += chunk;
                done += chunk;
                progress?.Report(done);
            }

            var endBlock = _usb.Read();
            ExpectAck(endBlock, Gp32Command.PutSizeAck, "put end-block");
        }

        // Final: send 0, expect 0xD4
        _usb.Write(new byte[Pkt]);
        var finalAck = _usb.Read();
        ExpectAck(finalAck, Gp32Command.PutEnd, "put final");
    }

    // ── Filesystem operations ────────────────────────────────

    /// <summary>Create a directory on the GP32. Command 0xA0/0xA1.</summary>
    public void MkDir(string path)
    {
        _usb.SendCommandWithPath(Gp32Command.MkDir, MkGpPath(path, isDir: false));
        ExpectAck(_usb.Read(), Gp32Command.MkDirAck, "mkdir");
    }

    /// <summary>Delete a directory. Command 0xB0/0xB1.</summary>
    public void RmDir(string path)
    {
        _usb.SendCommandWithPath(Gp32Command.RmDir, MkGpPath(path, isDir: true));
        ExpectAck(_usb.Read(), Gp32Command.RmDirAck, "rmdir");
    }

    /// <summary>Delete a file. Command 0xC0/0xC1.</summary>
    /// <summary>Get info about a single file/dir (port of fileinfo() from gp32cmds.c). Returns null if not found.</summary>
    public FileEntry? FileInfo(string path)
    {
        var (dirPart, namePart) = SplitGpPath(path);
        var entries = DirList(string.IsNullOrEmpty(dirPart) ? null : dirPart);
        // GP32 returns uppercase names; compare case-insensitively (equivalent to original toupper loop)
        return entries.FirstOrDefault(e => e.Name.Equals(namePart, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Split a GP32 path into (directory, name). Directory "gp:" or "gp:\" → null (root).</summary>
    public static (string? Dir, string Name) SplitGpPath(string path)
    {
        int lastSep = path.LastIndexOfAny(new[] { '\\', '/' });
        if (lastSep < 0) return (null, path);
        var dir = path[..lastSep];
        var name = path[(lastSep + 1)..];
        // "gp:" or "gp:\" as directory means root → null so DirList uses gp:\
        if (dir.Equals("gp:", StringComparison.OrdinalIgnoreCase) ||
            dir.Equals(@"gp:\", StringComparison.OrdinalIgnoreCase))
            return (null, name);
        return (dir, name);
    }

    public void RmFile(string path)
    {
        // Pre-check: verify file exists and is not a directory (like original fileinfo() check)
        var info = FileInfo(path);
        if (info is null)
            throw new FileNotFoundException($"File non trovato sulla GP32: {path}");
        if (info.IsDirectory)
            throw new InvalidOperationException($"Il percorso è una directory, non un file: {path}");

        _usb.SendCommandWithPath(Gp32Command.RmFile, MkGpPath(path, isDir: false));
        ExpectAck(_usb.Read(), Gp32Command.RmFileAck, "rm");
    }

    /// <summary>Format the SMC. Commands 0x80/0x81/0x82. DANGEROUS.</summary>
    public void Format()
    {
        _usb.SendCommand(Gp32Command.Format1);
        ExpectAck(_usb.Read(), Gp32Command.Format2, "format step 1");
        ExpectAck(_usb.Read(), Gp32Command.Format3, "format step 2");
    }

    // ── Run executable ───────────────────────────────────────

    /// <summary>Run a .fxe/.gxb file on the GP32. Command 0xEE.</summary>
    public void RunFile(string path)
    {
        var data = File.ReadAllBytes(path);
        var decrypted = Fxe.FxeDecrypt.Decrypt(data, out int size);
        RunData(decrypted.AsSpan(0, size).ToArray());
    }

    /// <summary>Send raw executable data to GP32 for execution.</summary>
    public void RunData(byte[] exe)
    {
        // Send 0xEE
        _usb.SendCommand(Gp32Command.RunExe);

        // Send size + dummy path
        var hdr = new byte[Pkt];
        WriteLE32(hdr, 0, (uint)exe.Length);
        hdr[4] = 4;
        hdr[5] = (byte)'g';
        hdr[6] = (byte)'p';
        hdr[7] = (byte)':';
        hdr[8] = (byte)'/';
        _usb.Write(hdr);

        // Read response (GP32 returns something, we just read it)
        _usb.Read();

        // Send data in 256-byte chunks
        int offset = 0;
        while (offset < exe.Length)
        {
            int chunk = Math.Min(Pkt, exe.Length - offset);
            var pkt = new byte[Pkt];
            Array.Copy(exe, offset, pkt, 0, chunk);
            _usb.Write(pkt);
            offset += chunk;
        }
    }
}
