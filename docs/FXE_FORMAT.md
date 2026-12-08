# GP32 .fxe format and how Link Studio edits it

Sources: the reverse-engineering notes in `gp32_reverse/fxegui` (`FORMAT_FXE.md`, `MECHANICS.md`), which cover the original fxegui 0.07 and its helpers `unfxe.exe` (`_parse_fxe`, `_fix_key`, `_decrypt_buffer`, `_raw_to_bmp`) and `b2fxec.exe` (header template at `0x42f824`, BMP import at `0x409e73`). All numbers are little-endian.

## Layout

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | signature `fxe ` (with the trailing space) |
| 4 | 4 | total file size as written by `b2fxec` (readers ignore it) |
| 8 | 4 | info size, `0x454` (readers ignore it) |
| 12 | 32 | title, zero padded, no terminator when 32 characters long |
| 44 | 32 | author, same rules |
| 76 | 16 | reserved; `b2fxec` writes `**StoneCracker**` |
| 92 | 1024 | icon: 32×32 palette indices, no BMP header |
| 1116 | 4 | payload size |
| 1120 | 4 | key size |
| 1124 | key size | key, stored XOR `0xFF` |
| 1124 + key size | payload size | payload; byte `i` is XOR `key[i mod key size]` |

The decoded payload is a GXB program, or a self-extracting FXP0/FXP2/FXP3 program made by `b2fxec`'s cruncher.

### Icon

- Palette: the fixed GP32 256-colour palette, 768 bytes of R,G,B, embedded as `src/GP32.Link.Core/Fxe/Assets/gpstd.act` (copied from `fxegui/app/Assets`). Index 17 is RGB (0,127,84), index 255 is white.
- Layout: the pixel at column `x`, row `y` from the top is `raw[x * 32 + (31 - y)]` (column-major, rows bottom-up). It matches `b2fxec`'s `.bmp` import (file row `r` bottom-up, column `c` goes to `icon[c * 32 + r]`).
- All code that depends on this layout is in `FxeIcon.RawToIndexed` / `IndexedToRaw`, covered by a test with an asymmetric pattern.

## What Link Studio does with it

- **Icons in the lists.** PC panel: the first 1124 bytes of each `.fxe` are read in the background. GP32 panel: no USB command is added; the icon appears for files whose header was already seen (uploaded or downloaded by this app, or opened with Details). Headers are kept in `%LOCALAPPDATA%\GP32.Link.WinUI\cache\fxe-headers`, keyed by GP32 path (case-insensitive) and file size.
- **Details dialog (toolbar, context menu, Alt+Enter).** Shows title, author, icon, sizes, key length, reserved tag and payload type (crunched FXP0/FXP2/FXP3, plain GPA program, or not recognized). On a PC file the pencil switches to edit mode for title, author and icon.
- **Files on the GP32 are read-only.** The file is downloaded once to `cache\fxe-tmp`, read and deleted. Nothing is written to the SMC.
- **Icon upload.** Any png/jpg/gif/bmp up to 20 MB. It is fitted inside 32×32 keeping its proportions (transparent margin becomes white), then each pixel takes the nearest palette colour, without dithering. A BMP that is already 32×32, 8 bit, uncompressed, with the GP32 palette on every used index is copied without any conversion.

### Safe write

Only bytes 12..1115 can change. The key, the sizes, the reserved bytes and the payload are never rewritten, so a crunched or a plain program stays exactly as it was.

1. The header is re-read and checked (signature, key size > 0, declared sizes fit in the file). Otherwise editing is refused.
2. The original 1124 bytes are copied to `%LOCALAPPDATA%\GP32.Link.WinUI\backups\fxe\<yyyyMMdd-HHmmss>_<file name>.hdr`. If the copy fails nothing is written.
3. The fields that actually changed are patched and written with one write.
4. The header is read back. If it differs, the original bytes are put back and the error is shown.

To restore by hand, write the backup over the start of the file (does not truncate):

```powershell
$h = [IO.File]::ReadAllBytes("backup.hdr")
$fs = [IO.File]::OpenWrite("game.fxe"); $fs.Write($h, 0, $h.Length); $fs.Close()
```

Each step of the dialog is written to the Log tab in the current language. One summary line per save (`command=fxe-edit`) goes to `logs\transfers.log`.

## Open questions

| ID | Question | How the app treats it |
|---|---|---|
| D1 | Does the GP32 run a `.fxe` whose payload is **plain** (not crunched), or only payloads crunched by `b2fxec` (FXP3 by default)? `fxegui` rebuilt writes plain payloads with key `FF`, never tested on hardware. `Gp32Protocol.RunFile` also sends the decrypted payload as it is. **No answer yet.** | The payload is never re-encoded. There is no "create .fxe from .gxb" and no recompression until D1 is settled on hardware. The Details dialog shows the payload type, so browsing a real collection gives evidence. |
| D2 | Meaning of the dword at offset 4 (`b2fxec` rewrites it after writing; the exact value is not confirmed) | Preserved as it is |
| D3 | Text encoding of title and author (Latin-1 assumed; Korean titles may be CP949) | Limit of 32 bytes, Latin-1 only. A field the user did not change is not rewritten, so other bytes survive |
| D4 | Icon orientation was derived from `unfxe` + `PVW32Con --r270` and `b2fxec`'s BMP import, not checked on a real console | Isolated in one place and locked by a test; check with a real `.fxe` |
| D5 | Which palette index, if any, is transparent on the GP32 | The icon is treated as opaque |
| D6 | GP32 header cache is keyed by path and size: two different games with the same path and size on different cards would show the same icon | Cosmetic only; refreshed by upload, download or Details |

Out of scope and unchanged: `FxeDecrypt` (it modifies its input array and does not bound-check the key size).
