# ForgerEMS — Sponsorship & Grant Evidence Pack

**Organization:** Forger Digital Solutions (FDS)  
**Founder:** Edward Schmidt (Independent, unincorporated solo founder; New Jersey, USA; founded December 2025)  
**Contact:** `edward@forgerdigitalsolutions.com` / `grants@forgerdigitalsolutions.com` / `support@forgerdigitalsolutions.com`  
**Product:** ForgerEMS (Forger Engineering Maintenance Suite)  
**Document Version:** 2.0 (Updated 2026-12-25)  
**Audience:** Developer grants, startup programs, distribution & signing platforms, hardware/storage sponsorship reviewers, and FDS Resource Acquisition Command Center  

> **Accuracy & Verification Notice:** Every statement in this pack reflects verified repository state, published GitHub releases, live website deployments, verified business facts (`VERIFIED_COMPANY_PROFILE.md`), and recorded CI runs as of 2026-12-25. FDS currently has `$0.00` revenue, 0 paying customers, `$0.00` external grant/credit awards, and no LLC/corporation/EIN/DBA. Physical USB hardware testing on the owner's local Windows workstation (`J:`) remains pending execution (`tools/Test-PhysicalUsbSafe.ps1`). No pending grant or sponsorship application is represented as submitted or awarded.

---

## 1. Product Description

**ForgerEMS** is a local-first, cross-platform technician USB workbench and storage diagnostics application built by Forger Digital Solutions. It helps IT technicians, PC rebuilders, repair shops, and power users assemble, maintain, verify, and diagnose portable rescue/maintenance USB toolkits without relying on gray-market mirrors or cloud lock-in.

Core verified capabilities:

- **USB Toolkit Creation & Maintenance (Setup USB / Update Toolkit):** Creates structured technician toolkit layouts, official vendor shortcuts, local HTML dashboards, and SHA-256/SHA-512 verified downloads from official sources while preserving unrelated user files on the drive (v1.3.1 candidate+).
- **Storage Diagnostics & Fake-Capacity Detection:** Runs unbuffered sequential/random speed checks (`FILE_FLAG_NO_BUFFERING` on Windows; `posix_fadvise(DONTNEED)` after flush on Linux) and multi-phase write-then-read free-space validation to surface counterfeit/wrapped-capacity flash drives (v1.3.1 candidate+).
- **Data-Safety & System-Drive Protection:** Blocks the OS drive (Windows `C:` and any `SystemDrive` letter; Linux system and live-session mounts), refuses live and dangling symbolic links/directory junctions across toolkit/validation/reporting paths, normalizes POSIX traversal paths, marks `iso9660`/`squashfs` read-only, and re-verifies live volume serial/UUID identity before acting on a drive.
- **Full Rebuild USB (v1.4.0 Draft Track):** Separates non-destructive **Rebuild Toolkit Only** (SHA-256 `owned-files.json` ledger + preview, preserving user files) from gated **Erase and Rebuild Entire USB** (Windows only, deliberate drive selection, live disk identity/serial revalidation, system-drive refusal, typed phrase confirmation).
- **Driver Hub & System Intelligence:** Curated official OEM/chipset driver portal links with safe non-overwriting USB shortcut generation, plus local-only hardware/system telemetry (Windows WMI + optional read-only LibreHardwareMonitor deep sensor mode; Linux kernel `/proc` and `/sys` readers).
- **Ventoy Workflow Support (Windows):** Integrates with the official Ventoy2Disk installer to prepare bootable multi-ISO technician USB drives while excluding `VTOYEFI` boot partitions from normal toolkit targeting.
- **Privacy-First Local Architecture:** Zero mandatory telemetry or cloud accounts; network calls occur only when the user checks for GitHub releases, downloads verified vendor tools, or opens an official vendor page.

---

## 2. Supported Platforms & Packaging

| Platform | Runtime & UI Stack | Verified Distribution Formats | CI-Verified Target Environments |
| --- | --- | --- | --- |
| **Windows (x64)** | .NET 10 LTS (self-contained), WPF, PowerShell 5.1/7 backend scripts | Inno Setup installer (`ForgerEMS-Setup-v<ver>.exe`), Portable ZIP (`ForgerEMS-v<ver>.zip`) | Windows Server 2022, Windows Server 2025 (`windows-latest`), Windows 11 on Arm (x64 emulation) |
| **Linux (x86-64)** | .NET 10 LTS (self-contained), Avalonia UI 11.3.x | Debian/Ubuntu `.deb`, AppImage (`.AppImage`), Portable `.tar.gz` with user `install.sh` / `uninstall.sh` | Ubuntu 24.04, Ubuntu 22.04, Debian 12, Fedora (with `openssl3-libs` diagnostic check & verification); High-DPI 100%/200% scaling verified on Xvfb |

*Note on physical hardware testing:* Native x64 Windows 10/11 consumer desktops (owner workstation: Dell Precision 5540, Core i7-9850H, 32 GB RAM, Quadro T2000) and physical USB flash drives (`J:`) remain pending manual hardware sign-off (`docs/production/PHYSICAL_USB_TEST.md` + `tools/Test-PhysicalUsbSafe.ps1`). All CI verification to date uses real OS runners and virtual block devices (`scsi_debug` on Linux, VHD/VHDX on Windows).

---

## 3. Current Development Status (2026-12-25)

| Milestone | Branch / PR | Status | Notes |
| --- | --- | --- | --- |
| **v1.3.0-preview.1** | `main` (`e401e75`) | **Published (Public Preview)** | First cross-platform release with native Linux app and .NET 10 LTS runtime. Data-loss and drive-validator warnings are prominently published on the website pending v1.3.1. |
| **v1.3.1 Stable Candidate** | PR #7 -> PR #9 -> PR #11 (`antigravity/v1.3.1-safety-continuation` @ `99ff506`) | **Release Candidate — CI 100% Green — Not Yet Published** | Resolves all 20 documented data-safety, fake-capacity validation, symlink/dangling-junction traversal, POSIX path-traversal, volume-serial swap, read-only `iso9660`/`squashfs`, Linux 200% High-DPI overflow, and page-disposal defects; adds non-destructive `tools/Test-PhysicalUsbSafe.ps1`. Awaiting physical USB `J:` run on Windows workstation and owner sign-off. |
| **v1.4.0 Full Rebuild USB** | PR #8 -> PR #10 -> PR #12 (`antigravity/v1.4.0-rebuild-continuation` @ `09a3685`) | **Draft / Active Development — CI Passing** | Adds Mode C1 (Rebuild Toolkit Only with `owned-files.json` ledger + preview), Mode C2 (Windows Erase & Rebuild Entire USB with serial/offline/phrase safeguards), Linux Mode B Update Toolkit with live drive-swap revalidation and `_forgerems/kept-files` rollback, and hardened Linux redacted support bundle export. |

---

## 4. Public Links & Verification Artifacts

- **Official Website:** https://forgerdigitalsolutions.com/forgerems/ (also `/downloads/`, `/releases/`, `/products/`, `/forged`, `/projects/forgerems`)
- **Primary Source Repository:** https://github.com/Forger-Digital-Solutions/ForgerEMS (publicly viewable; proprietary license — redistribution forbidden without authorization)
- **Website Repository:** https://github.com/Forger-Digital-Solutions/forger-digital-solutions.github.io
- **GitHub Releases:** https://github.com/Forger-Digital-Solutions/ForgerEMS/releases
- **Build Provenance:** GitHub Actions `actions/attest-build-provenance` enabled on `stable-release.yml` (verifiable via `gh attestation verify <file> -R Forger-Digital-Solutions/ForgerEMS`).
- **Release Integrity Gate:** `tools/release/release_set.py` enforces complete Windows + Linux package sets, matching SHA-256 checksums, valid `release.json`, and `release-manifest.json` consumed by `scripts/sync-forgerems-release.mjs`.

---

## 5. Verified Automated Testing & Quality Evidence

- **Windows Unit & Integration Tests (`build.yml` on `windows-latest`):** 1,801 passing (v1.3.1 PR #11) / 1,817 passing (v1.4.0 PR #12) automated xUnit tests covering safety rules, drive validation, download policy & checksum resolution, manifest validation, XAML loading, layout, UI automation/accessibility, Full Rebuild confirmation safety, and release packaging closure.
- **Windows Virtual-Disk Safety Tests (`tools/ci/Test-SmallVolume.ps1` & `Test-UsbDiskErase.ps1`):** Runs on real NTFS and FAT32 virtual disks (VHD) verifying disk-full handling, user file preservation (`README.txt`, `Docs`, `Drivers/*/README.txt`), system-drive refusal, live and dangling NTFS junction refusal, and Full Rebuild disk-erase identity/serial/phrase/application-drive refusals.
- **Windows Lifecycle Certification (`windows-install-test.yml`):** 102 automated checks per build across Windows Server 2022, Windows Server 2025, and Windows 11 Arm64 verifying clean install, upgrade from v1.2.4 and v1.3.0-preview.1, settings/report/user-file preservation, UI launch, keyboard focus order, uninstall, and rollback.
- **Linux Automated Tests & Multi-Distro Verification (`linux.yml`):** 164 passing (v1.3.1 PR #11) / 197 passing (v1.4.0 PR #12) unit/integration/ViewModel/HiDPI tests plus 5 `scsi_debug` kernel virtual-disk tests proving honest drive pass, 2 GB-claimed / 96 MB-real counterfeit detection failure, and nearly-full partial-test reporting; package install/launch/remove verified in Docker across Ubuntu 24.04, Ubuntu 22.04, Debian 12, and Fedora; live GUI verified on Xvfb at 100% and 200% DPI scaling (`1920x1080`).
- **Dependency & Supply-Chain Hygiene:** Zero known vulnerable NuGet packages (`dotnet list package --vulnerable --include-transitive`), GitHub Actions pinned by full commit SHA, SHA-256 verification for downloaded packaging tools.

---

## 6. Verified Funding, Signing, Distribution & Hardware Opportunities (Screened 2026-12-25)

All opportunities below were verified against live December 2026 primary documentation under FDS's strict `$0.00` spend rule and verified unincorporated solo-founder status. **None has been submitted automatically.**

| Opportunity | Category | Cost | Eligibility (FDS Profile) | Concrete Value to ForgerEMS | Blocker / Missing Prerequisite | Packet |
| --- | --- | --- | --- | --- | --- | --- |
| **Microsoft Store Free Developer Onboarding & MSIX Signing** (`storedeveloper.microsoft.com`) | Windows Distribution & Signing | `$0.00` registration; `$0.00` Microsoft MSIX re-signing & CDN | **Conditional (High Value):** Individual account (`$0`, gov ID + selfie) is explicitly for non-commercial/personal distribution only; Company account (`$0` since July 2026) covers business/commercial distribution but requires D-U-N-S or official business formation docs. Cannot convert Individual -> Company later. | Eliminates SmartScreen warnings on Store MSIX installs at `$0.00`; official Windows Store discoverability & auto-updates (requires `runFullTrust` Store review). | Owner decision: non-commercial Individual vs defer Company Store until NJ business registration + D-U-N-S. | `packets/01_MICROSOFT_STORE_FREE_MSIX_SIGNING_PACKET.md` |
| **Flathub Upstream Proprietary Distribution** (`docs.flathub.org`) | Linux Distribution & Signing | `$0.00` | **Eligible (Conditional on Technical Sandbox & AI Disclosure):** Upstream authors may publish proprietary apps with `LicenseRef-proprietary=<url>` (no `extra-data` needed). Sept 2026 Flathub policy requires truthful disclosure of AI-assisted code and human-authored manifests. | Official signed OSTree Linux distribution across Ubuntu, Fedora, Debian, SteamOS, Linux Mint. | Flatpak manifest + `udisks2`/host device sandbox validation + owner approval of Flathub AI disclosure. | `packets/02_FLATHUB_LINUX_DISTRIBUTION_PACKET.md` |
| **Visual Studio Community 2026** (`visualstudio.microsoft.com`) | Developer Tools | `$0.00` | **Eligible Now:** Free for individual developers and non-enterprise organizations (`< $1M` revenue, `< 250` PCs, up to 5 users), including commercial apps. | Native Windows WPF/C#/.NET 10 profiling, MSIX packaging, XAML Live Visual Tree & accessibility inspection on Dell Precision 5540. | None (`$0`, ready for owner use). | Tracked in Command Center integration |
| **USB Hardware Validation Lab Sponsorships** (SanDisk `FDS-HW-005` submitted; Plugable, Kingston `FDS-HW-021`, Sabrent `FDS-HW-026`/`FDS-OPP-160`, WD `FDS-HW-022`; Lenovo `FDS-HW-001` due Dec 31) | Hardware & Test Equipment | `$0.00` | **Conditional / Channel-Only:** SanDisk Ambassador already submitted Dec 20 (awaiting reply); Plugable/Kingston/Sabrent/WD lack open grant forms and require tailored technical/creator partnership outreach. | Physical multi-controller USB 2.0/3.0/3.2 flash drives, NVMe enclosures, powered USB hubs/docks, and test workstation for real hardware certification. | Owner approval for each outreach email; verify shipping/ownership/tax (1099-MISC) terms before accepting any hardware. | `packets/03_USB_HARDWARE_VALIDATION_LAB_OUTREACH_PACKET.md` |
| **New Jersey SBDC Counseling** (`njsbdc.com`) | Business Advisory | `$0.00` | **Eligible Now (NJ Residents / Pre-Venture):** No LLC or revenue required. | Free guidance on NJ LLC formation (`$125` state fee when funded), EIN (`$0` IRS), D-U-N-S (`$0`), and NJEDA grant readiness. | Owner scheduling only. | Tracked in Command Center integration |
| **Cloudflare for Startups Tier 3** (`FDS-OPP-010` / `APR-009`) & **Sentry for Startups** (`FDS-OPP-012` / `APR-011`) | Cloud / Observability | `$0` to apply *(verify card/overage caps)* | **Conditional (Existing Command Center Queue):** ForgerEMS adds a live shipping cross-platform product to strengthen FDS's application alongside `forgerdigitalsolutions.com`. | CDN/Pages/Workers infrastructure (Cloudflare) and optional opt-in crash telemetry (Sentry). | Already queued in Command Center (`APR-009` / `APR-011`); requires legal-form confirmation & strict `$0` overage boundary check. | Existing Command Center drafts + ForgerEMS evidence link |
| **Azure Artifact Signing (formerly Trusted Signing)** | Non-Store Windows Code Signing | `$9.99/mo` *(NOT `$0`)* | **Eligible (US Individual Developer Path Exists), DEFERRED under `$0` limit:** Basic plan `$9.99/mo` (up to 5,000 signatures/mo), GitHub Actions native, no hardware USB HSM token. Note: EV certs (`$400+/yr`) no longer bypass SmartScreen instantly as of 2024. | Signs direct GitHub Releases `.exe` installer and `.dll`/`.exe` binaries, enabling ForgerEMS's in-app signed auto-updater. | Strictly deferred until revenue or cash grant covers `$9.99/mo` (`$119.88/yr`). | Documented as #1 funded signing target |
| **SignPath Foundation / Open Source Collective / NLnet** (`FDS-OPP-096`, `FDS-OPP-138`) | OSS Grants / Signing | `$0.00` | **INELIGIBLE (Proprietary License):** All require an OSI-approved open-source license. ForgerEMS is currently proprietary. | Would only apply if FDS intentionally open-sources ForgerEMS or a standalone core library. | License policy decision (do not apply under current proprietary license). | Disqualification documented cleanly |
| **NJEDA Small Business Improvement / Lease Grants** | NJ State Grants | Reimbursement | **INELIGIBLE / CLOSED (Verified Dec 2026):** Both programs are fully subscribed/closed, and active NJEDA grants require a registered NJ business entity + tax clearance + prior expenditure. | N/A until NJ business registration and qualifying capital spend exist. | Missing NJ LLC registration, EIN, tax clearance, and revenue/budget. | Disqualification documented cleanly |

---

## 7. Missing Business Prerequisites (Consolidated Owner Action Summary)

To unlock the highest-value programs currently blocked by legal/entity gates (Microsoft Store Company account, NJEDA grants, NVIDIA Inception, AMD AI Startup Program, Azure Artifact Signing org profile), FDS currently lacks:

1. **Legal Business Entity (NJ LLC or Corporation):** Unincorporated solo founder today (`$125` NJ LLC filing fee is intentionally paused under the `$0.00` spending limit).
2. **IRS EIN & D-U-N-S Number:** Free (`$0.00`) once entity formation is decided (sole-proprietor EIN is `$0` via IRS, though Company Store / Startup programs generally require registered entity papers).
3. **Code-Signing Budget (`$9.99/mo` Azure Artifact Signing or cash grant):** Required to sign direct GitHub `.exe` installers outside the Microsoft Store MSIX channel.
4. **Physical USB Hardware Certification Run (`J:`):** Run `tools/Test-PhysicalUsbSafe.ps1 -DriveLetter J` on the Dell Precision 5540 to generate real hardware evidence before promoting v1.3.1 to Stable.
