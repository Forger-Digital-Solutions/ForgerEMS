# Cross-platform feature matrix

Internal 1.4.0 integration, 2026-12-26. The public release is 1.3.1-preview.2.
The historical evidence codes below describe the original parity review.

| Current certification scope | Windows | Linux |
| --- | --- | --- |
| Install and desktop integration | Hosted lifecycle tests, interactive UAC blocked | Native distro CI, physical desktop pending |
| USB discovery | Three physical disks enumerated without writes | Virtual disks only |
| Toolkit ownership, replacement and cancellation | Automated coverage, no physical interruption test | Automated coverage, no physical interruption test |
| Erase and boot | Virtual only. Physical erase, Ventoy and boot blocked | Platform-specific exclusion. No whole-device erase |
| Accessibility | Keyboard and UI Automation. Screen-reader speech not tested | First-run visual checks. Orca speech not tested |
| Diagnostics | Local export excludes device caches and raw USB inputs | Local owner-only archive, excludes preferences and raw inventory |
| Signing and distribution | Unsigned internal candidate only | Unsigned internal candidate only |

A failed erase cannot be undone. Do not resume on a guessed drive letter.
Re-enumerate, inspect the layout and require fresh consent. No physical media is approved here.

## How to read this

Statuses:

| Status | Meaning |
| --- | --- |
| Full | Fully implemented |
| Differs | Implemented with platform differences |
| Partial | Partially implemented |
| Unsupported | Not offered on this platform |
| Not tested | Implemented, never exercised against the real thing it depends on |

Evidence keys:

- **U**: covered by automated tests (Windows: `tests/ForgerEMS.Wpf.Tests` run under Wine 10; Linux: `tests/ForgerEMS.Linux.Tests` on Ubuntu).
- **S**: seen running and screenshotted (Windows app under Wine; Linux app on an Ubuntu X server).
- **R**: exercised against real hardware or a real remote service. **No row has R.** No USB device, physical PC, native Windows machine or vendor download was available.

"Full" for Windows means the feature was there before this work, is still wired up
and passes its tests. It does not mean it was re-verified on real Windows.

## Features

| Feature | Windows | Linux | Evidence | Differences and limits |
| --- | --- | --- | --- | --- |
| First-run terms consent | Full | Full | U, S | Same terms text; Linux changes only the product description. |
| Overview of drives and attention items | Full (new) | Differs | S | Shows only values read from the machine. |
| Navigation, keyboard access | Full | Full | S (Linux keyboard pass) | Linux: Ctrl+1..6, Ctrl+L, F5, Esc. Windows keyboard order not re-tested. |
| Detect removable drives | Full | Differs, not tested on hardware | U, S (simulated drive) | Windows: WMI and device-change events. Linux: `lsblk`, polled every 2 s. |
| Mount a drive | Automatic in Windows | Differs, not tested | - | Linux: `udisksctl mount`; needs udisks2 and a desktop session. |
| Speed check | Full | Differs, not tested on hardware | U, S | Read is taken past the OS cache on both; if that is not possible the read figure is withheld. |
| Capacity validation | Full (wizard, tile map) | Partial | U, S | Linux: same engine and three modes, no wizard or tile map. |
| Build the toolkit folder layout | Full (PowerShell) | Differs | U, S | Linux: C# builder using the same manifest and category rules. |
| Toolkit health check and full verify | Full | Differs | U, S | Linux: fewer states than the Windows health report; no readiness score. |
| Managed downloads & Update Toolkit (Mode B) | Full | Full (verified sources) | U (local fake server) | Both platforms verify SHA-256, replace outdated ForgerEMS-owned files, move user-owned conflicts to `_forgerems/kept-files`, clean unfinished downloads, and rotate old logs. |
| Full Rebuild: Toolkit Only (Mode C1) | Full | Full | U, S | Both platforms preview ForgerEMS-owned files and optionally remove ledger-verified downloads while keeping user files. |
| Full Rebuild: Erase & Rebuild Entire USB (Mode C2) | Partial (virtual-disk tested) | Platform-specific exclusion | U | Windows-only elevated disk erase with live identity revalidation; Linux intentionally remains non-destructive. |
| Pack and category selection | Full (profiles, items) | Partial | U, S | Linux: categories only; no per-item profile or capacity planner. |
| Ventoy install or update | Full (assisted), not tested | Unsupported | U | Linux users run Ventoy's own installer. |
| Rename a USB volume | Full | Unsupported | U | |
| Driver Hub links and USB shortcuts | Full | Differs | U, S | Linux has no hardware-based recommendations. |
| Windows maintenance card | Full | Unsupported (not applicable) | U | Reads Windows services and update state. |
| Hardware information | Full | Partial | U, S | Linux: DMI, CPU, memory, battery, temperatures, USB link speed, network, Secure Boot. No health scoring, resale estimate or reports. |
| Deep Sensor Mode (LibreHardwareMonitor) | Full, not tested | Unsupported | U | Linux shows only what the kernel exposes. |
| USB port mapping | Full, not tested | Unsupported | U, S (window) | |
| Dr. Forge intake | Full (needs the CLI) | Unsupported | U | The CLI is a Windows package. |
| Support bundle export | Full | Full (redacted ZIP) | U, S | Linux exports a collision-safe, atomically written local ZIP under `~/.local/state/forgerems/support-bundles/` redacting home paths, username, hostname, emails, serials, private keys, and auth/token patterns. |
| Update check | Full | Differs | U | Linux opens the release page; no in-app download. |
| Activity log | Full | Full | S | |
| Settings and legal documents | Full | Differs | U, S | Linux has its own About, FAQ, Privacy and notices. |
| Wine compatibility mode | Full | Not applicable | U, S | Superseded on Linux by the native app, still works. |
| Installer and portable package | Full (Setup.exe, ZIP) | Full (.deb, AppImage, .tar.gz) | see [release readiness](production/RELEASE_READINESS.md) | |

## Hardware capability matrix

| Capability | Windows implementation | Linux implementation | Hardware and drivers | Permissions | Availability | Tested |
| --- | --- | --- | --- | --- | --- | --- |
| USB drive listing | WMI + volume APIs (with volume/device serials) | `lsblk -J` (with UUID/serial and unlocked LUKS) | Any USB mass storage | User | Always | Parser, safety rules, and virtual disks |
| Hot-plug | `WM_DEVICECHANGE` | Polling | Same | User | Always | No |
| System-disk protection | Drive type, `C:` + `SystemDrive`, boot/EFI checks | Excludes any disk carrying `/`, `/boot`, `/home`, live-session mounts, swap, and sub-mounts | - | User | Always | Unit tests |
| Write/read speed | Unbuffered read (`FILE_FLAG_NO_BUFFERING`) | `posix_fadvise(DONTNEED)` before reading | Free space on the drive | User with write access | Read may be withheld | Cache behaviour measured on virtual disks, not a physical USB drive |
| Capacity validation | Same engine | Same engine | Free space on the drive | User with write access | Always | Virtual honest/counterfeit/nearly-full drives in CI |
| Battery health | WMI | `/sys/class/power_supply` | ACPI battery | User | Laptops | Fake sysfs tree |
| Temperatures | WMI, LibreHardwareMonitor | `/sys/class/hwmon` | Kernel sensor driver | User | Varies by board | Fake sysfs tree |
| USB link speed | Windows USB topology | `/sys/bus/usb/devices` | - | User | Always | Fake sysfs tree |
| Secure Boot | Registry / WMI | EFI variable | UEFI | Usually user-readable | UEFI only | Fake sysfs tree |
| SMART / drive health | Where Windows exposes it | Not implemented | - | Would need root | - | - |

## Remaining work for parity

In priority order; details in [REMAINING_WORK](production/REMAINING_WORK.md).

1. Test USB detection, mounting, speed, validation, and Full Rebuild with real physical drives.
2. Validation tile map and per-item toolkit selection on Linux.
3. Port mapping on Linux (udev topology).
4. Decide whether Ventoy installation belongs in the Linux app at all: it writes partition tables and needs root.
