using System.Text;
using GP32.Link.Core.Fxe;
using GP32.Link.Core.Sync;

namespace GP32.Link.Core.Protocol;

/// <summary>
/// Blocking GP32 PC-Link protocol. One instance has a single owner and permits one transaction at a time;
/// call it from a worker thread. The WinUI _usbQueue is the real serializer; this class guard makes misuse explicit.
/// </summary>
public sealed class Gp32Protocol
{
    private const int FormatTimeoutMs = 120_000;
    private readonly IUsbTransport _usb;
    private int _busy;
    private bool _inFlight;
    private string? _faultReason;

    public Gp32Protocol(IUsbTransport usb) => _usb = usb ?? throw new ArgumentNullException(nameof(usb));

    public bool IsFaulted => Volatile.Read(ref _faultReason) is not null;

    public string? FaultReason => Volatile.Read(ref _faultReason);

    public bool RequiresReconnect(Exception ex) =>
        IsFaulted || ex is UsbLinkException or Gp32LinkFaultedException;

    /// <summary>
    /// Convert a PC path to GP32 format. The lowercase prefix and case-sensitive prefix check match mk_gppath().
    /// A trailing backslash is added only when isDir and missing.
    /// </summary>
    public static string MkGpPath(string? path, bool isDir) => GpPath.ToWire(path, isDir);

    public SmcInfo GetInfo()
    {
        using var operation = Begin("info");
        return InfoCore();
    }

    private SmcInfo InfoCore()
    {
        Tx(Gp32Packet.Command(Gp32Command.GetSmcInfo));
        var reply = Rx();
        if (reply[0] != (byte)Gp32Command.SmcInfoReply)
            throw UnexpectedReply("info", reply[0]);

        var info = new SmcInfo(
            Gp32Packet.ReadUInt32(reply, Gp32Layout.InfoCapacityOffset),
            Gp32Packet.ReadUInt32(reply, Gp32Layout.InfoBytesUsedOffset),
            Gp32Packet.ReadUInt32(reply, Gp32Layout.InfoBytesFreeOffset));
        Idle();
        return info;
    }

    public Gp32Ids GetIds()
    {
        using var operation = Begin("ids");
        byte[] pdu;
        byte[] smc;
        byte[] user;
        byte[] pass;
        using (_usb.RedactReplies())
        {
            Tx(Gp32Packet.Command(Gp32Command.GetPduId));
            pdu = Rx();
            Tx(Gp32Packet.Command(Gp32Command.GetSmcId));
            smc = Rx();
            Tx(Gp32Packet.Command(Gp32Command.GetUser));
            user = Rx();
            Tx(Gp32Packet.Command(Gp32Command.GetPass));
            pass = Rx();
        }

        var ids = new Gp32Ids(
            FormatId(pdu),
            FormatId(smc),
            Gp32Packet.AsciiZ(user, 0, user.Length),
            Gp32Packet.AsciiZ(pass, 0, pass.Length));
        Idle();
        return ids;
    }

    public string GetSmcId()
    {
        using var operation = Begin("smcid");
        byte[] smc;
        using (_usb.RedactReplies())
        {
            Tx(Gp32Packet.Command(Gp32Command.GetSmcId));
            smc = Rx();
        }

        var id = FormatId(smc);
        Idle();
        return id;
    }

    public void EndLinkMode()
    {
        using var operation = Begin("end");
        Tx(Gp32Packet.Command(Gp32Command.EndLinkMode));
        Idle();
    }

    public List<FileEntry> DirList(string? directory) => ListDirectory(directory).Entries.ToList();

    public DirListing ListDirectory(string? directory)
    {
        using var operation = Begin("ls");
        return DirListCore(directory);
    }

    private DirListing DirListCore(string? directory)
    {
        var command = Gp32Packet.Command(Gp32Command.DirList);
        var path = Gp32Packet.Path(MkGpPath(directory, isDir: true));
        Tx(command);
        Tx(path);

        var entries = new List<FileEntry>();
        var truncated = false;
        var packets = 0;
        while (true)
        {
            var reply = Rx();
            packets++;
            if (packets > Gp32Limits.MaxListingPackets)
                throw new Gp32ProtocolException("Elenco GP32 senza terminatore entro il limite di sicurezza.", reply[0]);

            if (reply[0] == (byte)Gp32Command.DirEnd || reply[0] == (byte)Gp32Command.Refused)
            {
                Idle();
                return new DirListing(entries, truncated);
            }

            if (reply[0] != (byte)Gp32Command.DirEntry)
                throw UnexpectedReply("ls", reply[0]);

            var entry = Gp32Packet.ParseDirEntry(reply);
            if (!entry.Name.Equals(".", StringComparison.Ordinal) &&
                !entry.Name.Equals("..", StringComparison.Ordinal))
            {
                if (entries.Count < Gp32Limits.MaxListingEntries)
                    entries.Add(entry);
                else
                    truncated = true;
            }

            Tx(Gp32Packet.Ack());
        }
    }

    public async Task GetFileAsync(
        string gpSource,
        Stream destination,
        IProgress<long>? progress = null,
        CancellationToken ct = default,
        long maxSize = Gp32Limits.MaxFileSize)
    {
        using var operation = Begin("get");
        ArgumentNullException.ThrowIfNull(destination);
        if (maxSize < 0)
            throw new ArgumentOutOfRangeException(nameof(maxSize), "La dimensione massima deve essere positiva.");
        ct.ThrowIfCancellationRequested();

        var command = Gp32Packet.Command(Gp32Command.GetFile);
        var path = Gp32Packet.Path(MkGpPath(gpSource, isDir: false));
        Tx(command);
        Tx(path);

        var sizeReply = Rx();
        if (sizeReply[0] == (byte)Gp32Command.Refused)
        {
            // A real size whose low byte is 0xFF is indistinguishable here (Q5; needs a real-hardware hex capture).
            Idle();
            throw new FileNotFoundException($"File non trovato sulla GP32: '{Gp32Packet.Escape(gpSource)}'.");
        }

        var fileSize = Gp32Packet.ReadUInt32(sizeReply, 0);
        if (fileSize > maxSize)
            throw new Gp32ProtocolException("Il file GP32 supera la dimensione massima consentita.", sizeReply[0]);

        long totalRead = 0;
        while (totalRead < fileSize)
        {
            ct.ThrowIfCancellationRequested();
            Tx(Gp32Packet.Command(Gp32Command.GetSegment));
            var segmentReply = Rx();
            var segmentSize = Gp32Packet.ReadUInt32(segmentReply, 0);
            var remaining = fileSize - totalRead;
            if (segmentSize == 0 || segmentSize > remaining)
                throw new Gp32ProtocolException("Dimensione del segmento GP32 non valida.", segmentReply[0]);

            ct.ThrowIfCancellationRequested();
            Tx(Gp32Packet.Command(Gp32Command.GetData));
            uint segmentRead = 0;
            while (segmentRead < segmentSize)
            {
                ct.ThrowIfCancellationRequested();
                var data = Rx();
                var chunkSize = (int)Math.Min(Gp32UsbIdentity.PacketSize, segmentSize - segmentRead);
                await destination.WriteAsync(data.AsMemory(0, chunkSize), ct).ConfigureAwait(false);
                segmentRead += (uint)chunkSize;
                totalRead += chunkSize;
                progress?.Report(totalRead);

                if (totalRead < fileSize)
                    Tx(Gp32Packet.Ack());
            }
        }

        ct.ThrowIfCancellationRequested();
        Tx(Gp32Packet.Command(Gp32Command.GetEnd));
        Idle();
    }

    public static string ConvertTo83(string name, Func<int>? nextDigit = null) => Gp32Names.ToValid83(name, nextDigit);

    public async Task PutFileAsync(
        string localPath,
        string gpDestinationDir,
        string? fileName = null,
        IProgress<long>? progress = null,
        CancellationToken ct = default)
    {
        using var operation = Begin("put");
        var name = ConvertTo83(fileName ?? Path.GetFileName(localPath));
        var pathPacket = Gp32Packet.Path(MkGpPath(gpDestinationDir, isDir: true));
        var namePacket = BuildNamePacket(name);
        var data = await ReadLocalFileBoundedAsync(localPath, Gp32Limits.MaxFileSize, ct).ConfigureAwait(false);
        await PutDataCore(data, pathPacket, namePacket, progress, ct).ConfigureAwait(false);
    }

    public async Task PutDataAsync(
        byte[] data,
        string gpDestinationDir,
        string fileName,
        IProgress<long>? progress = null,
        CancellationToken ct = default)
    {
        using var operation = Begin("put");
        ArgumentNullException.ThrowIfNull(data);
        var pathPacket = Gp32Packet.Path(MkGpPath(gpDestinationDir, isDir: true));
        var namePacket = BuildNamePacket(fileName);
        await PutDataCore(data, pathPacket, namePacket, progress, ct).ConfigureAwait(false);
    }

    private static byte[] BuildNamePacket(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        if (!Gp32Names.IsValid83(fileName, isDirectory: false))
            throw new ArgumentException($"Nome file 8.3 non valido: '{Gp32Packet.Escape(fileName)}'.", nameof(fileName));
        return Gp32Packet.Name(fileName);
    }

    private Task PutDataCore(
        byte[] data,
        byte[] pathPacket,
        byte[] namePacket,
        IProgress<long>? progress,
        CancellationToken ct)
    {
        if (data.LongLength > Gp32Limits.MaxFileSize)
            throw new ArgumentException("Il file supera la dimensione massima consentita.", nameof(data));
        ct.ThrowIfCancellationRequested();

        var info = InfoCore();
        if (info.BytesFree < (uint)data.Length)
            throw new IOException($"Spazio insufficiente sulla SMC: {info.BytesFree} byte liberi, ne servono {data.Length}.");

        ct.ThrowIfCancellationRequested();
        Tx(Gp32Packet.Command(Gp32Command.PutInit));
        Tx(pathPacket);
        ExpectAck(Rx(), Gp32Command.PutDirAck, "put dir");

        Tx(namePacket);
        ExpectAck(Rx(), Gp32Command.PutNameAck, "put name");

        var sizePacket = new byte[Gp32UsbIdentity.PacketSize];
        Gp32Packet.WriteUInt32(sizePacket, 0, (uint)data.Length);
        Tx(sizePacket);
        ExpectAck(Rx(), Gp32Command.PutSizeAck, "put size");

        long done = 0;
        while (done < data.Length)
        {
            ct.ThrowIfCancellationRequested();
            var blockSize = (int)Math.Min(Gp32Limits.UploadBlockSize, data.Length - done);
            var blockPacket = new byte[Gp32UsbIdentity.PacketSize];
            Gp32Packet.WriteUInt32(blockPacket, 0, (uint)blockSize);
            Tx(blockPacket);
            ExpectAck(Rx(), Gp32Command.PutBlockAck, "put block");

            var sent = 0;
            while (sent < blockSize)
            {
                ct.ThrowIfCancellationRequested();
                var chunk = Math.Min(Gp32UsbIdentity.PacketSize, blockSize - sent);
                var dataPacket = new byte[Gp32UsbIdentity.PacketSize];
                Array.Copy(data, done, dataPacket, 0, chunk);
                Tx(dataPacket);
                sent += chunk;
                done += chunk;
                progress?.Report(done);
            }

            ExpectAck(Rx(), Gp32Command.PutSizeAck, "put end-block");
        }

        Tx(new byte[Gp32UsbIdentity.PacketSize]);
        ExpectAck(Rx(), Gp32Command.PutEnd, "put final");
        Idle();
        return Task.CompletedTask;
    }

    public void MkDir(string path)
    {
        using var operation = Begin("mkdir");
        CommandWithPathCore(Gp32Command.MkDir, Gp32Command.MkDirAck, MkGpPath(path, isDir: false), "mkdir");
    }

    public void RmDir(string path)
    {
        using var operation = Begin("rmdir");
        CommandWithPathCore(Gp32Command.RmDir, Gp32Command.RmDirAck, MkGpPath(path, isDir: true), "rmdir");
    }

    private void CommandWithPathCore(Gp32Command command, Gp32Command expected, string gpPath, string operation)
    {
        var commandPacket = Gp32Packet.Command(command);
        var pathPacket = Gp32Packet.Path(gpPath);
        Tx(commandPacket);
        Tx(pathPacket);
        var reply = Rx();
        if (reply[0] == (byte)Gp32Command.Refused)
        {
            Idle();
            throw Refused(operation, reply[0]);
        }
        ExpectAck(reply, expected, operation);
        Idle();
    }

    public FileEntry? FileInfo(string path)
    {
        using var operation = Begin("fileinfo");
        return FileInfoCore(path);
    }

    private FileEntry? FileInfoCore(string path)
    {
        var (directory, name) = SplitGpPath(path);
        var listing = DirListCore(string.IsNullOrEmpty(directory) ? null : directory);
        return listing.Entries.FirstOrDefault(entry => entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public static (string? Dir, string Name) SplitGpPath(string path) => GpPath.Split(path);

    public void RmFile(string path)
    {
        using var operation = Begin("rm");
        var deleteCommand = Gp32Packet.Command(Gp32Command.RmFile);
        var deletePath = Gp32Packet.Path(MkGpPath(path, isDir: false));
        var info = FileInfoCore(path);
        if (info is null)
            throw new FileNotFoundException($"File non trovato sulla GP32: '{Gp32Packet.Escape(path)}'.");
        if (info.IsDirectory)
            throw new InvalidOperationException($"Il percorso è una directory, non un file: '{Gp32Packet.Escape(path)}'.");

        Tx(deleteCommand);
        Tx(deletePath);
        var reply = Rx();
        if (reply[0] == (byte)Gp32Command.Refused)
        {
            Idle();
            throw Refused("rm", reply[0]);
        }
        ExpectAck(reply, Gp32Command.RmFileAck, "rm");
        Idle();
    }

    public void Format()
    {
        using var operation = Begin("format");
        var oldTimeout = _usb.ReadTimeoutMs;
        try
        {
            _usb.ReadTimeoutMs = FormatTimeoutMs;
            Tx(Gp32Packet.Command(Gp32Command.Format1));
            ExpectAck(Rx(), Gp32Command.Format2, "format step 1");
            ExpectAck(Rx(), Gp32Command.Format3, "format step 2");
            Idle();
        }
        finally
        {
            _usb.ReadTimeoutMs = oldTimeout;
        }
    }

    public void RunFile(string path)
    {
        using var operation = Begin("run");
        ArgumentNullException.ThrowIfNull(path);
        if (GpPath.IsGpPath(path))
            throw new ArgumentException($"Il percorso '{Gp32Packet.Escape(path)}' non è un file locale.", nameof(path));
        var fileData = ReadLocalFileBounded(path, Gp32Limits.MaxExecutableSize);

        RunFileBytesCore(fileData);
    }

    public void RunFileBytes(byte[] fileData)
    {
        using var operation = Begin("run");
        RunFileBytesCore(fileData);
    }

    private void RunFileBytesCore(byte[] fileData)
    {
        ArgumentNullException.ThrowIfNull(fileData);
        if (fileData.LongLength > Gp32Limits.MaxExecutableSize)
            throw new InvalidDataException("Il file eseguibile supera la dimensione massima consentita.");

        RunDataCore(FxeDecrypt.Decrypt(fileData, out _));
    }

    public void RunData(byte[] exe)
    {
        using var operation = Begin("run");
        RunDataCore(exe);
    }

    private void RunDataCore(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        if (exe.Length == 0)
            throw new ArgumentException("Il programma da eseguire è vuoto.", nameof(exe));
        if (exe.LongLength > Gp32Limits.MaxExecutableSize)
            throw new ArgumentException("Il programma supera la dimensione massima consentita.", nameof(exe));

        var command = Gp32Packet.Command(Gp32Command.RunExe);
        var header = new byte[Gp32UsbIdentity.PacketSize];
        Gp32Packet.WriteUInt32(header, Gp32Layout.RunSizeOffset, (uint)exe.Length);
        header[Gp32Layout.RunDummyPathLengthOffset] = Gp32Layout.RunDummyPathLength;
        Encoding.ASCII.GetBytes(Gp32Layout.RunDummyPath).CopyTo(header, Gp32Layout.RunDummyPathOffset);

        Tx(command);
        Tx(header);
        var reply = Rx();
        if (reply[0] is (byte)Gp32Command.Refused or (byte)Gp32Command.BadPath)
        {
            Idle();
            throw Refused("run", reply[0]);
        }

        for (var offset = 0; offset < exe.Length; offset += Gp32UsbIdentity.PacketSize)
        {
            var packet = new byte[Gp32UsbIdentity.PacketSize];
            var count = Math.Min(packet.Length, exe.Length - offset);
            Array.Copy(exe, offset, packet, 0, count);
            Tx(packet);
        }
        Idle();
    }

    private static byte[] ReadLocalFileBounded(string path, long maxSize)
    {
        var length = GetBoundedLocalFileLength(path, maxSize);

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                bufferSize: 4096, FileOptions.SequentialScan);
            var data = new byte[checked((int)length)];
            var offset = 0;
            while (offset < data.Length)
            {
                var read = stream.Read(data, offset, data.Length - offset);
                if (read == 0)
                    throw new IOException("Il file locale è stato modificato durante la lettura.");
                offset += read;
            }
            if (stream.ReadByte() != -1)
                throw new IOException("Il file locale è cresciuto durante la lettura.");
            return data;
        }
        catch (FileNotFoundException)
        {
            throw new FileNotFoundException($"File locale non trovato: '{Gp32Packet.Escape(path)}'.");
        }
        catch (IOException ex)
        {
            throw new IOException($"Impossibile leggere il file locale '{Gp32Packet.Escape(path)}'.", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new UnauthorizedAccessException($"Accesso negato al file locale '{Gp32Packet.Escape(path)}'.", ex);
        }
    }

    private static async Task<byte[]> ReadLocalFileBoundedAsync(string path, long maxSize, CancellationToken ct)
    {
        var length = GetBoundedLocalFileLength(path, maxSize);
        ct.ThrowIfCancellationRequested();

        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                bufferSize: 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var data = new byte[checked((int)length)];
            var offset = 0;
            while (offset < data.Length)
            {
                var read = await stream.ReadAsync(data.AsMemory(offset), ct).ConfigureAwait(false);
                if (read == 0)
                    throw new IOException("Il file locale è stato modificato durante la lettura.");
                offset += read;
            }
            ct.ThrowIfCancellationRequested();
            if (stream.ReadByte() != -1)
                throw new IOException("Il file locale è cresciuto durante la lettura.");
            return data;
        }
        catch (FileNotFoundException)
        {
            throw new FileNotFoundException($"File locale non trovato: '{Gp32Packet.Escape(path)}'.");
        }
        catch (IOException ex)
        {
            throw new IOException($"Impossibile leggere il file locale '{Gp32Packet.Escape(path)}'.", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new UnauthorizedAccessException($"Accesso negato al file locale '{Gp32Packet.Escape(path)}'.", ex);
        }
    }

    private static long GetBoundedLocalFileLength(string path, long maxSize)
    {
        long length;
        try
        {
            length = new FileInfo(path).Length;
        }
        catch (FileNotFoundException)
        {
            throw new FileNotFoundException($"File locale non trovato: '{Gp32Packet.Escape(path)}'.");
        }
        catch (DirectoryNotFoundException)
        {
            throw new FileNotFoundException($"File locale non trovato: '{Gp32Packet.Escape(path)}'.");
        }
        catch (IOException ex)
        {
            throw new IOException($"Impossibile leggere il file locale '{Gp32Packet.Escape(path)}'.", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new UnauthorizedAccessException($"Accesso negato al file locale '{Gp32Packet.Escape(path)}'.", ex);
        }

        if (length > maxSize)
            throw new IOException("Il file locale supera la dimensione massima consentita.");
        return length;
    }

    private void Tx(byte[] packet)
    {
        _inFlight = true;
        _usb.Write(packet);
    }

    private byte[] Rx()
    {
        var packet = _usb.Read();
        if (packet is null || packet.Length != Gp32UsbIdentity.PacketSize)
            throw new Gp32ProtocolException("Dimensione del pacchetto di risposta GP32 non valida.",
                packet is { Length: > 0 } ? packet[0] : null);
        return packet;
    }

    private static string FormatId(byte[] packet) =>
        Convert.ToHexString(packet.AsSpan(0, Gp32Layout.IdHexLength)).ToLowerInvariant();

    private void Idle() => _inFlight = false;

    private void ExpectAck(byte[] reply, Gp32Command expected, string operation)
    {
        if (reply[0] != (byte)expected)
            throw UnexpectedReply(operation, reply[0], expected);
    }

    private static Gp32ProtocolException UnexpectedReply(string operation, byte reply, Gp32Command? expected = null) =>
        expected is null
            ? new Gp32ProtocolException($"Risposta GP32 inattesa durante '{operation}': 0x{reply:X2}.", reply)
            : new Gp32ProtocolException($"GP32 {operation}: atteso ACK 0x{(byte)expected.Value:X2}, ricevuto 0x{reply:X2}.", reply);

    private static Gp32ProtocolException Refused(string operation, byte reply) =>
        new($"Operazione GP32 '{operation}' rifiutata (0x{reply:X2}).", reply);

    private OperationScope Begin(string operation)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            throw new InvalidOperationException("È già in corso un'operazione sul collegamento GP32.");

        var reason = Volatile.Read(ref _faultReason);
        if (reason is not null)
        {
            Volatile.Write(ref _busy, 0);
            throw new Gp32LinkFaultedException(reason);
        }

        return new OperationScope(this, operation);
    }

    private void End(string operation)
    {
        try
        {
            if (_inFlight)
                Interlocked.CompareExchange(ref _faultReason,
                    $"L'operazione '{operation}' si è interrotta a transazione aperta.", null);
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private sealed class OperationScope(Gp32Protocol owner, string operation) : IDisposable
    {
        private Gp32Protocol? _owner = owner;

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.End(operation);
    }
}
