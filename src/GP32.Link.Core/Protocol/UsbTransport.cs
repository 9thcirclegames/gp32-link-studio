using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace GP32.Link.Core.Protocol;

/// <summary>Low-level USB transport using WinUSB (winusb.dll) via P/Invoke.</summary>
public sealed class UsbTransport : IUsbTransport, IDisposable, IUsbLink
{
    private static class Kernel32
    {
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateFile(
            string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition,
            uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);
    }

    private static class SetupApi
    {
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SetupDiGetClassDevs(
            ref Guid ClassGuid, string? Enumerator, IntPtr hwndParent, uint Flags);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SetupDiEnumDeviceInterfaces(
            IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid ClassGuid,
            uint MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SetupDiGetDeviceInterfaceDetail(
            IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData,
            IntPtr DeviceInterfaceDetailData, uint DeviceInterfaceDetailDataSize,
            out uint RequiredSize, IntPtr DeviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

        public const uint DIGCF_PRESENT = 0x02;
        public const uint DIGCF_DEVICEINTERFACE = 0x10;
    }

    private static class WinUsb
    {
        private const string Dll = "winusb.dll";

        [DllImport(Dll, SetLastError = true)]
        public static extern bool WinUsb_Initialize(IntPtr DeviceHandle, out IntPtr InterfaceHandle);

        [DllImport(Dll, SetLastError = true)]
        public static extern bool WinUsb_Free(IntPtr InterfaceHandle);

        [DllImport(Dll, SetLastError = true)]
        public static extern bool WinUsb_SetPipePolicy(
            IntPtr InterfaceHandle, byte PipeID, uint PolicyType, uint ValueLength, ref uint Value);

        [DllImport(Dll, SetLastError = true)]
        public static extern bool WinUsb_QueryInterfaceSettings(
            IntPtr InterfaceHandle, byte AlternateInterfaceNumber,
            out USB_INTERFACE_DESCRIPTOR Descriptor);

        [DllImport(Dll, SetLastError = true)]
        public static extern bool WinUsb_QueryPipe(
            IntPtr InterfaceHandle, byte AlternateInterfaceNumber, byte PipeIndex,
            out USB_PIPE_INFORMATION PipeInfo);

        [DllImport(Dll, SetLastError = true)]
        public static extern bool WinUsb_ReadPipe(
            IntPtr InterfaceHandle, byte PipeID, byte[] Buffer, int BufferLength,
            out int LengthTransferred, IntPtr Overlapped);

        [DllImport(Dll, SetLastError = true)]
        public static extern bool WinUsb_WritePipe(
            IntPtr InterfaceHandle, byte PipeID, byte[] Buffer, int BufferLength,
            out int LengthTransferred, IntPtr Overlapped);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct USB_INTERFACE_DESCRIPTOR
    {
        public byte bLength;
        public byte bDescriptorType;
        public byte bInterfaceNumber;
        public byte bAlternateSetting;
        public byte bNumEndpoints;
        public byte bInterfaceClass;
        public byte bInterfaceSubClass;
        public byte bInterfaceProtocol;
        public byte iInterface;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct USB_PIPE_INFORMATION
    {
        public byte PipeType;
        public byte PipeId;
        public ushort MaximumPacketSize;
        public byte Interval;
    }

    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x01;
    private const uint FILE_SHARE_WRITE = 0x02;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint PIPE_TRANSFER_TIMEOUT = 0x03;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    private readonly object _lifecycleGate = new();
    private readonly DiagLogBuffer _diagLog = new(DiagLogBuffer.DiagLogCapacity);
    private IntPtr _fileHandle = IntPtr.Zero;
    private IntPtr _winUsbHandle = IntPtr.Zero;
    private int _disposed;
    private int _readTimeoutMs = DefaultTimeoutMs;
    private int _writeTimeoutMs = DefaultTimeoutMs;
    private int _redactionDepth;

    public const int DefaultTimeoutMs = 30_000;

    /// <summary>A snapshot of the newest diagnostic entries.</summary>
    public IReadOnlyList<string> DiagLog => _diagLog.Snapshot();

    /// <summary>Total number of diagnostic entries added during this transport's lifetime.</summary>
    public long DiagCount => _diagLog.TotalCount;

    /// <summary>Returns diagnostics added after a total-count cursor.</summary>
    public IReadOnlyList<string> DiagSince(long start) => _diagLog.Since(start);

    /// <summary>Enables hex dumps of packets sent and received.</summary>
    public bool VerboseHexDump { get; set; }

    /// <summary>Enables echoing diagnostic entries to standard error.</summary>
    public bool EchoToConsole { get; set; }

    public bool IsConnected
    {
        get
        {
            lock (_lifecycleGate)
                return _winUsbHandle != IntPtr.Zero;
        }
    }

    /// <summary>IN-pipe transfer timeout in milliseconds; must be positive because WinUSB treats zero as no timeout.</summary>
    public int ReadTimeoutMs
    {
        get => Volatile.Read(ref _readTimeoutMs);
        set
        {
            lock (_lifecycleGate)
            {
                ThrowIfDisposed();
                ValidateTimeout(value, nameof(ReadTimeoutMs));
                if (_winUsbHandle != IntPtr.Zero)
                    ApplyPipeTimeout(Gp32UsbIdentity.EndpointIn, value, "ReadTimeout");
                Volatile.Write(ref _readTimeoutMs, value);
            }
        }
    }

    /// <summary>OUT-pipe transfer timeout in milliseconds; must be positive because WinUSB treats zero as no timeout.</summary>
    public int WriteTimeoutMs
    {
        get => Volatile.Read(ref _writeTimeoutMs);
        set
        {
            lock (_lifecycleGate)
            {
                ThrowIfDisposed();
                ValidateTimeout(value, nameof(WriteTimeoutMs));
                if (_winUsbHandle != IntPtr.Zero)
                    ApplyPipeTimeout(Gp32UsbIdentity.EndpointOut, value, "WriteTimeout");
                Volatile.Write(ref _writeTimeoutMs, value);
            }
        }
    }

    /// <summary>Current number of active reply-redaction scopes.</summary>
    public int ReplyRedactionDepth => Math.Max(0, Volatile.Read(ref _redactionDepth));

    /// <summary>Adds a diagnostic entry to the bounded transport log.</summary>
    public void LogDiagnostic(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        Log(message);
    }

    private void Log(string message)
    {
        _diagLog.Add(message);
        if (EchoToConsole)
            Console.Error.WriteLine($"[USB] {message}");
    }

    private static void ValidateTimeout(int value, string parameterName)
    {
        // WinUSB interprets zero as no timeout, so reject it as well as negative values.
        if (value <= 0)
            throw new ArgumentOutOfRangeException(parameterName, "Il timeout deve essere maggiore di zero.");
    }

    private void ApplyPipeTimeout(byte pipe, int timeoutMs, string operation)
    {
        uint timeout = (uint)timeoutMs;
        if (WinUsb.WinUsb_SetPipePolicy(_winUsbHandle, pipe, PIPE_TRANSFER_TIMEOUT,
            sizeof(uint), ref timeout))
            return;

        int error = Marshal.GetLastWin32Error();
        Log($"FAIL: WinUsb_SetPipePolicy {operation} endpoint=0x{pipe:X2} error {error} ({new Win32Exception(error).Message})");
        throw UsbLinkException.FromWin32($"SetPipePolicy {operation}", error);
    }

    // ── Connect ──────────────────────────────────────────────

    public void Connect()
    {
        ThrowIfDisposed();
        lock (_lifecycleGate)
        {
            ThrowIfDisposed();
            if (_winUsbHandle != IntPtr.Zero)
                throw new InvalidOperationException("Il trasporto USB è già connesso.");

            try
            {
                Log($"Searching device path for {Gp32UsbIdentity.HardwareId}...");
                string? path = FindDevicePath(Gp32UsbIdentity.VendorId, Gp32UsbIdentity.ProductId);
                if (path is null)
                {
                    Log("FAIL: device path not found");
                    throw UsbLinkException.DeviceNotEnumerated("Connect (verifica cavo e PC-Link mode)");
                }
                Log($"OK: device path = {Gp32Packet.Escape(path)}");

                int lastError = 0;
                string lastOperation = "CreateFile";

                // Preserve both modes: the non-overlapped attempt is required for hardware compatibility.
                foreach (var useOverlapped in new[] { false, true })
                {
                    uint flags = useOverlapped ? FILE_FLAG_OVERLAPPED : 0;
                    Log($"CreateFile (overlapped={useOverlapped})...");
                    _fileHandle = Kernel32.CreateFile(path,
                        GENERIC_READ | GENERIC_WRITE,
                        FILE_SHARE_READ | FILE_SHARE_WRITE,
                        IntPtr.Zero, OPEN_EXISTING, flags, IntPtr.Zero);

                    if (_fileHandle == INVALID_HANDLE_VALUE || _fileHandle == IntPtr.Zero)
                    {
                        lastError = Marshal.GetLastWin32Error();
                        lastOperation = "CreateFile";
                        Log($"FAIL: CreateFile error {lastError} ({new Win32Exception(lastError).Message})");
                        _fileHandle = IntPtr.Zero;
                        continue;
                    }
                    Log($"OK: file handle = 0x{_fileHandle.ToInt64():X}");

                    Log("WinUsb_Initialize...");
                    bool initialized = WinUsb.WinUsb_Initialize(_fileHandle, out IntPtr interfaceHandle);
                    if (!initialized || interfaceHandle == IntPtr.Zero)
                    {
                        lastError = Marshal.GetLastWin32Error();
                        lastOperation = "WinUsb_Initialize";
                        Log($"FAIL: WinUsb_Initialize error {lastError} ({new Win32Exception(lastError).Message}), handle=0x{_fileHandle.ToInt64():X}");
                        if (interfaceHandle != IntPtr.Zero)
                        {
                            if (!WinUsb.WinUsb_Free(interfaceHandle))
                            {
                                int freeError = Marshal.GetLastWin32Error();
                                Log($"WARN: WinUsb_Free error {freeError}");
                            }
                        }
                        ReleaseFileHandle(logFailures: true);
                        continue;
                    }

                    _winUsbHandle = interfaceHandle;
                    Log($"OK: WinUSB handle = 0x{_winUsbHandle.ToInt64():X}");
                    break;
                }

                if (_winUsbHandle == IntPtr.Zero)
                    throw UsbLinkException.FromWin32(lastOperation, lastError);

                ApplyPipeTimeout(Gp32UsbIdentity.EndpointIn, _readTimeoutMs, "ReadTimeout");
                ApplyPipeTimeout(Gp32UsbIdentity.EndpointOut, _writeTimeoutMs, "WriteTimeout");

                Log("WinUsb_QueryInterfaceSettings...");
                if (WinUsb.WinUsb_QueryInterfaceSettings(_winUsbHandle, 0, out var iface))
                {
                    Log($"OK: interface class=0x{iface.bInterfaceClass:X2} endpoints={iface.bNumEndpoints} alt={iface.bAlternateSetting}");
                }
                else
                {
                    int error = Marshal.GetLastWin32Error();
                    Log($"WARN: QueryInterfaceSettings error {error}");
                }

                Log("Enumerating pipes...");
                for (byte i = 0; i < 4; i++)
                {
                    if (WinUsb.WinUsb_QueryPipe(_winUsbHandle, 0, i, out var pipe))
                    {
                        Log($"  pipe[{i}]: id=0x{pipe.PipeId:X2} type={pipe.PipeType} maxpkt={pipe.MaximumPacketSize}");
                    }
                    else
                    {
                        int error = Marshal.GetLastWin32Error();
                        Log($"WARN: QueryPipe[{i}] error {error}");
                    }
                }
            }
            catch
            {
                ReleaseHandles(logFailures: true);
                throw;
            }
        }
    }

    // ── I/O ──────────────────────────────────────────────────

    public void Write(ReadOnlySpan<byte> packet)
    {
        ThrowIfDisposed();
        if (packet.Length > Gp32UsbIdentity.PacketSize)
            throw new ArgumentException($"Il pacchetto supera {Gp32UsbIdentity.PacketSize} byte.", nameof(packet));

        lock (_lifecycleGate)
        {
            ThrowIfDisposed();
            EnsureConnected();
            var buf = new byte[Gp32UsbIdentity.PacketSize];
            packet.CopyTo(buf);

            if (VerboseHexDump)
                Log($"TX >> {HexDump(buf)}");

            bool ok = WinUsb.WinUsb_WritePipe(_winUsbHandle, Gp32UsbIdentity.EndpointOut,
                buf, buf.Length, out int written, IntPtr.Zero);
            if (!ok)
            {
                int error = Marshal.GetLastWin32Error();
                throw UsbLinkException.FromWin32("WritePipe", error);
            }
            if (written != buf.Length)
                throw UsbLinkException.ShortTransfer("WritePipe", written, buf.Length);
        }
    }

    public byte[] Read()
    {
        ThrowIfDisposed();
        lock (_lifecycleGate)
        {
            ThrowIfDisposed();
            EnsureConnected();
            var buf = new byte[Gp32UsbIdentity.PacketSize];
            bool ok = WinUsb.WinUsb_ReadPipe(_winUsbHandle, Gp32UsbIdentity.EndpointIn,
                buf, buf.Length, out int read, IntPtr.Zero);
            if (!ok)
            {
                int error = Marshal.GetLastWin32Error();
                throw UsbLinkException.FromWin32("ReadPipe", error);
            }
            if (read != Gp32UsbIdentity.PacketSize)
                throw UsbLinkException.ShortTransfer("ReadPipe", read, Gp32UsbIdentity.PacketSize);

            bool redacted = Volatile.Read(ref _redactionDepth) > 0;
            if (VerboseHexDump || redacted)
                Log(FormatPacket(buf, redacted));
            return buf;
        }
    }

    public void SendCommand(Gp32Command cmd)
    {
        ThrowIfDisposed();
        byte[] packet = Gp32Packet.Command(cmd);
        Write(packet);
    }

    public void SendCommandWithPath(Gp32Command cmd, string gpPath)
    {
        ThrowIfDisposed();
        byte[] commandPacket = Gp32Packet.Command(cmd);
        byte[] pathPacket = Gp32Packet.Path(gpPath);
        Write(commandPacket);
        Write(pathPacket);
    }

    /// <summary>Send just the path packet: [length][path bytes].</summary>
    public void SendPath(string gpPath)
    {
        ThrowIfDisposed();
        byte[] packet = Gp32Packet.Path(gpPath);
        Write(packet);
    }

    /// <summary>Formats a packet for diagnostics without exposing reply bytes when redacted.</summary>
    public static string FormatPacket(byte[] packet, bool redacted)
    {
        ArgumentNullException.ThrowIfNull(packet);
        return redacted
            ? $"RX << (redacted, {packet.Length} bytes)"
            : $"RX << {HexDump(packet)}";
    }

    private static string HexDump(byte[] data, int maxBytes = 32)
    {
        var sb = new StringBuilder();
        int count = Math.Min(data.Length, maxBytes);
        for (int i = 0; i < count; i++)
            sb.Append($"{data[i]:X2} ");
        if (data.Length > maxBytes)
            sb.Append("...");
        return sb.ToString();
    }

    // ── Device path discovery ────────────────────────────────

    private static string? FindDevicePath(ushort vid, ushort pid)
    {
        var usbGuid = new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED"); // GUID_DEVINTERFACE_USB_DEVICE
        IntPtr hDevInfo = SetupApi.SetupDiGetClassDevs(ref usbGuid, null, IntPtr.Zero,
            SetupApi.DIGCF_PRESENT | SetupApi.DIGCF_DEVICEINTERFACE);
        if (hDevInfo == INVALID_HANDLE_VALUE)
        {
            _ = Marshal.GetLastWin32Error();
            return null;
        }

        try
        {
            var ifaceData = new SP_DEVICE_INTERFACE_DATA
            {
                cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
            };
            bool hasNext;
            for (uint i = 0;
                 (hasNext = SetupApi.SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref usbGuid, i, ref ifaceData));
                 i++)
            {
                bool sizeQuerySucceeded = SetupApi.SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifaceData,
                    IntPtr.Zero, 0, out uint requiredSize, IntPtr.Zero);
                if (!sizeQuerySucceeded)
                {
                    _ = Marshal.GetLastWin32Error();
                }
                if (requiredSize == 0)
                    continue;

                IntPtr buf = Marshal.AllocHGlobal((int)requiredSize);
                try
                {
                    Marshal.WriteInt32(buf, 8); // cbSize for x64
                    if (SetupApi.SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifaceData,
                        buf, requiredSize, out _, IntPtr.Zero))
                    {
                        string path = Marshal.PtrToStringUni(IntPtr.Add(buf, 4)) ?? "";
                        if (path.Contains($"vid_{vid:X4}", StringComparison.OrdinalIgnoreCase) &&
                            path.Contains($"pid_{pid:X4}", StringComparison.OrdinalIgnoreCase))
                            return path;
                    }
                    else
                    {
                        _ = Marshal.GetLastWin32Error();
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }

            if (!hasNext)
            {
                _ = Marshal.GetLastWin32Error();
            }
        }
        finally
        {
            if (!SetupApi.SetupDiDestroyDeviceInfoList(hDevInfo))
            {
                _ = Marshal.GetLastWin32Error();
            }
        }
        return null;
    }

    // ── Cleanup and redaction ────────────────────────────────

    private void EnsureConnected()
    {
        if (_winUsbHandle == IntPtr.Zero)
            throw new InvalidOperationException("Non connesso. Chiama Connect() prima.");
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(UsbTransport));
    }

    public void Disconnect()
    {
        lock (_lifecycleGate)
            ReleaseHandles(logFailures: true);
    }

    public IDisposable RedactReplies()
    {
        ThrowIfDisposed();
        Interlocked.Increment(ref _redactionDepth);
        return new RedactionScope(this);
    }

    private void EndRedaction()
    {
        Interlocked.Decrement(ref _redactionDepth);
    }

    private void ReleaseFileHandle(bool logFailures)
    {
        if (_fileHandle == IntPtr.Zero || _fileHandle == INVALID_HANDLE_VALUE)
            return;

        IntPtr handle = _fileHandle;
        _fileHandle = IntPtr.Zero;
        bool closed = Kernel32.CloseHandle(handle);
        if (!closed && logFailures)
        {
            int error = Marshal.GetLastWin32Error();
            Log($"WARN: CloseHandle error {error}");
        }
    }

    private void ReleaseHandles(bool logFailures)
    {
        if (_winUsbHandle != IntPtr.Zero)
        {
            IntPtr handle = _winUsbHandle;
            _winUsbHandle = IntPtr.Zero;
            bool freed = WinUsb.WinUsb_Free(handle);
            if (!freed && logFailures)
            {
                int error = Marshal.GetLastWin32Error();
                Log($"WARN: WinUsb_Free error {error}");
            }
        }
        ReleaseFileHandle(logFailures);
    }

    private void Dispose(bool disposing)
    {
        lock (_lifecycleGate)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;
            Volatile.Write(ref _disposed, 1);
            ReleaseHandles(logFailures: disposing);
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    ~UsbTransport()
    {
        ReleaseHandles(logFailures: false);
    }

    private sealed class RedactionScope : IDisposable
    {
        private UsbTransport? _owner;

        public RedactionScope(UsbTransport owner) => _owner = owner;

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.EndRedaction();
    }
}
