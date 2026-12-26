# Setup, Update and Full Rebuild

Internal development only, version 1.4.0. Not included in the public 1.3.1 preview.

The Windows erase path blocks disks with recovery, EFI, system or unreadable partitions
and reserved C, K or Z volumes. A previously bootable drive may therefore be refused.
Do not remove partitions to get around a refusal. Recheck the identity after any disconnect.
An interrupted erase cannot be rolled back or resumed automatically. Restore from a separate backup.
The erase mutex serializes whole-disk requests. Do not run other storage applications concurrently.

A USB drive used only for ForgerEMS is recommended.

## What each action does

| Action | Removes | Replaces | Your own files |
| --- | --- | --- | --- |
| **Setup USB** | Nothing | Pages and notes ForgerEMS generated | Kept |
| **Update Toolkit** | Its own unfinished downloads, temporary files and all but the ten newest logs | Tools and ISOs that have a newer version | Kept. One in the way of a download is moved to `_forgerems\kept-files` |
| **Full Rebuild: toolkit only** | What ForgerEMS can show it wrote, then writes it again | The same | Kept |
| **Full Rebuild: erase the drive** | **Everything on the drive** | The whole toolkit is built again | **Erased** |

## What counts as ForgerEMS's own

A rebuild removes a file only when one of these is true:

- it is a page, note or shortcut whose content is what ForgerEMS writes;
- it is a ForgerEMS log, report, support bundle or unfinished download, by the names ForgerEMS uses;
- it is a download recorded in `_forgerems/metadata/owned-files.json` and its size and SHA-256 still
  match the record. These are removed only if you tick "Also delete the tools and ISOs".

A file you edited, replaced or added does not match, so it stays. Folders are never removed, and
links that lead outside the drive are not followed.

Drives made by 1.3.1 or earlier have no download record. Their downloads are treated as yours: a
rebuild leaves them, and an update moves one aside before writing its own copy.

`_forgerems\kept-files` is never pruned. Delete it yourself when you no longer need what is in it.

## Erasing a drive (Windows)

1. Open **Full Rebuild USB** and choose **Erase and rebuild the entire USB drive**.
2. ForgerEMS needs administrator rights for this, and offers to restart with them.
3. Press **Find USB drives** and choose one. None is chosen for you.
4. Check the model, size, serial number and volumes shown.
5. Type `ERASE DISK <number>`.
6. Press **Erase and rebuild** and answer the last question.

Refused: the disk Windows starts or runs from, any disk that is not on USB, the disk ForgerEMS is
running from, write-protected disks, disks under 1 GB or too small for the chosen toolkit, and disks
that cannot be told apart from another one. The drive is listed again, and its number, identity and
size compared, immediately before anything changes.

With **Install Ventoy** ticked (the default), ForgerEMS opens the official Ventoy2Disk and you do the
installation there. Choose **Install**, not Update. The toolkit is built only after the drive you
confirmed holds a fresh Ventoy installation. Because you pick the drive a second time in Ventoy's
window, unplug any other drive of the same model and size.

## If something goes wrong

| What happens | Result |
| --- | --- |
| Drive unplugged or swapped during a rebuild/update | Stops before modifying the swapped drive. Plug the original drive back in, refresh, and run again |
| Erase fails or is interrupted | The toolkit is not built. Find the drives and start again |
| A download or replacement move fails | The existing file is left as it is (or restored from `_forgerems/kept-files` if it had just been moved aside) |
| Not enough room | The drive is refused before erasing |

## Linux

The Linux app has **Add layout** (Mode A), **Download missing**, **Update toolkit** (Mode B:
replaces outdated ForgerEMS-owned downloads after SHA-256 verification, moves user-owned conflicts
to `_forgerems/kept-files`, clears unfinished downloads/validator temp files, and rotates old ForgerEMS
logs), and **Rebuild toolkit** (Mode C1, with an optional toggle to also remove ledger-verified
downloads). All four write actions re-verify live USB drive identity (`lsblk` DevicePath, Label, Size,
UUID, and Serial) after confirmation before touching the drive. Linux cannot erase or format physical
drives (Mode C2 is Windows-only).

## What has and has not been tested

Automated, on virtual disks and temporary folders: the ownership rules, the preview and removal, the
refusals, the disk erase script, keeping a user's file during an update, and the window's
confirmation logic.

**Not tested:** erasing a physical USB drive, the Ventoy path with Ventoy2Disk, and unplugging a
physical drive during an operation.

### Physical test

Use a drive you are willing to lose, with nothing on it that exists nowhere else. Run it only after
the owner of the drive has agreed to have it erased.

1. Copy a test file to the drive. Run **Rebuild toolkit only**; the file must still be there.
2. Plug in a second drive. Confirm neither is preselected and each shows its own details.
3. Confirm the computer's own disk is not listed, and a wrong phrase leaves **Erase** disabled.
4. Erase with Ventoy unticked. Only the chosen drive may change; the toolkit must be built on it.
5. Erase with Ventoy ticked. Press **Continue** before installing: nothing may happen. Install,
   press **Continue**, then boot a computer from the drive.
6. Unplug during a download, plug back in, and run **Update Toolkit** again.
