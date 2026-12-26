# Visual and platform review

## Screenshots

![Linux first-run dialog in WSLg](linux-first-run.png)

![Windows Full Rebuild dialog from the prior integration build](windows-rebuild-baseline.jpg)

The Linux image was captured from the new branch's self-contained build under WSLg at 1280 by 820. The Windows image is from the base revision's hosted installed app, with no eligible disk selected. It predates this branch's path validation change. No consent was accepted during the Linux capture.

## Observations

The first-run dialog explains local data handling and disables acceptance until both boxes are checked. The dimmed overview provides little orientation before consent. Keep consent explicit and add a concise purpose statement if future testing shows confusion.

The Windows Full Rebuild dialog distinguishes toolkit-only and whole-drive erase. The selected mode and warning are visible. Empty device space makes the disabled confirmation state difficult to interpret. Show a compact empty state and display model, capacity, connection and identity together when a device is available. Keep the final confirmation separate. The previous installed-app test verified all 14 Tab stops and blocked input without a target.

The Linux toolkit page exposes check, verify, layout, download, update and rebuild actions. Dense action rows make destructive and non-destructive effects hard to distinguish. Group inspection, file changes and downloads, and show the affected folder beside each action. Use textual status alongside color. Retest keyboard navigation and high contrast after changes.

## Platform parity

| Capability | Windows | Linux |
| --- | --- | --- |
| Toolkit layout, check and file-level rebuild | Implemented | Implemented |
| Managed downloads and update | Implemented with platform differences | Implemented with platform differences |
| USB discovery and file-level tests | Implemented, physical coverage partial | Implemented, native hardware unverified |
| Whole-device erase and Ventoy provisioning | Platform-exclusive, virtual coverage | Unsupported |
| General ISO/IMG raw writer | No independent verified writer established | No independent verified writer established |
| Boot validation and Secure Boot | Physical validation missing | Physical validation missing |
| SMART/NVMe | Partial, sensor availability varies | Partial, bridge and OS access vary |
| Support export | Implemented with redaction | Implemented with redaction |
| Screen reader and high contrast | Full certification untested | Full certification untested |

Windows hosted x64 and Arm installation tests establish compatibility for the packaged artifact on those hosts. The WPF project targets win-x64, so the Arm-hosted result is x64 emulation. Native Arm64 remains unverified. Linux CI covered Ubuntu, Debian and Fedora. WSLg does not establish physical USB support. Windows 10 configuration-specific support and native Linux boot testing remain unverified.

## Performance

The WSLg build launched and passed its self-test. Five WSL self-test runs recorded 2.969 to 7.638 seconds and 55,288 KiB maximum child RSS while other tests ran. No controlled GUI startup, idle CPU, USB detection latency or sustained throughput measurement was collected for this branch. Previous benchmark output warns about cache effects. Measure cold and warm startup, idle CPU over five minutes, memory, log growth and repeated read-only enumeration on the Dell before making performance claims. Compare throughput only with matching block size, queue depth, test length and cache policy.

