# ForgerEMS v1.3.0

The first ForgerEMS release with a native Linux app, a rebuilt Windows interface
and a fix for how drive checks read data.

## Fixed

- **Drive validation and speed tests could be fooled by the operating system's
  memory cache.** Test data was read back from memory instead of the drive, so a
  fake or failing USB stick could pass and read speeds could be far too high.
  Both now read past the cache, and say so when a volume does not allow it.

## Windows

- New layout with an Overview page, consistent controls and icons, readable empty
  states and higher-contrast input fields.
- The painted background with tool buttons that did nothing is gone.
- Screen readers can now reach the content of every page, not only the navigation.

## Linux (new)

- Native app for x86-64 desktops, no Wine: USB drive checks, toolkit building
  with checksum-verified downloads, Driver Hub, system information.
- `.deb`, AppImage and portable `.tar.gz`.
- Not in the Linux app: Ventoy installation, port mapping, support bundles,
  Dr. Forge and the Windows-only scans. See the
  [feature comparison](https://github.com/Forger-Digital-Solutions/ForgerEMS/blob/main/docs/CROSS_PLATFORM_FEATURE_MATRIX.md).

## Requirements

- Windows 10 version 2004 (build 19041) or later, or Windows 11, x64. The
  installer asks for administrator approval.
- Linux x86-64 with util-linux 2.37 or newer (for example Ubuntu 22.04,
  Debian 12 or Fedora). On Fedora 45 or later also run
  `sudo dnf install openssl3-libs`.
- Built on .NET 10; nothing to install separately.

## Known limits

- Downloads are **unsigned**. Windows SmartScreen may warn; check the SHA-256
  before running a file.
- Not yet tested with a physical USB drive on either platform.
- Screen-reader support has not been tested.

## Upgrading

Install over v1.2.4; settings and reports are kept. You are asked to accept the
terms again, as with every new version.
