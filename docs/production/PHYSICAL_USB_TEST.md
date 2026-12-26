# Physical USB test for 1.3.1

**Status: partial, 2026-12-26.** Windows 11 x64, NTFS USB. The safe runner
verified four sentinels, SHA-256 of a 16 MiB probe and cleanup. Isolated
layout-only Setup, page-only Update, Verify and health reports preserved six
sentinels. Official downloads passed integrity checks. Cancellation removed
partial data, an interrupted response recovered, and cached health matched a
full scan. Idle removal cleared the selection. Reconnection restored the drive
with automatic benchmarks off. Full capacity, boot, Ventoy and physical Linux
tests remain open. Keep private
reports outside the repository. They include serials, device paths and filenames.
By default they are written under %LOCALAPPDATA%\ForgerEMS\PrivateUsbReports.

## Before you start

- Use a spare USB stick with **nothing on it you need**. The full test writes all
  its free space, and installing Ventoy erases it. 8 to 32 GB keeps it short.
- **Unplug every other external drive.**
- Write down the stick's size and volume name, and check both before each step
  that writes. If they do not match, stop.
- Get the [published preview](https://github.com/Forger-Digital-Solutions/Forger.playwright-mcp/fds-release/releases/tag/v1.3.1-preview.2)
  and check each file against its `CHECKSUMS` file.
- **Automated safe pre-check (Windows, default `J:`):** before running manual GUI rows,
  run the strictly non-destructive hardware identification and safety runner:
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\tools\Test-PhysicalUsbSafe.ps1 -DriveLetter J
  ```
  Pass `-RunWriteTests` only after confirming the read-only inventory to run disposable-folder
  SHA-256 preservation and 16 MiB I/O checks (it never formats, erases, or modifies existing user files).

On the stick, create these files with any text of your own: `README.txt`,
`README.html`, `Docs\notes.txt`, `Drivers\Audio\README.txt`, `_logs\mine.txt`
and `_reports\mine.txt`. All must still be there, saying the same, at the end.

## Windows 10 or 11 (x64)

| # | Do | Expect | Result |
| --- | --- | --- | --- |
| 1 | Run the installer over your current version | Top bar says 1.3.1; your settings are still there | |
| 2 | Plug in the stick, then **USB Builder** > **Refresh USB Targets** | The stick is listed with the right letter and size. The drive Windows runs from (usually `C:`) cannot be selected | |
| 3 | **Run Benchmark** | Write and read speeds; no `.forgerems-benchmark-*` file left | |
| 4 | **Open Drive Validator** > **Sampled Check** | Passes, and says it cannot detect fake capacity | |
| 5 | Validator > **Full Free-Space Validation** | Passes. Note how long it took. `.forgerems-drive-validator` is left empty or gone | |
| 6 | Start the full test again and cancel halfway | It stops; no large files are left on the stick | |
| 7 | Start it again, then copy a large file onto the stick while it runs | It does **not** say the drive failed. It says the stick ran out of space, or passes | |
| 8 | In **USB Builder** keep only one small category, then **Setup USB** and let it finish | The toolkit folders appear. Your files are unchanged | |
| 9 | **Update Toolkit**, let it finish, then **Verify Toolkit** | A result, no crash. Your files are still unchanged | |
| 10 | Optional, **erases the stick**: **Prepare / Convert USB to Ventoy** | Ventoy2Disk shows the same size before you confirm. Afterwards the large partition is the one offered, not `VTOYEFI` | |
| 11 | Pull the stick out during a speed check | An error message; the app keeps running | |
| 12 | Put a text file in `C:\Program Files\ForgerEMS\docs`, then uninstall | The program is gone; your text file and `%LOCALAPPDATA%\ForgerEMS` are kept | |

## Linux

Run `lsblk -o NAME,SIZE,MODEL,TRAN,RM,MOUNTPOINTS` first and note the stick's
device name.

| # | Do | Expect | Result |
| --- | --- | --- | --- |
| 1 | Install the `.deb`, or run the AppImage | It starts and says 1.3.1 | |
| 2 | Plug in the stick, then **Rescan** | The stick is listed; your system disk is not | |
| 3 | **Mount**, then **Run speed check** | Speeds; no test file left | |
| 4 | **Validate** > **Full Free-Space Validation**, then **Use for toolkit** | Passes; your files are unchanged | |
| 5 | If you can, boot a live USB and run the AppImage there | The stick you booted from is **not** listed | |

## Fake-capacity drive

Only if you already own one; do not buy one for this. Run **Full Free-Space
Validation**: it must say the drive failed. So far this has been shown only on a
virtual drive.

## Record

Date, Windows and Linux versions, stick make and size, and the result of each
row. Attach screenshots of any row that does not match, and send the app's log.
