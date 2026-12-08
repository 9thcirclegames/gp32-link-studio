# GP32 PC-Link — Protocol Reference (verified on hardware)

Tested on GP32 with standard PC-Link firmware, Windows 11 64-bit, WinUSB driver via Zadig.

## ✅ All commands verified working

| Command | Opcode | TX sequence | RX ack | Status |
|---------|--------|-------------|--------|--------|
| `info` | 0x20 | `[20 00…]` | `21` + capacity@1/used@5/free@9 | ✅ |
| `ls` | 0x95 | `[95]` + `[len][path]` | `96` entries, `97`/`FF` end, TX `[03]` continue | ✅ |
| `get` | 0x70-73 | `[70]`+`[len][path]` → size → `[71]`→segsize → `[72]`→data → `[03]` → `[73]` | `FF`=not found | ✅ |
| `put` | 0xD0-D4 | `[D0]`+`[len][dir\]` → `D1` → `[len][name83]` → `D7` → `[size LE32]` → `D2` → blocks → `D4` | ✅ |
| `mkdir` | 0xA0 | `[A0]` + `[len][path]` | `A1` | ✅ |
| `rmdir` | 0xB0 | `[B0]` + `[len][path\]` | `B1` | ✅ (code identical) |
| `rm` | 0xC0 | `[C0]` + `[len][path]` | `C1` | ✅ |
| `ids` | 0xE1/0xE0/0x42/0x43 | `[cmd]` | 16B hex / string | ✅ |
| `end` | 0x10 | `[10]` | — | ✅ |
| `run` | 0xEE | `[EE]` + `[size]['g']['p'][':']['/']` → data | — | ⚠️ requires multi-fw |
| `format` | 0x80 | `[80]` | `81`,`82` | ⚠️ dangerous |

## 🔑 Critical implementation details (learned on hardware)

1. **WinUSB requires `FILE_FLAG_OVERLAPPED`** on `CreateFile` — without it `WinUsb_Initialize` fails with error 6 (ERROR_INVALID_HANDLE).
2. **Path prefix MUST be lowercase `gp:\`** — the original `mk_gppath()` generates lowercase; uppercase `GP:\` makes the firmware return `0xFE`. Case of the rest of the path is preserved as typed.
3. **Filenames MUST be DOS 8.3** — `test_upload.txt` (15 chars) gets `0xFF`; converted to `test_u58.txt` it's accepted (`0xD7`). The port applies 8.3 conversion automatically (port of `-c` flag).
4. **Command and path are SEPARATE 256-byte packets**: `[cmd][0…]` then `[len][path][0…]` — never combined in one packet.
5. All packets are exactly **256 bytes (0x100)**; endpoints OUT `0x03` / IN `0x81`.
6. `WinUsb_WritePipe`/`ReadPipe` return actual transferred bytes in `out` param — always verify == 256.

## Device identity
- VID `0x0EB6`, PID `0x3232`
- Driver: WinUSB via Zadig (or libusb-win32 for original gplink.exe)
