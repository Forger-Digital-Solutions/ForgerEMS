# ForgerEMS v1.3.1

A fix for the drive validator, which could not detect a fake-capacity drive in
any earlier version, for Windows and Linux.

## Fixed

- **The drive validator could not detect a fake-capacity drive, in any mode.**
  Each sample was read back before a later write could overwrite it. All samples
  are now written first and read back afterwards, and Full Free-Space Validation
  fills the free space. Re-test drives you checked with an earlier version.
- A preview build now knows it is a preview, so it is offered the stable release
  of the same number.

## Changed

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
- Drive features are tested on virtual drives, not on physical USB hardware.
- The Windows package is tested on Windows Server 2022 and 2025 and on Windows 11
  on Arm, not on an x64 Windows 10 or 11 desktop.
- Screen-reader programs have not been run.
- The Linux app has no Ventoy installation, port mapping, support bundles or
  Dr. Forge.

## Upgrading

Install over v1.2.4 or v1.3.0-preview.1; settings and reports are kept. You are
asked to accept the terms again, as with every new version.
