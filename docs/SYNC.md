# Synchronising the SMC and copying many files

How the **Sync** button (F11), and the upload and download of several items, work. The logic lives in `src/GP32.Link.Core/Sync` (no UI, covered by `tests/GP32.Link.Tests/Sync*Tests.cs`, `tests/GP32.Link.Tests/Gp32NamesTests.cs`, `tests/GP32.Link.Tests/TreeWalkerTests.cs` and `tests/GP32.Link.Tests/LocalFileStoreTests.cs`); the WinUI project only shows dialogs, progress and the Log.

## What gets compared

- The SMC side is always the root `gp:\`. The PC side is the folder currently open in the PC panel.
- That folder must be **empty**, or already hold the four folders `GAME`, `GPETC`, `GPMM`, `GPSYS` (any case; other files and folders next to them are allowed). Hidden, system and reparse-point entries (`desktop.ini`, `Thumbs.db`, `$RECYCLE.BIN`, junctions, symbolic links, cloud placeholders) do not count, and are not copied or listed. A name coming from the SMC that would land on a link is refused, never followed, and a folder that contains a link is never moved to the Recycle Bin.
- Otherwise, or when the GP32 is not connected, **Sync** opens a dialog that says how to proceed and shows which condition fails. The attempt is written to the Log.
- Both sides are scanned recursively (at most 16 levels and 20,000 entries) before anything is touched. Names are compared without regard to case. The SMC has no dates, so only presence and size are compared.
- PC directory listings honour cancellation and stop with an error if the node limit is exceeded.

## Modes

| Mode | Copies | Deletes | Files on both sides |
|---|---|---|---|
| **Merge** (default) | what is missing, in both directions | nothing, ever | asks: *Keep PC*, *Keep SMC* or *Skip* |
| **Mirror SMC → PC** | SMC content to the PC | what the SMC does not have, from the PC, **into the Recycle Bin** | the SMC version wins, with the overwrite prompt |
| **Mirror PC → SMC** | PC content to the SMC | what the PC does not have, from the SMC (not recoverable) | the PC version wins, with the overwrite prompt |

- A mirror shows how many files and folders it will delete, and the first names, and needs an explicit confirmation.
- A mirror that would delete entries from its target is refused when its source has no file the other side could receive: the source is empty, contains only empty folders, or has only ignored names. The guard applies only when the target has something to delete. Use Merge.
- **Skip files with the same size** (off by default) leaves out files that exist on both sides with the same size. It is a heuristic: a file edited without changing size is not copied.
- **Preview only** writes the plan to the Log (the counts, then the first 1,000 steps) and stops. Nothing is copied or deleted.

## Names the SMC cannot hold

The SMC accepts DOS 8.3 names: 1-8 characters, an optional dot and 1-3 characters for files, no dot for folders, letters, digits and ``!#$%&'()-@^_`{}~``. Anything else on the PC (long names, spaces, accents) is **ignored with a line in the Log** that names the file; a folder with an invalid name is ignored together with its content. Paths longer than 245 characters are ignored too, because the path travels in one 256-byte USB packet. The one exception is a file selected by hand in the PC panel for an upload: it still goes through `Gp32Protocol.ConvertTo83`, which guarantees a valid 8.3 result (two selected files that would get the same random name: the second is skipped, with a line in the Log).

A file on one side and a folder with the same name on the other is ignored, with its content.

## Names the PC cannot hold

When copying from the SMC, names Windows cannot hold are ignored with a line in the Log. This includes reserved Windows device names, with or without an extension, names ending in a dot or space, and names containing forbidden characters.

If two entries differ only by letter case, both are ignored with a line in the Log. Nothing is copied over or deleted on either side for those entries.

## Copying several items

Upload and download take every selected item. A selected folder is copied with its whole content, using the same engine as the synchronisation: the destination listing is read once, then the plan is run. A single download of a file that already exists on the PC now asks before overwriting, like the upload always did.

## Overwrite prompt

When a file already exists in the destination the prompt offers *Overwrite*, *Skip* and *Cancel*. When more conflicts remain in the same job, it also shows **Apply to the next files**: choosing *Overwrite* with the box ticked overwrites all the following files without asking, choosing *Skip* skips them. *Cancel* always stops the job. The box is absent on the last conflict.

## How a file is written

- **To the SMC:** the source is read completely first, the free space is checked, then `rm`, then `put`. An overwrite is therefore a deletion followed by a copy.
- **To the PC:** the file is written to a temporary name in the same folder (`.gp32sync-…`) and moved over the old one, so a failure leaves the old file intact.
- An existing hidden or system file or folder on the PC is never replaced; the event is shown as a problem. A requested target is also refused as protected if a differently named PC item is reachable through its Windows 8.3 short-name alias (**UNVERIFIED on Windows**).
- PC files larger than the 256 MiB protocol cap are refused before they are read.
- **Deleting on the SMC:** one file at a time, then the folders from the deepest, each one empty. There is no recursive `rmdir`.
- **Deleting on the PC:** through the Recycle Bin; a folder that is entirely extra goes in one piece, with any hidden file in it (the counts shown before the confirmation cover visible content only).
- The plan comes from one scan at the start: a file that another program creates on the PC while the job runs is not noticed.
- Per-file progress is coalesced: reports are sent at most about once per percentage point and no closer than 64 KiB apart, plus a final report.

Order of the steps: the deletions of a mirror first, then everything else in path order, so a folder is made before its content.

## Cancel, errors, the Log

- **Annulla** (status bar) stops after the current file. A cancelled job reports what it did.
- A failure on one file is recorded and the job goes on. A failing conflict prompt stops the job, just like a link error that needs a reconnection; the decision is based on typed exceptions, not message text. Running the same synchronisation again continues where it stopped: it is idempotent.
- If `rm` succeeded and the following `put` failed, the file is **lost** from the SMC: the Log line starts with `POSSIBILE PERDITA` / `POSSIBLE LOSS`, a dialog lists the files, and the original is still on the PC. The same goes for a link error during the `rm`, when it is not known whether the file went.
- While a job runs, the other commands are disabled and the progress bar shows the whole job. Every step is in the Log tab, in the chosen language, and `transfers.log` gets one `command=sync`, `upload` or `download` summary line next to the usual `put` / `get` / `rm` lines (for an upload or download, only when the job has more than one step).
- The final counts add up: copied, overwritten, skipped, ignored, deleted, problems and folders created. Ignored entries include invalid names and case collisions; problems include failures and possible losses.

## Open questions

Nothing here has been run on a real GP32 yet; the Core is tested against an in-memory SMC.

| # | Question | How the code copes |
|---|---|---|
| S1 | Does the GP32 accept a `put` on a name just removed with `rm`? `rm` is verified on hardware, the sequence is not. | Read before delete, free-space check, a failed `put` is reported as lost. Try the preview first, then a spare SMC. |
| S2 | What does `rmdir` do on a non-empty folder? (`COMMAND_MATRIX.md`: "code identical") | Contents are always removed first; `rmdir` is only sent to empty folders. |
| S3 | Does `ls` return `.` and `..`? | Always filtered (without it the scan would never end). |
| S4 | `DirList` retains at most 2047 entries. | The rest is acknowledged, drained and discarded until the terminator, and `ListDirectory` flags the result as truncated. The sync store treats a listing at this cap as incomplete, so a truncated folder stops the job with an error instead of using a partial list. |
| S5 | Case of names created on the SMC, case collisions, longest usable path. | Names are compared case-insensitively; entries differing only by case are both ignored. Paths over 245 characters are ignored. |
| S6 | Does USB survive thousands of commands in a row? | The existing reconnect recovery applies; rerun to continue. |
| S7 | There are no dates on the SMC. | No "newest wins": only presence and size. |
| S8 | A listing ending with `0xFF` looks like an empty folder, and `0xFF` after entries is accepted as a terminator. **UNVERIFIED on hardware:** whether real cards send `0xFF` after entries. | A cut-short SMC listing can make a mirror incomplete. A PC → SMC mirror only deletes SMC entries present in the listing; an SMC → PC mirror shows PC deletion counts before confirmation and sends those deletions to the Recycle Bin. |
