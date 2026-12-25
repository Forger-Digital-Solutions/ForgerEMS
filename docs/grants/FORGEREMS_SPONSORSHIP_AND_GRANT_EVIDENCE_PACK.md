# ForgerEMS — Sponsorship & Grant Evidence Pack

**Organization:** Forger Digital Solutions (FDS)  
**Product:** ForgerEMS (Forger Engineering Maintenance Suite)  
**Document Version:** 1.0 (Prepared 2026-12-25)  
**Audience:** Developer grants, startup programs, cloud credit programs, open-source/infrastructure partnerships, and hardware sponsorship reviewers  

> **Accuracy & Verification Notice:** Every statement in this pack reflects verified repository state, published GitHub releases, live website deployments, and recorded CI runs as of 2026-12-25. Unverified physical hardware behavior is explicitly marked as not yet verified, and no pending grant or sponsorship application is represented as awarded.

---

## 1. Product Description

**ForgerEMS** is a local-first, cross-platform technician USB workbench and storage diagnostics application built by Forger Digital Solutions. It helps IT technicians, PC rebuilders, repair shops, and power users assemble, maintain, verify, and diagnose portable rescue/maintenance USB toolkits without relying on gray-market mirrors or cloud lock-in.

Core verified capabilities:

- **USB Toolkit Creation & Maintenance (Setup USB / Update Toolkit):** Creates structured technician toolkit layouts, official vendor shortcuts, local HTML dashboards, and SHA-256/SHA-512 verified downloads from official sources while preserving unrelated user files on the drive.
- **Storage Diagnostics & Fake-Capacity Detection:** Runs unbuffered sequential/random speed checks (`FILE_FLAG_NO_BUFFERING` on Windows; `posix_fadvise(DONTNEED)` after flush on Linux) and multi-phase write-then-read free-space validation to surface counterfeit/wrapped-capacity flash drives.
- **Data-Safety & System-Drive Protection:** Blocks the OS drive (Windows `C:` and any `SystemDrive` letter; Linux system and live-session mounts), refuses symbolic links and directory junctions across toolkit/validation/reporting paths, and re-verifies live volume serial/UUID identity before acting on a drive.
- **Driver Hub & System Intelligence:** Curated official OEM/chipset driver portal links with safe non-overwriting USB shortcut generation, plus local-only hardware/system telemetry (Windows WMI + optional read-only LibreHardwareMonitor deep sensor mode; Linux kernel `/proc` and `/sys` readers).
- **Ventoy Workflow Support (Windows):** Integrates with the official Ventoy2Disk installer to prepare bootable multi-ISO technician USB drives while excluding `VTOYEFI` boot partitions from normal toolkit targeting.
- **Privacy-First Local Architecture:** Zero mandatory telemetry or cloud accounts; network calls occur only when the user checks for GitHub releases, downloads verified vendor tools, or opens an official vendor page.

---

## 2. Supported Platforms & Packaging

| Platform | Runtime & UI Stack | Verified Distribution Formats | CI-Verified Target Environments |
| --- | --- | --- | --- |
| **Windows (x64)** | .NET 10 LTS (self-contained), WPF, PowerShell 5.1/7 backend scripts | Inno Setup installer (`ForgerEMS-Setup-v<ver>.exe`), Portable ZIP (`ForgerEMS-v<ver>.zip`) | Windows Server 2022, Windows Server 2025 (`windows-latest`), Windows 11 on Arm (x64 emulation) |
| **Linux (x86-64)** | .NET 10 LTS (self-contained), Avalonia UI 11.3.x | Debian/Ubuntu `.deb`, AppImage (`.AppImage`), Portable `.tar.gz` with user `install.sh` / `uninstall.sh` | Ubuntu 24.04, Ubuntu 22.04, Debian 12, Fedora (with `openssl3-libs` diagnostic check & verification) |

*Note on physical hardware testing:* Native x64 Windows 10/11 consumer desktops and physical USB flash drives remain pending manual hardware sign-off (`docs/production/PHYSICAL_USB_TEST.md`); all CI verification to date uses real OS runners and virtual block devices (`scsi_debug` on Linux, VHD/VHDX on Windows).

---

## 3. Current Development Status

| Milestone | Branch / PR | Status | Notes |
| --- | --- | --- | --- |
| **v1.3.0-preview.1** | `main` (`e401e75`) | **Published (Public Preview)** | First cross-platform release with native Linux app and .NET 10 LTS runtime. Data-loss and drive-validator warnings are published on the website pending v1.3.1. |
| **v1.3.1 Stable Candidate** | PR #7 (`claude/charming-heisenberg-pvt4dl`) + PR #9 (`antigravity/v1.3.1-safety-hardening`) + continuation | **Release Candidate — Not Yet Published** | Resolves all 20 documented data-safety, fake-capacity validation, symlink/dangling-junction traversal, system-drive/Unix path-traversal, volume-serial swap, read-only ISO9660/SquashFS, and cross-platform release-set defects. Awaiting physical USB hardware pass and owner sign-off on unsigned stable release. |
| **v1.4.0 Full Rebuild USB** | PR #8 (`claude/forgerems-full-rebuild`) + PR #10 (`antigravity/v1.4.0-full-rebuild-parity`) + continuation | **Draft / Active Development** | Adds Mode C (Rebuild Toolkit Only with explicit `owned-files.json` hash ledger and preview; Erase & Rebuild Entire USB on Windows with multi-step confirmation and live disk identity revalidation), Linux Mode B Update Toolkit with live drive-swap revalidation and rollback safety, and Linux redacted support bundle export. |

---

## 4. Public Links & Verification Artifacts

- **Official Website:** https://forgerdigitalsolutions.com/forgerems/ (also `/downloads/` and `/releases/`; hosted via GitHub Pages)
- **Primary Source Repository:** https://github.com/Forger-Digital-Solutions/ForgerEMS
- **Website Repository:** https://github.com/Forger-Digital-Solutions/forger-digital-solutions.github.io
- **GitHub Releases:** https://github.com/Forger-Digital-Solutions/ForgerEMS/releases
- **Build Provenance:** GitHub Actions `actions/attest-build-provenance` enabled on the `stable-release` workflow (verifiable via `gh attestation verify <file> -R Forger-Digital-Solutions/ForgerEMS`).
- **Release Integrity Gate:** `tools/release/release_set.py` enforces that every release contains both Windows and Linux packages, matching SHA-256 checksums, valid `release.json`, and `release-manifest.json` consumed by website sync automation (`scripts/sync-forgerems-release.mjs`).

---

## 5. Release History

| Tag | Date | Channel | Platforms | Signing Status | Public Disclosures |
| --- | --- | --- | --- | --- | --- |
| `v1.2.3-preview.1` | 2026-07-02 | Pre-release | Windows x64 | Unsigned | Affected by historical Setup/Update data-safety & drive-check bugs (disclosed on website & `docs/DATA_SAFETY.md`) |
| `v1.2.4-preview.1` | 2026-10-08 | Pre-release | Windows x64 | Unsigned | Removed legacy assistant, added release security & lifecycle gates; affected by same historical USB bugs (disclosed) |
| `v1.3.0-preview.1` | 2026-12-24 | Pre-release | Windows x64 + Linux x64 | Unsigned | Added native Linux Avalonia app, .NET 10 LTS, unbuffered media reader; affected by historical USB bugs (disclosed) |
| `v1.3.1` *(candidate)* | Pending owner approval | Stable candidate | Windows x64 + Linux x64 | Unsigned *(certificate funding needed)* | Full data-safety remediation, real fake-capacity detection, complete cross-platform release pipeline |

---

## 6. Verified Automated Testing & Quality Evidence

- **Windows Unit & Integration Tests (CI on `windows-latest`):** 1,801 (v1.3.1 candidate) / 1,817 (v1.4.0 stack) automated xUnit tests covering core safety rules, drive validation, download policy & checksum resolution, manifest schema validation, XAML loading, layout, accessibility/UI automation, Full Rebuild confirmation safety, and release packaging closure.
- **Windows Virtual-Disk Safety Tests (`tools/ci/Test-SmallVolume.ps1` & `Test-UsbDiskErase.ps1`):** Runs on real NTFS and FAT32 virtual disks (VHD) to verify disk-full handling, user file preservation (`README.txt`, `Docs`, `Drivers/*/README.txt`), system-drive refusal, live and broken/dangling NTFS junction refusal, and Full Rebuild disk-erase identity/serial/phrase/application-drive refusals.
- **Windows Lifecycle Certification (`windows-install-test.yml`):** 102 automated checks per build across Windows Server 2022, Windows Server 2025, and Windows 11 Arm64 verifying clean install, upgrade from v1.2.4 and v1.3.0-preview.1, settings/report/user-file preservation, UI launch, keyboard focus order, uninstall, and rollback.
- **Linux Automated Tests & Multi-Distro Verification (`linux.yml`):** 159 (v1.3.1 candidate) / 192 (v1.4.0 stack) unit/integration/ViewModel tests plus 5 `scsi_debug` kernel virtual-disk tests proving honest drive pass, 2 GB-claimed / 96 MB-real counterfeit detection failure, and nearly-full partial-test reporting; package install/launch/remove verified in Docker across Ubuntu 24.04, Ubuntu 22.04, Debian 12, and Fedora.
- **Dependency & Supply-Chain Hygiene:** Zero known vulnerable NuGet packages (`dotnet list package --vulnerable --include-transitive`), GitHub Actions pinned by full commit SHA, SHA-256 verification for downloaded packaging tools.

---

## 7. Visual Evidence (Verified Screenshots)

Maintained in-repository under `docs/qa/screenshots/after/`:

- **Windows (`docs/qa/screenshots/after/windows/`):** `overview.jpg`, `usbbuilder.jpg`, `usbintel.jpg`, `toolkit.jpg`, `driverhub.jpg`, `settings.jpg`, `drive-validator.jpg`, `mapping-wizard.jpg`, `full-logs.jpg`, plus minimum-viewport (`1100x700`) captures (`min-overview.jpg`, `min-builder.jpg`, `min-toolkit.jpg`).
- **Linux (`docs/qa/screenshots/after/linux/`):** `overview.jpg`, `usb-drives.jpg`, `toolkit.jpg`, `toolkit-checked.jpg`, `driverhub.jpg`, `system.jpg`, `settings.jpg`, `speed-check.jpg`, `validation.jpg`, `confirm-dialog.jpg`, `privacy.jpg`, `terms-gate.jpg`.
- **Website Gallery:** Published WebP captures under `public/images/forgerems/1.3/` in `forger-digital-solutions.github.io`.

---

## 8. Technical Architecture

```text
ForgerEMS Solution Architecture (.NET 10 LTS)
├── src/ForgerEMS.Core/               # Shared platform-independent engine
│   ├── Models/                       # UsbTargetInfo, UsbTargetSafety (OS/link/serial guards)
│   ├── Toolkit/                      # Manifest loader, path/symlink resolver, builder, inspector, verifier
│   ├── Rebuild/                      # OwnedFileLedger (SHA-256 manifest), ToolkitRebuild, DiskErase rules (v1.4.0)
│   └── Services/                     # Unbuffered MediaReader, DriveValidation, UsbFileBenchmarkEngine,
│                                     # ResourceCatalog/Check/ArtifactDownload, GitHubReleaseUpdateCheckService
├── src/ForgerEMS.Wpf/                # Native Windows 10/11 desktop app (WPF + PowerShell backend integration)
├── src/ForgerEMS.Linux/              # Native Linux desktop app (Avalonia UI + lsblk/udisksctl/sysfs readers)
├── backend/                          # PowerShell toolkit scripts (Setup_Toolkit, Update-ForgerEMS,
│                                     # Get-ForgerEMSToolkitHealth, Invoke-ForgerEMSUsbDisk)
├── manifests/                        # Update catalog, vendor inventory, strict resource download policy
├── installer/                        # Inno Setup x64 Windows installer (upgrade/rollback safe)
└── tools/                            # Release packaging, release_set.py integrity gate, CI test harnesses
```

---

## 9. Product Roadmap

1. **v1.3.1 (Immediate — Safety & Stable Candidate):** Physical USB hardware certification on Windows 10/11 x64 and Linux, followed by owner-authorized stable publication and website sync.
2. **v1.4.0 (Next — Full Rebuild & Cross-Platform Parity):** Ship Full Rebuild USB (Toolkit-Only Rebuild with hash-verified ownership ledger + gated Erase & Rebuild Entire USB on Windows), Linux Update Toolkit parity (outdated-tool updates + `_forgerems/kept-files` + temp/log cleanup), and Linux redacted support bundle export.
3. **v1.5.0+ (Planned — Ecosystem & Accessibility):** Signed Windows Authenticode installer/binaries (eliminating SmartScreen unknown-publisher friction and enabling in-app auto-installer upgrades), Linux arm64 builds, screen-reader AT certification (NVDA/Narrator/Orca), structured Windows USB port map UI, and Dr. Forge companion workflow integration.

---

## 10. Current Limitations (Honest Disclosure)

- **Code Signing:** All current releases are **unsigned** due to $0 budget for Authenticode OV/EV certificates or cloud signing HSMs. Windows displays SmartScreen unknown-publisher warnings, and ForgerEMS's own in-app installer updater intentionally refuses unsigned `.exe` installers (portable ZIP and manual GitHub downloads work with SHA-256 and GitHub provenance attestation verification).
- **Physical Hardware Verification:** Automated validation runs on virtual block devices (`scsi_debug` and VHD); dedicated physical USB hardware matrix testing (USB 2.0/3.0/3.2, genuine & counterfeit sticks, multi-vendor controllers, Ventoy real-hardware boot verification) has not yet been completed.
- **Platform Feature Gaps:** Linux does not erase/format physical drives or install Ventoy (avoiding elevated root disk operations) and does not include Dr. Forge Windows CLI intake or LibreHardwareMonitor deep sensors.
- **Assistive Technology Testing:** UI Automation properties and keyboard focus order are tested automatically, but manual testing with live screen readers (NVDA, Narrator, Orca) has not yet been performed.

---

## 11. Hardware, Signing & Infrastructure Needs (Grant & Sponsorship Alignment)

Forger Digital Solutions operates on a bootstrap budget ($0 spent on ForgerEMS infrastructure to date). Targeted grant, credit, or hardware sponsorship support directly unlocks concrete engineering milestones:

| Resource Category | Concrete Technical Need | Direct Product Impact | Estimated Cost / Scope |
| --- | --- | --- | --- |
| **Windows Code Signing** | Cash grant / sponsorship for Azure Artifact Signing (~$10/mo) or OV Code Signing Certificate + HSM | Eliminates SmartScreen warnings; enables in-app signed installer auto-updates; unblocks enterprise/IT-shop adoption | ~$120–$500/year *(note: free/trial/sponsored Azure credits are ineligible for Azure Artifact Signing, and SignPath Foundation requires 100% OSI open source; Microsoft Store MSIX is a $0 secondary channel)* |
| **Physical Hardware Test Lab** | Consumer x64 Windows 10/11 test laptop + Linux test laptop + disposable USB 2.0/3.0/3.2 flash drive & enclosure matrix (8 GB–256 GB) | Enables genuine physical USB certification, Ventoy real-boot testing, unplug-recovery validation, and repeatable QA matrix | ~$800–$1,500 one-time (or hardware donation) |
| **CI/CD & Build Infrastructure** | GitHub Actions minutes / self-hosted Windows & Linux ARM64+x64 runners | Faster multi-OS release certification, native Linux arm64 builds, extended virtual-disk & GUI regression coverage | Cloud/CI credits |
| **Accessibility QA** | Screen-reader & HiDPI (150%/200%) testing pass across Windows and Linux | Full WCAG / AT verification with NVDA, Windows Narrator, and Linux Orca | Community/QA sponsorship |

---

## 12. Verification Checklist for Grant Applications

Before attaching this pack to any external application, confirm:
- [ ] All URLs (`forgerdigitalsolutions.com/forgerems/`, `github.com/Forger-Digital-Solutions/ForgerEMS`) resolve live.
- [ ] Latest published release tag and CI workflow status match Section 3 and Section 5.
- [ ] Owner reviews and approves any external submission (this document is prepared for owner reuse; no applications have been submitted automatically).
