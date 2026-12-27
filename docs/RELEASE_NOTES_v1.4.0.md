# ForgerEMS v1.4.0 Internal Release Candidate Notes

ForgerEMS v1.4.0 introduces Storage Intelligence 2.0 (genuine SMART, NVMe, thermal, endurance, and USB link telemetry), Benchmark Center (sequential and random throughput, IOPS, P50/P95/P99 latency percentiles, history, and fio/DiskSpd import), F3-style LBA-tagged Capacity Validation, Toolkit Manager 3.0 (10 curated technician profiles, dependency checks, offline verified cache, Backup & Recovery, and USB migration), Full Rebuild USB (non-destructive Option C1 and identity-revalidated destructive Option C2), a TUF-aligned ECDSA P-256 update trust engine, and an experimental strictly read-only ISO/IMG Image Lab.

## What is new in v1.4.0

- **Storage Intelligence 2.0:** Live read-only SMART, NVMe, thermal, power-on hours, endurance, media errors, and USB controller/negotiated speed telemetry via native OS providers (`sysfs`/`hwmon` + optional `smartctl` on Linux; WMI/Storage Reliability Counters + optional `smartctl` on Windows) with explicit `AVAILABLE` / `UNAVAILABLE` / `UNSUPPORTED` / `FAILED` states and CSV/JSON export.
- **Benchmark Center:** Isolated temporary-file sequential and random I/O benchmarks measuring MB/s, IOPS, P50/P95/P99 latency percentiles, cache-aware reads, persistent run history, visual percentile charts, and `fio` JSON / `DiskSpd` XML import.
- **Counterfeit & Capacity Validator:** F3-style LBA-tagged free-space capacity validation detecting address aliasing, truncated capacity, and silent corruption with automatic temp-file cleanup and explicit scope reporting.
- **Toolkit Manager 3.0 & Backup Center:** 10 curated technician profiles, ownership-ledger file tracking (`ForgerEMS.owned.json`), atomic manifest writes, verified offline download cache, toolkit backup/verification/restoration (ZIP + optional `zstd`), and verified cross-USB migration that never copies private user files.
- **Full Rebuild USB (Mode C):** Separate non-destructive **Option C1** (rebuild ForgerEMS-owned files only, preserving unrelated user files and surfacing conflicts) and explicitly destructive **Option C2** (require unique physical disk identity, administrator rights, disk-specific confirmation phrase, pre-erase revalidation, and system/live-drive refusal).
- **Experimental Read-Only Image Lab:** Strictly read-only (`FileAccess.Read`) `.iso` and `.img` structural inspector for MBR, GPT (header and entries CRC32), ISO 9660 primary volume descriptors, El Torito boot catalogs, filesystem signatures, and SHA-256 verification, isolated from all disk-write paths.
- **Production Update Trust & Signing Tooling:** TUF-aligned M-of-N ECDSA P-256 trust root, dual-quorum root rotation, monotonic key revocation, persistent anti-rollback watermarks, Authenticode signing orchestrator (`tools/release/Sign-WindowsArtifacts.ps1`), and cross-verified metadata signing CLI (`tools/release/sign_metadata.py`).
- **Guided Owner-Assisted Hardware Certification:** Read-only Windows (`tools/Start-HardwareCertification.ps1`) and Linux (`tools/start-hardware-certification.sh`) runners collecting sanitized SHA-256-redacted disk inventories, reconnect checks, and 12-step physical test evidence.

## Known limits

- This internal release candidate is unsigned (Windows SmartScreen will warn on unsigned EXEs) until production Authenticode signing is activated by the owner.
- Physical USB hardware certification (real SMART/NVMe bridges, physical full-capacity validation, physical Option C2 erase, UEFI and Secure Boot boot tests, and physical Linux/Windows desktop verification) remains pending owner execution on a disposable drive.
- Image Lab is experimental and strictly read-only; virtual QEMU BIOS/UEFI boot verification does not certify physical motherboard firmware or Secure Boot compatibility.
- A failed or interrupted Option C2 whole-device erase (e.g., unplugging mid-format) can leave a disk without a usable volume until reformatted.
- Experimental MSIX packaging is distributed separately for Store feasibility testing only and does not replace the standalone Windows installer for administrator-elevated raw disk operations.

## Upgrading

1. Verify the downloaded package against `CHECKSUMS.sha256` (Windows) or `CHECKSUMS-linux.sha256` (Linux).
2. Close any running ForgerEMS window and keep a copy of your prior installer and a verified toolkit backup.
3. **Windows:** Run `ForgerEMS-Setup-v1.4.0.exe` over an existing installation (settings, caches, logs, reports under `%LOCALAPPDATA%\ForgerEMS`, and unrelated user files in the install folder are preserved), or extract `ForgerEMS-v1.4.0.zip` to a new folder.
4. **Linux:** Install `forgerems_1.4.0_amd64.deb` via `sudo apt install ./forgerems_1.4.0_amd64.deb`, replace the executable `ForgerEMS-v1.4.0-x86_64.AppImage`, or run `install.sh` from `ForgerEMS-v1.4.0-linux-x64.tar.gz`.

## Rolling back

- **Windows:** Uninstall ForgerEMS v1.4.0 (which keeps `%LOCALAPPDATA%\ForgerEMS` intact) and run the previous verified installer (for example `v1.3.1-preview.2` or `v1.2.4`).
- **Linux:** Reinstall the previous `.deb` package, swap back to the previous `.AppImage`, or run `uninstall.sh` (without `--purge`) and reinstall the prior portable tarball.
- **Note:** Rolling back the application binary cannot restore files erased by an explicit Option C2 whole-device erase; always maintain independent backups before erasing media.

## Hardware certification checklist

Run `tools/Start-HardwareCertification.ps1` (Windows) or `tools/start-hardware-certification.sh` (Linux) and follow [`docs/production/PHYSICAL_USB_TEST.md`](production/PHYSICAL_USB_TEST.md) using a spare, disposable USB drive before approving any public promotion.
