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

- **Icons in the lists.** PC panel: the first 1124 bytes of each `.fxe` are read in the background. GP32 panel: no USB command is added; the icon appears for files whose header was already seen (uploaded or downloaded by this app, or opened with Details). Headers are kept in `%LOCALAPPDATA%\GP32.Link.WinUI\cache\fxe-headers`, keyed by a hash of the SMC id and capacity, GP32 path (case-insensitive) and file size. `FxeHeaderCache.DefaultMaxEntries` sets the 2,000-entry pruning threshold and `FxeHeaderCache.DefaultMaxAge` sets the 180-day age threshold. Pruning starts once when `SetGp32Card` initializes the card on connection, then after every 200 successful stores (`PruneEveryStores`), so the cache can briefly exceed either threshold; legacy `.hdr` files using the old key scheme are pruned too. Cards that report no usable SMC id share one cache bucket per capacity. Whether real cards report distinct ids is **UNVERIFIED on hardware**: do two real cards report different ids?
- **Details dialog (toolbar, context menu, Alt+Enter).** Shows title, author, icon, sizes, key length, reserved tag and payload type (crunched FXP0/FXP2/FXP3, plain program starting with `GPA` or with the GXB header bytes `0E 00 00 EA`, or not recognized). On a PC file the pencil switches to edit mode for title, author and icon.
- **Files on the GP32 are read-only.** The file is downloaded once to `cache\fxe-tmp`, read and deleted. Nothing is written to the SMC.
- **Icon upload.** PNG, JPG, JPEG, GIF or BMP images up to 20 MiB are accepted, with a limit of 16 megapixels and 8,192 px on each side. For images that need conversion, the importer reads and checks the image header before decoding. It decodes the same bytes that passed preflight. The image is fitted inside 32×32 while keeping its proportions (transparent margin becomes white), then each pixel takes the nearest palette colour, without dithering. EXIF orientation is applied to the final 32×32 canvas; animated GIFs import their first frame only. A BMP that is already 32×32, 8 bit, uncompressed, with the GP32 palette on every used index is copied without any conversion.

### Safe write

Only bytes 12..1115 can change. The key, the sizes, the reserved bytes and the payload are never rewritten, so a crunched or a plain program stays exactly as it was. File symlinks are resolved to their final target and that target is edited; replacing it breaks hard links, so other hard-link names continue to refer to the old file object.

The save sequence is:

1. Validate the requested icon, resolve the full target path, then open the target for reading and writing with `FileShare.Read`. Record its length and UTC last-write timestamp.
2. Read and validate the 1124-byte header: signature, positive key size, non-negative payload size, declared data fitting in the file, and total file size no greater than `FxeLayout.MaxFileSize`. Invalid files are not edited.
3. Patch only fields that changed, validating changed text fields. If nothing changed, return without writing a backup or temporary copy.
4. Copy the original 1124-byte header to `%LOCALAPPDATA%\GP32.Link.WinUI\backups\fxe\<yyyyMMdd-HHmmss>_<file name>.hdr`. If this backup cannot be written, the save stops. The `.hdr` backup is kept after the save.
5. Create a uniquely named `~*.tmp` beside the target, write the patched header and copy the untouched remainder of the original file into it, while calculating a SHA-256 hash of that remainder. Flush the complete temporary file to disk.
6. Close the original after the copy and flush complete. A close error is reported as `ReadFailed`.
7. Reopen the temporary file and verify its exact length, patched header and SHA-256 hash of the unchanged remainder. A mismatch is reported as `VerifyFailedRestored`; despite that legacy enum name, the original file has never been touched.
8. Compare the closed source's current length and last-write timestamp with the recorded values. If either changed, report `FileChanged` and do not replace the target. Then copy the target's file attributes to the temporary copy and call `File.Replace`, with a uniquely named `~*.old` in the same folder as its backup path. Sharing violations are retried up to three times, 150 ms apart. On success, the old copy is removed.
9. If replacement fails while the target still exists, report the mapped write failure. If the target path is missing, try moving the complete temporary copy into place; if that fails, try restoring the `.old` copy. If neither operation restores the path, keep the surviving complete `.old` or `.tmp` file and report its path as the recovery file.

The target is never modified while the temporary copy is being written or checked. Failures are reported with these states:

| Report | State of the user's file |
|---|---|
| `InvalidSizes` or invalid edit | Save is refused before replacement; the target is untouched. |
| `BackupFailed` | The header backup could not be made; the target is untouched. |
| `ReadFailed` | The source could not be read; the target is untouched. A `.hdr` may already exist if the error happened while copying the file. |
| `FileNotWritable` | The file or folder could not be opened or written; the target has not been replaced. |
| `WriteFailed` | Writing or replacing failed; the original is still at the target path, or its complete `.old` copy was restored there. |
| `VerifyFailedRestored` | The temporary copy did not pass verification; the original was never touched. |
| `FileChanged` | The target's recorded length or timestamp changed during preparation; the current file is left as found and Link Studio's edits are not applied. |
| `VerifyFailedNotRestored` | The target path is missing and automatic recovery failed. The complete surviving file is named in the message; the original header backup remains available separately. |

The file and its folder must be writable, and the folder needs enough free space for a complete same-folder copy. Read-only files, sharing locks, network filesystems and removable volumes can prevent the open or atomic replace; support for network and removable volumes depends on the filesystem/provider, and the save fails rather than falling back to in-place writes. `LastWriteTime` becomes the save time on purpose. The target's file attributes are copied to the temporary file before replacement. `File.Replace` uses `ignoreMetadataErrors: false`, so if target ACL/metadata cannot be carried over to the replacement, the save is refused and the original stays in place. This fail-closed behavior is **UNVERIFIED on Windows**, including on FAT/exFAT/SMB volumes. After a hard kill, once the target is present and verified, leftover `~*.tmp` and `~*.old` files are safe to delete. Keep any file named by a `VerifyFailedNotRestored` message until it has been recovered.

### Known limits

- The source is closed before the stamp comparison and replacement. A concurrent writer after the stamp check but before the swap could still have its change overwritten by the prepared copy. The length and last-write-time stamp narrow this window but are not a complete guard: a same-length update with a restored timestamp evades it. This is accepted; guarding stable file identity would require Windows file-ID APIs.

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
| D6 | Is the SMC id unique per physical card? **UNVERIFIED on hardware**: do two real cards report different ids? | Cache keys include a hash of SMC id and capacity, then path and size. Cards with no usable id share one bucket per capacity; the cache is cosmetic and refreshed by upload, download or Details. |

`FxeDecrypt` validates signed input with `FxeHeader.Parse` and `CheckSizes`, decrypts a copy without changing the caller's array, and throws `FxeException` for malformed FXE input. Input without the `fxe ` signature is returned unchanged.
