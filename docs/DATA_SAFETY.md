# Your files on a toolkit drive

## Affected releases

**`v1.3.0-preview.1`, `v1.2.4-preview.1` and `v1.2.3-preview.1`** (Windows app) can destroy files on
the USB drive, whoever wrote them. Use the [release list](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases) to find the corrected 1.3.1 build.

| Action | What it can do |
| --- | --- |
| Setup USB | Deletes `README.txt` in the top folder. Renames `Docs` to `_docs`. Overwrites `README.txt` files under `Drivers`. |
| Setup USB and Update Toolkit | Moves every file in `_logs` and `_reports` into `_forgerems`, then deletes all but the newest 12 in each. Deletes a file when one of the same name was moved before. Overwrites `README.html`. Deletes `START-HERE.html` if it links to `README.html`. |

Back up the drive before using either, and do not use them on a drive that holds
important files.

## If you have already run one of them

**Stop writing to the drive.** Deleted files were not sent to the Recycle Bin,
and anything new written to the drive can overwrite them for good.

| What is missing | Where to look |
| --- | --- |
| A `Docs` folder | Your files are in `_docs`, beside ForgerEMS's own pages. Move yours back. |
| Files from `_logs` or `_reports` | `_forgerems\logs` and `_forgerems\reports`. Only the newest 12 in each are left. |
| Older files from those folders, `README.txt`, a same-named duplicate | Your backup. Without one, a file-recovery tool may find them; recovery is not certain. |
| `README.html`, `Drivers\...\README.txt` | Overwritten in place. Restore from your backup. |
| A download you replaced with your own file of the same name | `_archive` holds up to five earlier copies. |

Do not run Setup USB or Update Toolkit from an affected release again before
copying anything you find off the drive: the next run can delete it.

## What 1.3.1 guarantees

- Nothing on the drive is moved or removed unless its name or content shows
  ForgerEMS wrote it (including duplicate dashboard copies under `_docs`).
- A file is never deleted to make room for a different one.
- Pages and guides are replaced only if ForgerEMS generated them.
- Downloads that replace a file keep the earlier copy in `_archive`.
- Drive actions re-check the live volume serial number (Windows) or filesystem
  UUID and device path (Linux) before running, catching swapped identical-looking
  drives that share a label and size.
- The drive check, speed check, Setup USB, Update Toolkit, toolkit health
  reports, Driver Hub shortcuts, HTML documentation generator, and drive tidy-up
  all refuse to read, write, move, or delete through symbolic links or junctions
  (including `_downloads`, `_archive`, `_reports`, and root-level files).
- The drive Windows runs from (whether `C:` or another `SystemDrive` letter),
  and the stick a Linux live system booted from (including `/cdrom`, `/isodevice`,
  `/rofs`, `/live/image`, `/run/live/medium`, and protected system sub-mounts),
  are not offered.

**Not covered:** Ventoy installation is done by Ventoy's own program and erases
the drive you choose there. No backup is made for you.

Automated tests cover virtual drives on Windows and Linux. On Windows an isolated
folder on a physical USB stick was used for limited setup, update, download and
preservation checks. Full-device and Linux hardware validation remain open.
