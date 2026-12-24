# ForgerEMS for Linux 1.2.4: first build (not yet released)

A native desktop app for x86-64 Linux, sharing its drive safety rules,
validation engine, toolkit catalog and Driver Hub with the Windows app.

## Downloads

| File | Use |
| --- | --- |
| `forgerems_1.2.4_amd64.deb` | Debian, Ubuntu and derivatives: `sudo apt install ./forgerems_1.2.4_amd64.deb` |
| `ForgerEMS-v1.2.4-x86_64.AppImage` | Any distribution: `chmod +x` and run |
| `ForgerEMS-v1.2.4-linux-x64.tar.gz` | Portable, or `./install.sh` for your user |

Check them with `sha256sum -c CHECKSUMS-linux.sha256`.

## What it does

USB drive listing and mounting, write/read speed check, capacity validation,
toolkit layout build and verification, checksum-verified downloads, Driver Hub,
hardware facts, update check.

## What it does not do

Ventoy installation, port mapping, support bundles, Dr. Forge, the Windows
maintenance scan and Deep Sensor Mode. See the
[feature matrix](CROSS_PLATFORM_FEATURE_MATRIX.md).

## Known limits

- Not yet tested with physical USB drives.
- Tested on Ubuntu 24.04 only. Needs util-linux 2.37 or newer for the drive
  list: Ubuntu 22.04, Debian 12, Fedora 35 or later.
- Unsigned. x86-64 only.

## Remove

`sudo apt remove forgerems`, `./uninstall.sh [--purge]`, or delete the AppImage.
