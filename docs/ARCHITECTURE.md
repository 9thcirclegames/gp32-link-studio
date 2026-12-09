# Architecture

## Layers

- **Core** (`src/GP32.Link.Core`) contains the PC-Link protocol, WinUSB transport contract, FPK and FXE readers, FXE editing and caching, synchronization planner and runner, settings, logging, localization and small UI-independent helpers. It has no WinUI dependency.
- **WinUI** (`src/GP32.Link.WinUI`) provides the Windows desktop application. ViewModels coordinate Core operations, Views contain XAML and window event handling, and Services adapt shell icons, dialogs, file picking, the recycle bin, window placement and the USB session.
- **Tools** (`tools/Gp32Test`) contains the diagnostic command-line program. It uses WinUSB through Core only; no libusb component is used or distributed.
- **Tests** (`tests/GP32.Link.Tests`) exercises Core behavior with xUnit, local fixtures and fakes. The solution also includes the WinUI and command-line projects, but the Core test project is separate from those app projects.

## Session, protocol and transport

`Gp32Session` owns one published link and protocol instance. Its factory must create a fresh `IUsbLink` for each connection; each connect or disconnect advances a monotonic generation, which lets callers reject results from an older connection. A single `SemaphoreSlim` serializes connect, command and disconnect work so only one protocol operation uses the device at a time.

`IUsbTransport` exchanges fixed 256-byte packets. `Gp32Protocol` builds commands, validates replies, bounds listings and transfers, and marks a transaction faulted if an incomplete operation leaves packet position uncertain. `UsbTransport` implements the Windows WinUSB calls, endpoint setup and per-pipe timeout policy. Typed exceptions distinguish USB failures, protocol failures, a faulted transaction and session states such as link lost or superseded; UI behavior does not infer a disconnect from message text.

Closing the window only persists settings. It does not send `EndLinkMode`, cancel running work, or disconnect the session; process exit releases the OS USB handle, but the console is not told to leave PC-Link mode and an interrupted transfer may remain incomplete. A safe shutdown change must block close, cancel active work, wait for queued USB work to finish, and disconnect the session before allowing the window to close.

## Synchronization

`TreeWalker` scans stores into relative-path trees under depth and entry limits. `SyncPlanner` is a pure planner: it compares PC and SMC snapshots and produces immutable steps for union or either mirror direction without performing I/O. `SyncRunner` executes those steps through two `ISyncStore` implementations, receives conflict choices through `IConflictResolver`, and reports typed progress, events, failures and possible data loss. `LocalFileStore` is the PC adapter; the WinUI `Gp32SyncStore` adapts Core operations to the GP32 session.

The engine is exercised against in-memory stores. The UI handles preview, delete confirmation, conflict dialogs, progress and localized log presentation.

## FXE files and image import

Core parses the fixed FXE header, validates declared sizes, decrypts bounded input, maps the GP32 icon palette and edits only header fields. `FxeHeaderEditor` prepares a full same-folder replacement, verifies the unchanged remainder, and uses a fail-closed replace/recovery sequence rather than modifying the original while writing the temporary file. The replace retry behavior and metadata handling still require Windows verification.

`FxeHeaderCache` is cosmetic and scoped by card identity and capacity, GP32 path and file size. `DefaultMaxEntries` and `DefaultMaxAge` set the pruning thresholds; pruning starts once when `SetGp32Card` initializes the card on connection, then after every 200 successful stores (`PruneEveryStores`), so the cache can briefly exceed either threshold. A missing or invalid cache entry is a miss. WinUI imports images off the UI thread after applying the size policy and converting them to the final GP32 icon canvas.

## Localization

`UiKeys` defines the shared keys. Core `UiText` contains Italian and English dictionaries, while WinUI `LocalizedStrings` exposes the selected language to XAML and code; `UiFormat` formats sizes and dates for that locale. Tests check dictionary parity, key usage, duplicate keys and formatting arguments.

## Logging and application paths

`AppPaths` centralizes the application folders under `%LOCALAPPDATA%\GP32.Link.WinUI`, with a `%TEMP%` fallback when LocalApplicationData is empty. The Core logging types format transfer records, retain a bounded UI log, rotate transfer and optional diagnostic files, and bound the log preview. `DiagLogBuffer` retains only its newest entries; protocol diagnostics can include a limited packet hex dump when the Debug-only UI option is enabled.

## Settings

`UiSettings` holds column widths, sorting and window placement; `LanguageSetting` stores the interface language separately. `SettingsFile` uses explicit JSON property names, applies defaults and bounds when reading, and saves through a temporary file followed by a move. Unknown or invalid fields do not prevent loading the remaining settings. Window size is stored in DIP with position and maximized state; the WinUI service applies DPI scaling and clamps the restored bounds to visible work areas.

## UI operation rules

`LatestOperation` issues generation tickets so stale asynchronous panel refreshes cannot replace newer results. `BulkObservableCollection` replaces a list snapshot with one reset notification rather than notifying once per item. USB commands go through the session queue, and progress and dialog work are coordinated by the ViewModels and WinUI services.

## Testing and platform boundary

The Core and test projects target `net11.0` without a Windows-specific target framework, so their tests can run on Windows, macOS or Linux with the matching .NET 11 SDK and runtime. They use fakes such as `FakeTransport` and `MemoryStore`, so protocol and synchronization logic do not need a connected GP32. `WindowsOnlyFact` marks Windows-specific tests; `SymlinkFact` skips cases when the process cannot create symbolic links. Tests tagged with `Category=Timing` can be excluded on loaded machines with `--filter "Category!=Timing"`.

The WinUI layer needs a Windows environment with the Windows App SDK to compile and run. It is not covered by the Core tests. Use the manual Windows checklist in [the FXE details plan](../.opencode/plans/fxe-details-icons.md#verifica) for the FXE dialog and its related UI checks; driver and protocol behavior still need a Windows PC and real GP32 where noted in the [command matrix](COMMAND_MATRIX.md) and [sync guide](SYNC.md).
