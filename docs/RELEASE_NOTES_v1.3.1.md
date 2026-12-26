# ForgerEMS v1.3.1

Safety fixes for Windows and Linux: earlier versions could delete or overwrite
files on a USB drive, and could not detect a fake-capacity drive.

## Installer and USB identity

The Windows installer updates individual packaged files and preserves unrelated
documents in the installation directories during an upgrade.

Automatic benchmarks require consent for each selection. Saved speeds follow the
identified disk and volume. Older letter-only measurements are ignored. Legacy
folder cleanup stops on incomplete enumeration and retains linked folders.

## Your files on the drive are now left alone

`v1.3.0-preview.1`, `v1.2.4-preview.1` and `v1.2.3-preview.1` could delete or overwrite files during
Setup USB and Update Toolkit. See
[what happened and how to recover](https://github.com/Forger-Digital-Solutions/ForgerEMS/blob/main/docs/DATA_SAFETY.md).

- Setup USB no longer deletes `README.txt`, renames a `Docs` folder, or
  overwrites `README.txt` files under `Drivers` that ForgerEMS did not write.
- Setup USB and Update Toolkit no longer move or delete your files in `_logs` and
  `_reports`, or overwrite your `README.html` or custom `_docs` pages.
- Drive actions now verify the live volume serial number (Windows) or filesystem
  UUID (Linux) before writing, blocking identical-looking swapped drives.
- The drive check, speed check, Setup USB, Update Toolkit, toolkit health
  reports, Driver Hub shortcuts, and drive tidy-up all refuse to follow symbolic
  links or junctions on the drive.
- The drive Windows runs from (`C:` or any `SystemDrive` letter), and the stick a
  Linux live system booted from, are refused across all toolkit and health tools;
  unlocked LUKS volumes on removable USB sticks are now visible on Linux.

## Fixed

- **The drive validator could not detect a fake-capacity drive, in any mode.**
  Each sample was read back before a later write could overwrite it. All samples
  are now written first and read back afterwards, and Full Free-Space Validation
  fills the free space. Re-test drives you checked with an earlier version.
- A drive that fills up during the full test is reported as partly tested, not as
  a bad drive.
- A preview build now knows it is a preview, so it is offered the stable release
  of the same number.

## Changed

- Windows leaves the target unselected when multiple drives are present. Automatic
  speed tests require permission for the current selection. Changing the target
  clears that permission.

- The quick and sampled checks say that they cannot reveal a fake-capacity drive.
- Full Free-Space Validation warns that a fake drive can damage files already on
  it. It now takes much longer, because it writes all the free space.

## Requirements

- Windows 10 version 2004 (build 19041) or later, or Windows 11, x64. The
  installer asks for administrator approval.
- Linux x86-64 with util-linux 2.37 or newer (for example Ubuntu 22.04,
  Debian 12 or Fedora). On Fedora 45 or later also run
  `sudo dnf install openssl3-libs`.
- Built on .NET 10; nothing to install separately.

## Known limits

- Downloads are **not code-signed**. Windows shows an unknown publisher and
  SmartScreen may warn; check the SHA-256 before running a file.
- Because of that, the app's own installer download refuses this installer. Its
  ZIP download works, and the installer is on the release page.
- Physical Windows USB testing covered isolated toolkit operations. Full capacity,
  boot testing and physical Linux USB operation still need validation.
- Windows installer tests run on hosted Windows Server and Windows 11 Arm systems.
  The portable app was tested on Windows 11 x64. Full desktop installer
  certification remains open.
- Screen-reader speech and additional display scaling remain unverified.
- The Linux app has no Ventoy installation, port mapping, support bundles or
  Dr. Forge.

## Upgrading

Install over v1.2.4 or v1.3.0-preview.1; settings and reports are kept. You are
asked to accept the terms again, as with every new version.

## Rollback

Back up settings, reports and USB files first. On Windows, uninstall the current
version before reinstalling an earlier verified installer. On Linux, remove the
package or run the portable uninstaller without purge before reinstalling.
Earlier previews have the data-loss risk described above. Avoid running Setup
or Update with those versions.
