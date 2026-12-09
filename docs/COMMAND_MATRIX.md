# GP32 PC-Link protocol reference

This reference describes packet construction and validation in `GP32.Link.Core`. Behavior that depends on a real GP32, its firmware or its Windows driver is marked **UNVERIFIED**; source-level handling is not proof of hardware acceptance.

## Commands and replies

All protocol packets are 256 bytes. The command byte is at offset 0; the transport pads shorter writes with zeroes and requires full-size reads and writes.

| Command | Request sequence | Reply handling in the code |
|---------|------------------|----------------------------|
| `info` | `0x20` | Requires `0x21`; reads capacity, bytes used and bytes free as little-endian 32-bit values at offsets 1, 5 and 9. |
| `ls` | `0x95` + `[length][path\]` | Accepts `0x96` entries and sends `0x03` after each; stops on `0x97` or `0xFF`. |
| `get` | `0x70` + `[length][path]`; repeated `0x71` / `0x72` exchanges; `0x03` between data chunks; finish with `0x73` | The initial size packet is read as LE32; a first byte of `0xFF` is treated as not found. See Q5 below. |
| `put` | `0xD0` + path; name; LE32 size; block-size/data packets; final zero packet | Expects `0xD1`, `0xD7`, `0xD2`, then `0xD3` per block and `0xD2` after its data, ending with `0xD4`. Blocks are at most 256 KiB. |
| `mkdir` | `0xA0` + `[length][path]` | Expects `0xA1`; `0xFF` is treated as refused. |
| `rmdir` | `0xB0` + `[length][path\]` | Expects `0xB1`; `0xFF` is treated as refused. |
| `rm` | `0xC0` + `[length][path]` | First lists the parent and rejects a missing path or a directory; then expects `0xC1`, with `0xFF` treated as refused. |
| `ids` | `0xE1`, `0xE0`, `0x42`, `0x43` in sequence | Reads four 256-byte replies without checking their opcode; the first 16 bytes of the first two become hex IDs, and the latter two are bounded ASCII-Z strings. Reply logging is redacted. |
| `end` | `0x10` | Sends the command without reading a reply. |
| `run` | `0xEE` + size and dummy-path header + executable data packets | Reads one reply; `0xFF` and `0xFE` are treated as refused, while any other byte is accepted. A success opcode is undocumented. |
| `format` | `0x80` | Requires `0x81`, then `0x82`. Treat as potentially destructive; **UNVERIFIED on hardware:** actual effect. |

`0xFF` is handled as a refusal by `mkdir`, `rmdir`, `rm` and `run`, as a directory-list terminator, and as the initial `get` not-found marker. `0xFE` is named `BadPath`; `run` treats it as refused, while other commands that expect a specific ACK report it as an unexpected reply. The meaning and use of these replies by real firmware are **UNVERIFIED**.

## Validation and limits

### Directory listings

- An entry packet must be exactly 256 bytes. Its kind byte must be `0` (file) or `1` (directory).
- The name length must be 1–249 bytes. The name must contain printable ASCII (`0x20`–`0x7E`) and cannot contain `\`, `/` or `:`. The four-byte size field must fit after the name.
- Exact names `.` and `..` are omitted. Each valid entry, including either omitted name and entries past the cap, is acknowledged with `0x03`.
- At most `Gp32Limits.MaxListingEntries` entries are retained. Further entries are acknowledged and discarded until `0x97` or `0xFF`; `ListDirectory` returns `IsTruncated = true`. A missing terminator within 65,536 reply packets raises a protocol error.
- `0x97` and `0xFF` are both accepted as listing terminators. A listing cut short by `0xFF` after some entries is also accepted as complete because `0xFF` is a documented terminator. **UNVERIFIED on hardware:** if real cards never send `0xFF` after entries, this should be treated as an error. Because `0xFF` is also the documented refusal marker, an empty folder and a refused listing are indistinguishable; capture `ls` of an empty folder and a nonexistent folder with `gp32test ls ... --hex`.
- An SMC → PC mirror shows deletion counts before confirmation and sends PC deletions to the Recycle Bin, so a truncated listing cannot silently destroy data (see [S8 in SYNC.md](SYNC.md#open-questions)).
- Listing names are not required to pass the separate DOS 8.3 filename check.

### Paths and file transfers

- A path/name text packet accepts printable ASCII only, up to 254 characters/bytes. Byte 0 stores the length, bytes follow, and the fixed 256-byte packet leaves a trailing zero. The code does not emit a 255-byte path; whether firmware accepts that longer value is **UNVERIFIED**. The sync walker also applies its separate 245-character relative-path limit; the protocol packet builder does not apply that sync limit.
- The path builder recognizes an exact lower-case `gp:\` prefix and emits it for paths without one. **UNVERIFIED:** whether real firmware accepts other path capitalization or forms.
- `get` accepts a segment only when `0 < segment size <= bytes remaining`. Its maximum file size defaults to 256 MiB. The initial size reply's first byte `0xFF` means “not found” in the current code, but a real size whose low byte is `0xFF` is indistinguishable. **UNVERIFIED:** Q5 needs a real-hardware hex capture of a not-found reply, for example `gp32test get gp:\NOPE.TXT x --hex`.
- `put` checks free space from the SMC info reply before starting. `PutDataAsync` requires a valid DOS 8.3 file name: a 1–8 character stem, optionally followed by a dot and a 1–3 character extension; allowed characters are letters, digits and ``!#$%&'()-@^_`{}~``. `PutFileAsync` converts the source name with `ConvertTo83`; `PutDataAsync` rejects an invalid name. The transfer limit is 256 MiB. **UNVERIFIED:** whether real SMC firmware accepts these names.

### Running a program

The UI passes a selected PC file directly to `RunFile`; a selected SMC file is read into memory with `GetFileAsync` and passed to `RunFileBytes`. Both Core paths decrypt the FXE bytes before sending the `0xEE` header and executable packets. The 16 MiB cap, `Gp32Limits.MaxExecutableSize`, applies to both the FXE input and decrypted executable as a conservative software bound and also bounds Run's memory use while the card file is buffered, copied and decrypted. Any hardware memory figure for the GP32 is an external premise to be verified, not a basis established by this repository. **UNVERIFIED on hardware:** the cap and running either source. The success-reply opcode is undocumented; the implementation accepts any reply other than `0xFF` or `0xFE`.

## Timeouts and link errors

`UsbTransport` sets WinUSB `PIPE_TRANSFER_TIMEOUT` to 30 seconds by default for both IN and OUT pipes. The timeout setters require a positive value and reject `0`, which WinUSB treats as no timeout. The 30-second limit is per packet transfer, not per transaction: a faulty device that answers just before each timeout can keep a session busy for a long time. There is no operation-wide deadline (accepted risk); cancellation acts between sync steps only. `Format` temporarily raises the read-pipe timeout to 120 seconds per transfer; its write-pipe timeout remains 30 seconds.

| Win32 error | Typed classification |
|-------------|----------------------|
| `121`, `1460` | Timeout |
| `1167`, `433` | Device gone |
| `31`, `22`, `1117` | Device failure |
| `995` | Aborted |
| `6` | Invalid handle |
| Any other code | Other |

Every `UsbLinkException`, including a short transfer, requires reconnection. The application uses exception types, not message text, to decide whether to close the session. If a command exits while a transaction is in flight, the protocol instance becomes faulted and refuses further commands; a new session is required.

The previously documented requirement for an overlapped `CreateFile` remains **UNVERIFIED**. Connection still tries a non-overlapped handle first and then one with `FILE_FLAG_OVERLAPPED`.
