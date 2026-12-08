using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace GP32.Link.Core.Protocol;

/// <summary>
/// Low-level USB transport using WinUSB (winusb.dll) via P/Invoke.
/// Includes detailed diagnostics: every API call logs its result and GetLastError.
/// </summary>
public sealed class UsbTransport : IDisposable
{
    // ── P/Invoke declarations ────────────────────────────────

    private static class Kernel32
    {
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateFile(
            string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition,
            uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll")]
        public static extern int GetLastError();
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

    // ── Constants ────────────────────────────────────────────

    private const uint GENERIC_READ  = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ  = 0x01;
    private const uint FILE_SHARE_WRITE = 0x02;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    // ── Fields ───────────────────────────────────────────────

    private IntPtr _fileHandle = IntPtr.Zero;
    private IntPtr _winUsbHandle = IntPtr.Zero;
    private bool _disposed;

    /// <summary>Diagnostic log — each entry is a step with result.</summary>
    public List<string> DiagLog { get; } = new();

    /// <summary>When true, logs hex dump of every USB packet sent/received.</summary>
    public bool VerboseHexDump { get; set; }

    public bool IsConnected => _winUsbHandle != IntPtr.Zero;

    private void Log(string msg)
    {
        DiagLog.Add(msg);
        Console.Error.WriteLine($"[USB] {msg}");
    }

    private static string HexDump(byte[] data, int maxBytes = 32)
    {
        var sb = new StringBuilder();
        int n = Math.Min(data.Length, maxBytes);
        for (int i = 0; i < n; i++) sb.Append($"{data[i]:X2} ");
        if (data.Length > maxBytes) sb.Append("...");
        return sb.ToString();
    }

    // ── Connect ──────────────────────────────────────────────

    public void Connect()
    {
        // Step 1: find device path
        Log("Step 1: searching device path for VID_0EB6&PID_3232...");
        string? path = FindDevicePath(Gp32UsbIdentity.VendorId, Gp32UsbIdentity.ProductId);
        if (path is null)
        {
            Log("FAIL: device path not found");
            throw new InvalidOperationException("GP32 non enumerata. Verifica cavo e PC-Link mode.");
        }
        Log($"OK: device path = {path}");

        // Step 2: CreateFile — try WITHOUT overlapped first, then WITH
        foreach (var useOverlapped in new[] { false, true })
        {
            uint flags = useOverlapped ? FILE_FLAG_OVERLAPPED : 0;
            Log($"Step 2: CreateFile (overlapped={useOverlapped})...");
            _fileHandle = Kernel32.CreateFile(path,
                GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, flags, IntPtr.Zero);

            if (_fileHandle == INVALID_HANDLE_VALUE || _fileHandle == IntPtr.Zero)
            {
                int err = Kernel32.GetLastError();
                Log($"FAIL: CreateFile error {err} ({new Win32Exception(err).Message})");
                continue;
            }
            Log($"OK: file handle = 0x{_fileHandle.ToInt64():X}");

            // Step 3: WinUsb_Initialize
            Log("Step 3: WinUsb_Initialize...");
            bool ok = WinUsb.WinUsb_Initialize(_fileHandle, out _winUsbHandle);
            if (!ok)
            {
                int err = Kernel32.GetLastError();
                Log($"FAIL: WinUsb_Initialize error {err} ({new Win32Exception(err).Message}), handle=0x{_fileHandle.ToInt64():X}");
                Kernel32.CloseHandle(_fileHandle);
                _fileHandle = IntPtr.Zero;
                continue; // try next flag combination
            }
            Log($"OK: WinUSB handle = 0x{_winUsbHandle.ToInt64():X}");
            break; // success
        }

        if (_winUsbHandle == IntPtr.Zero)
            throw new InvalidOperationException(
                "WinUsb_Initialize fallito con entrambi i flag. Vedi DiagLog per dettagli.");

        // Step 4: query interface descriptor
        Log("Step 4: WinUsb_QueryInterfaceSettings...");
        if (WinUsb.WinUsb_QueryInterfaceSettings(_winUsbHandle, 0, out var iface))
        {
            Log($"OK: interface class=0x{iface.bInterfaceClass:X2} endpoints={iface.bNumEndpoints} alt={iface.bAlternateSetting}");
        }
        else
        {
            int err = Kernel32.GetLastError();
            Log($"WARN: QueryInterfaceSettings error {err}");
        }

        // Step 5: query pipes
        Log("Step 5: enumerating pipes...");
        for (byte i = 0; i < 4; i++)
        {
            if (WinUsb.WinUsb_QueryPipe(_winUsbHandle, 0, i, out var pipe))
                Log($"  pipe[{i}]: id=0x{pipe.PipeId:X2} type={pipe.PipeType} maxpkt={pipe.MaximumPacketSize}");
        }
    }

    // ── I/O ──────────────────────────────────────────────────

    public void Write(ReadOnlySpan<byte> packet)
    {
        EnsureConnected();
        var buf = new byte[Gp32UsbIdentity.PacketSize];
        packet.CopyTo(buf);

        if (VerboseHexDump) Log($"TX >> {HexDump(buf)}");

        bool ok = WinUsb.WinUsb_WritePipe(_winUsbHandle, Gp32UsbIdentity.EndpointOut,
            buf, buf.Length, out int written, IntPtr.Zero);
        if (!ok)
        {
            int err = Kernel32.GetLastError();
            throw new IOException($"WritePipe error {err} ({new Win32Exception(err).Message})");
        }
        if (written != buf.Length)
            throw new IOException($"Write incompleto: {written}/{buf.Length}");
    }

    public byte[] Read()
    {
        EnsureConnected();
        var buf = new byte[Gp32UsbIdentity.PacketSize];
        bool ok = WinUsb.WinUsb_ReadPipe(_winUsbHandle, Gp32UsbIdentity.EndpointIn,
            buf, buf.Length, out int read, IntPtr.Zero);
        if (!ok)
        {
            int err = Kernel32.GetLastError();
            throw new IOException($"ReadPipe error {err} ({new Win32Exception(err).Message})");
        }
        if (read != Gp32UsbIdentity.PacketSize)
            throw new IOException($"Read incompleta: {read}/{Gp32UsbIdentity.PacketSize}");
        if (VerboseHexDump) Log($"RX << {HexDump(buf)}");
        return buf;
    }

    public void SendCommand(Gp32Command cmd)
    {
        var pkt = new byte[Gp32UsbIdentity.PacketSize];
        pkt[0] = (byte)cmd;
        Write(pkt);
    }

    public void SendCommandWithPath(Gp32Command cmd, string gpPath)
    {
        // Original protocol sends command and path as SEPARATE packets
        SendCommand(cmd);
        SendPath(gpPath);
    }

    /// <summary>Send just the path packet: [length][path bytes].</summary>
    public void SendPath(string gpPath)
    {
        var pkt = new byte[Gp32UsbIdentity.PacketSize];
        var pathBytes = Encoding.ASCII.GetBytes(gpPath);
        pkt[0] = (byte)pathBytes.Length;
        Array.Copy(pathBytes, 0, pkt, 1, Math.Min(pathBytes.Length, pkt.Length - 1));
        Write(pkt);
    }

    // ── Device path discovery ────────────────────────────────

    private static string? FindDevicePath(ushort vid, ushort pid)
    {
        var usbGuid = new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED"); // GUID_DEVINTERFACE_USB_DEVICE
        IntPtr hDevInfo = SetupApi.SetupDiGetClassDevs(ref usbGuid, null, IntPtr.Zero,
            SetupApi.DIGCF_PRESENT | SetupApi.DIGCF_DEVICEINTERFACE);
        if (hDevInfo == INVALID_HANDLE_VALUE) return null;

        try
        {
            var ifaceData = new SP_DEVICE_INTERFACE_DATA
            {
                cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
            };
            for (uint i = 0;
                 SetupApi.SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref usbGuid, i, ref ifaceData);
                 i++)
            {
                SetupApi.SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifaceData,
                    IntPtr.Zero, 0, out uint requiredSize, IntPtr.Zero);
                if (requiredSize == 0) continue;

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
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupApi.SetupDiDestroyDeviceInfoList(hDevInfo); }
        return null;
    }

    // ── Cleanup ──────────────────────────────────────────────

    private void EnsureConnected()
    {
        if (!IsConnected)
            throw new InvalidOperationException("Non connesso. Chiama Connect() prima.");
    }

    public void Disconnect()
    {
        if (_winUsbHandle != IntPtr.Zero)
        {
            WinUsb.WinUsb_Free(_winUsbHandle);
            _winUsbHandle = IntPtr.Zero;
        }
        if (_fileHandle != IntPtr.Zero && _fileHandle != INVALID_HANDLE_VALUE)
        {
            Kernel32.CloseHandle(_fileHandle);
            _fileHandle = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Disconnect();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
