using GP32.Link.Core.Protocol;

namespace GP32.Link.Tests;

internal sealed class FakeTransport : IUsbTransport
{
    private readonly object _gate = new();
    private readonly Queue<Func<byte[]>> _reads = new();
    private readonly List<byte[]> _writes = [];
    private readonly List<int> _timeoutAssignments = [];
    private int _readTimeoutMs = 1_000;
    private int _redactDepth;
    private int _redactedReadCount;

    public bool IsConnected => true;

    public int ReadTimeoutMs
    {
        get => Volatile.Read(ref _readTimeoutMs);
        set
        {
            Volatile.Write(ref _readTimeoutMs, value);
            lock (_gate)
                _timeoutAssignments.Add(value);
        }
    }

    public IReadOnlyList<byte[]> Writes
    {
        get
        {
            lock (_gate)
                return _writes.Select(packet => (byte[])packet.Clone()).ToArray();
        }
    }

    public IReadOnlyList<int> TimeoutAssignments
    {
        get
        {
            lock (_gate)
                return _timeoutAssignments.ToArray();
        }
    }

    public int RedactDepth => Volatile.Read(ref _redactDepth);
    public int RedactedReadCount => Volatile.Read(ref _redactedReadCount);
    public int RemainingReads
    {
        get
        {
            lock (_gate)
                return _reads.Count;
        }
    }

    public void Write(ReadOnlySpan<byte> packet)
    {
        lock (_gate)
            _writes.Add(packet.ToArray());
    }

    public byte[] Read()
    {
        Func<byte[]> next;
        lock (_gate)
        {
            if (_reads.Count == 0)
                throw new InvalidOperationException("The fake transport read script is empty.");
            next = _reads.Dequeue();
        }

        if (RedactDepth > 0)
            Interlocked.Increment(ref _redactedReadCount);
        return next();
    }

    public IDisposable RedactReplies()
    {
        Interlocked.Increment(ref _redactDepth);
        return new RedactionScope(this);
    }

    public void Reply(byte[] packet) => Enqueue(() => packet);

    public void Reply(byte opcode) => Reply(Packet(opcode));

    public void Reply(Func<byte[]> hook) => Enqueue(hook);

    public void ThrowOnRead(Exception exception) => Enqueue(() => throw exception);

    private void Enqueue(Func<byte[]> read)
    {
        lock (_gate)
            _reads.Enqueue(read);
    }

    private void EndRedaction() => Interlocked.Decrement(ref _redactDepth);

    public static byte[] Packet(byte firstByte = 0)
    {
        var packet = new byte[Gp32UsbIdentity.PacketSize];
        packet[0] = firstByte;
        return packet;
    }

    public static byte[] UInt32(uint value, int offset = 0)
    {
        var packet = Packet();
        Gp32Packet.WriteUInt32(packet, offset, value);
        return packet;
    }

    public static byte[] Entry(byte kind, string name, uint size = 0)
    {
        var packet = Packet((byte)Gp32Command.DirEntry);
        packet[Gp32Layout.DirectoryEntryKindOffset] = kind;
        packet[Gp32Layout.DirectoryEntryNameLengthOffset] = (byte)name.Length;
        for (var index = 0; index < name.Length; index++)
            packet[Gp32Layout.DirectoryEntryNameOffset + index] = (byte)name[index];
        Gp32Packet.WriteUInt32(packet, Gp32Layout.DirectoryEntryNameOffset + name.Length, size);
        return packet;
    }

    public static byte[] Info(uint free = 1_000)
    {
        var packet = Packet((byte)Gp32Command.SmcInfoReply);
        Gp32Packet.WriteUInt32(packet, Gp32Layout.InfoCapacityOffset, 2_000);
        Gp32Packet.WriteUInt32(packet, Gp32Layout.InfoBytesUsedOffset, 1_000);
        Gp32Packet.WriteUInt32(packet, Gp32Layout.InfoBytesFreeOffset, free);
        return packet;
    }

    private sealed class RedactionScope(FakeTransport owner) : IDisposable
    {
        private FakeTransport? _owner = owner;
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.EndRedaction();
    }
}
