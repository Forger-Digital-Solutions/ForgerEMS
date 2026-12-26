# ForgerEMS — Current Engineering & Launch Handoff

## Public preview · 26 December 2026 UTC

[v1.3.1-preview.2](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/tag/v1.3.1-preview.2) · source `69647663e26983ee311f661ed362685b75f44f15` · [release workflow](https://github.com/Forger-Digital-Solutions/ForgerEMS/actions/runs/51969245446).
PRs 15 and 17 integrated the safety work and installer preservation fixes.
PR 18 corrected the Windows version labels and the installer test harness.
Keep the superseded preview.1 draft private.
PRs 9, 11, 13 and 16 are superseded. PR 14 and its dependencies 8, 10 and 12
remain the separate 1.4.0 Full Rebuild development track.

Windows and Linux packages are unsigned. All ten files passed SHA-256 and
GitHub provenance checks for the main-branch preview workflow. Hosted Windows
installer tests covered upgrades from two previews, shortcuts, first launch,
keyboard traversal, uninstall, rollback and reinstall. Linux tests included
virtual USB drives, native packages, upgrade and rollback. WSL self-tests
covered all three formats. The isolated Windows portable self-test passed.

On the physical Windows USB, idle removal cleared selection and reconnection
restored the drive with automatic writes disabled. The previous development
tests covered isolated toolkit maintenance and real downloads. The
[physical checklist](../production/PHYSICAL_USB_TEST.md) records scope.
Additional scaling, screen-reader speech, physical Linux hardware, and a
complete Windows desktop installer lifecycle remain open. Full-device testing
requires separate authorization. Stable distribution needs owner approval.

## Historical integrated review · 26 December 2026 UTC

This section supersedes the earlier branch, version and artifact references below.
The previous review covered two development drafts. At that review the public download was
[v1.3.0-preview.1](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/tag/v1.3.0-preview.1).

- [Safety PR 15](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/15) on
  codex/ems-131-provenance at f2830349114c29c1b7ce1aba011d65550d692ace
  integrates the safety stack 13 → 11 → 9 → 7 into a single review against main.
  [Run 51905563338](https://github.com/Forger-Digital-Solutions/ForgerEMS/actions/runs/51905563338)
  built merge 6f8e42b74b767cc48a9f36a04272ef514353acf7. The unsigned v1.3.1
  candidate is artifact 17895218524, archive SHA-256
  7829cfd81436e8b003d84db14f35a0a51a281841435d37bc30349ec6d371fd0b.
- [Rebuild PR 14](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/14) on
  codex/rebuild-benchmark-consent at ef2654bbe41121ec34de7507b8050b514f95e6e0
  follows 12 → 10 → 8 → 7 and uses VERSION 1.4.0. [Run 51905601114](https://github.com/Forger-Digital-Solutions/ForgerEMS/actions/runs/51905601114)
  built merge 8afd7f7049184ab8929a7b8bc6d2e14d74bc7441. The unsigned development
  artifact is 17896571469, archive SHA-256
  9e7f87e37d82234624750c8d2c108416ec0a8562a60ff3928eafc6c7140e6790.
  The first Windows Arm job recorded nine unexpected focus stops. Its rerun
  passed with the same criteria. Keep the intermittent focus issue under review.

Both sets passed independent archive and file checks, including GitHub attestation
verification for all ten subjects with the exact source merge, workflow and PR ref.
The older 404 concerned ordinary package jobs with no attestation step. Run
[the release verification procedure](../production/STABLE_RELEASE.md) with the
appropriate source ref for each build. Attestations establish provenance.
The Windows binaries remain unsigned.

Windows passed 1,810 safety and 1,829 rebuild tests, with two small-volume
skips per suite. Linux safety passed 164 with five skips. Hosted installer
and upgrade checks passed. The final v1.3.1 ZIP passed the built-in self-test
on Windows 11 x64 with isolated settings. The full desktop installer lifecycle
remains open on a separate x64 machine.

The USB selector and its items now expose readable names. Automatic benchmarks
require selection-specific consent. Cached speeds now follow identified volumes.
Cleanup stops on incomplete scans and retains linked folders. The rebuild
dialog locks choices during operations, resets confirmation when the method
changes, and checks the disk owning the new volume before toolkit setup.

Physical Windows USB evidence covers limited setup and update, file preservation,
isolated health reports and official Rufus and TestDisk download verification.
A controlled interruption recovered on retry and cancellation removed partial data.
Earlier toolkit-only rebuild evidence used a development core. See the
[physical checklist](../production/PHYSICAL_USB_TEST.md) for remaining rows.
Linux physical USB, full capacity, boot, idle reconnect, all screen readers
and the remaining Windows scaling checks require further testing. Obtain
separate authorization before destructive operations. Keep stable publication
on hold pending certification and explicit owner approval for unsigned release.

## Follow-up to PR #13, 2026-12-26 UTC

- The original WPF build selected D: during QA. A new 44 MiB temporary benchmark file appeared there during the session. We left both the new probe and the older one untouched. No erase or format was performed.
- The previous commit 5140456 prevented automatic selection with multiple targets. The follow-up requires explicit consent per selection for automatic test writes, cancels scheduled probes on revocation and rejects unmatched cached health reports. Manual tests remain available.
- Release configuration passed 1,808 Windows tests with two skips. Repeat the native multi-device test with this commit and confirm no automatic write before opt-in. Rebuild the validation set after CI. The older packages do not include these fixes.
- Isolated J: backend setup (layout only), shortcut update and verification preserved six sentinels. Do not infer full installation, capacity, or rebuild certification.

## Windows validation update, 2026-12-25 UTC

Branch `codex/ems-release-validation-1225` builds on #11 (`6a5872d`).
Keep #11 → #9 → #7 → main separate from #12 (`77d3669`) → #10 → #8.
All six PRs were drafts at inspection. Main remains `e401e75`. All nine public
v1.3.0-preview.1 downloads matched GitHub digests, including both checksum files.

- [Windows packages and installer tests](https://github.com/Forger-Digital-Solutions/ForgerEMS/actions/runs/51860467077)
  and [Linux packages and tests](https://github.com/Forger-Digital-Solutions/ForgerEMS/actions/runs/51860467052)
  produced the **previous** validation set, based on PR #11 test merge `74b2648`.
  Both artifact archives matched GitHub SHA-256. The assembled five packages,
  metadata, notes file and checksums passed release_set.py verification for
  v1.3.1-preview.0. ZIP attestation lookup returned HTTP 404. Do not publish this set.
- Windows 1,801 tests passed and two skipped before these changes. Linux CI passed
  164 and skipped five. Ubuntu WSL portable install, self-test and uninstall
  passed, as did the AppImage self-test in extraction mode. No physical USB in WSL.
- [Partial hardware results](../production/PHYSICAL_USB_TEST.md) cover an isolated
  folder only. Startup and six WPF navigation buttons were checked at 125% scaling.
  Automatic selection of an unrelated drive during QA prompted the selection fix.
- Rebuild from this branch and rerun checks on each integrated head. Verify the
  remaining physical rows, assisted navigation, additional DPI settings, Linux
  desktop and live download recovery. Obtain explicit approval before destructive
  testing or stable unsigned publication. No publication or owner agreements executed.

## Previous engineering record

**Updated (UTC):** 2026-12-25T22:55:00Z  
**Agent / Model:** Antigravity + Neon  
**Organization:** Forger Digital Solutions (FDS)  
**Budget Spent:** `$0.00`  
**Stable Release Published:** NO (awaiting physical USB `J:` hardware certification on owner's Windows workstation and explicit owner release approval)  
**Destructive Physical USB Operations Executed:** NONE  

---

## 1. Exact Repository, Branch & PR State

### Primary Repository: `Forger-Digital-Solutions/ForgerEMS`

| Track | Branch | Latest Code Commit | PR | Base Branch | CI Status (Verified 2026-12-25) |
| --- | --- | --- | --- | --- | --- |
| **Published Preview (`main`)** | `main` | `e401e75` (`v1.3.0-preview.1`) | — | — | Published 2026-12-24 (data-loss & fake-capacity warnings active on website) |
| **v1.3.1 Safety Candidate (Stack Step 1)** | `claude/charming-heisenberg-pvt4dl` | `828dd2d` | [PR #7](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/7) | `main` | Green |
| **v1.3.1 Safety Candidate (Stack Step 2)** | `antigravity/v1.3.1-safety-hardening` | `ca2615a` | [PR #9](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/9) | `claude/charming-heisenberg-pvt4dl` | Green |
| **v1.3.1 Safety Candidate (Stack Tip)** | `antigravity/v1.3.1-safety-continuation` | `99ff506` *(+ this docs/handoff commit)* | [PR #11](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/11) (Draft) | `antigravity/v1.3.1-safety-hardening` | **100% PASS** (`build` `51857914539`, `linux` `51857914744`, `package` `51857914558` across Server 2022 / Server 2025 / Win11 Arm64) |
| **v1.4.0 Full Rebuild (Stack Step 1)** | `claude/forgerems-full-rebuild` | `fe60f25` | [PR #8](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/8) | `claude/charming-heisenberg-pvt4dl` | Green |
| **v1.4.0 Full Rebuild (Stack Step 2)** | `antigravity/v1.4.0-full-rebuild-parity` | `1fd543b` | [PR #10](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/10) | `claude/forgerems-full-rebuild` | Green |
| **v1.4.0 Full Rebuild (Stack Tip)** | `antigravity/v1.4.0-rebuild-continuation` | `09a3685` *(+ this docs/handoff commit)* | [PR #12](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/12) (Draft) | `antigravity/v1.4.0-full-rebuild-parity` | **100% PASS** (`build` `51858098109`, `linux` `51858097697`, `package` `51858097706` across Server 2022 / Server 2025 / Win11 Arm64) |

**Exact Merge Order (when owner authorizes release — keep v1.3.1 strictly independent of v1.4.0):**
1. **v1.3.1 release track:** Merge PR #11 -> PR #9 -> PR #7 -> `main` (squash or merge bottom-up after physical USB `J:` sign-off). Tag and publish `v1.3.1` only with explicit owner approval.
2. **v1.4.0 track (separate later release):** Rebase/retake PR #8 onto `main` after v1.3.1 lands, then merge PR #12 -> PR #10 -> PR #8 -> `main` after Mode C2 physical verification and owner approval.

### Official Website Repository: `Forger-Digital-Solutions/forger-digital-solutions.github.io`

- **PR #23:** [Polish ForgerEMS product pages, USB workflows roadmap, SEO/a11y, and Linux alignment](https://github.com/Forger-Digital-Solutions/forger-digital-solutions.github.io/pull/23)
- **Status:** **MERGED** into `main` at `5495bdeadf5e3ceb8b0fd4ce16412ea580e56961` (`2026-12-25T22:52:45Z`).
- **Pre-merge CI (`51859038660`):** `Dependency Security Gate` PASS, `Unit, Kayla Gates & Production Build` PASS (71 files / 1,103 tests), `Playwright Browser Certification` PASS (desktop & mobile e2e, data-loss warning checks, axe-core accessibility).
- **Published Release Integrity:** `v1.3.0-preview.1` remains the published release on `forgerdigitalsolutions.com` with all `ForgerEmsDataLossWarning` notices (`v1.3.0-preview.1`, `v1.2.4-preview.1`, `v1.2.3-preview.1`) preserved intact.

### Private Repository: `Forger-Digital-Solutions/ForgerEMS-Private`
- Untouched and clean on `main` @ `71a4b2d`.

---

## 2. Engineering Work Completed in This Session

### v1.3.1 Safety & Polish (`antigravity/v1.3.1-safety-continuation`)
1. **Dangling symlink & broken NTFS junction bypass closed:** Replaced PowerShell 5.1 `Test-Path` checks in `backend/Setup_Toolkit.ps1`, `backend/Update-ForgerEMS.ps1`, and `backend/ToolkitManager/Get-ForgerEMSToolkitHealth.ps1` with `[IO.File]::GetAttributes` reparse-point inspection; added VHD dangling-junction regression tests in `tools/ci/Test-SmallVolume.ps1`.
2. **POSIX path traversal & Linux mount hardening:** Added `..`/`//` normalization and missing Unix live/system roots in `src/ForgerEMS.Core/Models/UsbTargetSafety.cs`; marked `iso9660`/`squashfs` read-only and filtered blank mountpoints in `src/ForgerEMS.Linux/Platform/LsblkParser.cs`.
3. **Linux 200% High-DPI window overflow fixed & visually verified:** Added `src/ForgerEMS.Linux/Platform/WindowBoundsCalculator.cs` (5 new unit tests in `tests/ForgerEMS.Linux.Tests/WindowBoundsCalculatorTests.cs`), lowered `MainWindow.axaml` `MinWidth`/`MinHeight` to `760`/`460`, clamped initial window size & centered coordinates to active screen working area/bounds in `MainWindow.axaml.cs`, tightened Terms Consent padding, and fixed `ToolkitView.axaml` category checkbox clipping using `DockPanel`. Visually confirmed on Xvfb (`1920x1080` @ `AVALONIA_GLOBAL_SCALE_FACTOR=2`) at exact geometry `1888x1008+16+36` with zero clipping.
4. **Clean `IDisposable` lifecycle (`CA1001` / `CA1859` resolved):** Implemented `IDisposable` on `MainViewModel`, `DrivesPage`, and `ToolkitPage` (cancelling and disposing `_operation` safely on window close; updated `DrivesPage._validation` to concrete `DriveValidationService`).
5. **Non-destructive physical USB `J:` certification runner:** Added `tools/Test-PhysicalUsbSafe.ps1` (strictly read-only by default; opt-in `-RunWriteTests` uses only a uniquely named disposable subfolder with SHA-256 preservation & 16 MiB I/O integrity probe; refuses OS/boot/internal/VTOYEFI/ambiguous disks; NEVER formats, erases, repartitions, or runs Ventoy/Mode C2) and updated `docs/production/PHYSICAL_USB_TEST.md`.

### v1.4.0 Full Rebuild & Parity (`antigravity/v1.4.0-rebuild-continuation`)
1. Merged all v1.3.1 safety, HiDPI, disposal, and `Test-PhysicalUsbSafe.ps1` work cleanly.
2. Hardened Linux `ToolkitPage` (live USB drive-swap revalidation before every write + `ClearOperation` cleanup in `RebuildAsync` & `UpdateToolkitAsync`), `ToolkitRebuild.Apply` (`IsLinkOrReparsePoint`), `OwnedFileLedger.Record`, `ManagedToolkitDownloader` (`_forgerems/kept-files` rollback on move failure), `ToolkitMaintenance` (`.forgerems-drive-validator/sample-*.bin` cleanup), and `SupportBundleExporter` (collision-safe, symlink-safe, atomic `.tmp`, expanded PII/secret redaction).
3. Hardened Windows Mode C2 (`backend/Invoke-ForgerEMSUsbDisk.ps1` `-CheckSerial` & `isOffline` guard, `FullRebuildViewModel` serial & Ventoy revalidation, `FullRebuildWindow.xaml` accessibility names, `Close` button, and 150%–200% DPI height/MinHeight sizing).

### Website (`forger-digital-solutions.github.io` PR #23 — Merged)
- Updated `/forgerems/` with `SoftwareApplication` JSON-LD, LCP hero `fetchpriority="high"`, visually-hidden capabilities table `<caption>`, centralized `aria-live="polite"` SHA-256 copy feedback, `/downloads/` + `/releases/` links, and a **USB Workflows & Roadmap** section clearly separating published `v1.3.0-preview.1` from unpublished `v1.3.1` and `v1.4.0`.
- Updated `/products/`, `/forged`, `src/data/products.ts`, and `src/data/projects.ts` to accurately present both Windows x64 and Linux x86-64 `v1.3.0-preview.1` builds.

### Sponsorships, Grants & Google Drive `FDS_Resource_Acquisition` Integration
- Updated `docs/grants/FORGEREMS_SPONSORSHIP_AND_GRANT_EVIDENCE_PACK.md` (v2.0) and authored 4 packets in `docs/grants/packets/`:
  - `01_MICROSOFT_STORE_FREE_MSIX_SIGNING_PACKET.md` (`$0` onboarding + free Microsoft MSIX signing; documents Individual vs Company legal/D-U-N-S split)
  - `02_FLATHUB_LINUX_DISTRIBUTION_PACKET.md` (`$0` proprietary upstream hosting via `LicenseRef-proprietary` + Sept 2026 AI disclosure rules)
  - `03_USB_HARDWARE_VALIDATION_LAB_OUTREACH_PACKET.md` (reconciled with submitted `FDS-HW-005` SanDisk & active Lenovo deadlines Dec 31 / Jan 3; adds Plugable Technologies + Kingston/Sabrent/WD test-bench outreach draft)
  - `04_FORGEREMS_COMMAND_CENTER_INTEGRATION.json` (non-destructive Command Center ingestion payload)
- Uploaded all evidence, screenshots, and drafts non-destructively to Google Drive without modifying `fds_resource_acquisition.db`:
  - `FDS_Resource_Acquisition/Evidence/ForgerEMS` (`1AFAAJAGf7VAB137piXHvKLHs0hLJv6Vg`)
  - `FDS_Resource_Acquisition/Command_Center/application_drafts` (`1irwzHs0XhJGPlWIVdDZK_Ly_ELWIEa5l`)
  - `FDS_Resource_Acquisition/Hardware_Infrastructure/Outreach_Drafts` (`1SsC34nav-X7nk8Xm2K361P9tHd-4IB7e`)

---

## 3. Verified Test Counts

| Suite | v1.3.1 (`99ff506`) | v1.4.0 (`09a3685`) | Notes |
| --- | --- | --- | --- |
| Windows xUnit (`build.yml` on `windows-latest`) | **1,801 passed, 0 failed** | **1,817 passed, 0 failed** | Includes VHD `Test-SmallVolume.ps1` (+ `Test-UsbDiskErase.ps1` on v1.4.0) |
| Windows Install/Upgrade/Uninstall (`package.yml`) | **102 checks × 3 OSes PASS** | **102 checks × 3 OSes PASS** | Windows Server 2022, Server 2025, Windows 11 Arm64 |
| Linux xUnit (`ForgerEMS.Linux.sln` Release) | **164 passed, 0 failed** | **197 passed, 0 failed** | + 5 `scsi_debug` kernel virtual-disk tests PASS in CI + 4 Linux distros |
| Linux GUI Smoke & HiDPI (Xvfb) | **PASS @ 100% & 200% DPI** | **PASS @ 100% & 200% DPI** | Visual screenshot inspection confirmed zero clipping (`1888x1008+16+36`) |
| NuGet Vulnerability Audit | **0 vulnerable packages** | **0 vulnerable packages** | `dotnet list package --vulnerable --include-transitive` |
| Website (`forger-digital-solutions.github.io`) | **71 files / 1,103 tests + Playwright + axe-core PASS** | — | Run `51859038660`; PR #23 merged `5495bde` |

---

## 4. Remaining Hardware Tests & Pending Owner Approvals

### Hardware Environment Boundary (Transparent Disclosure)
This remote development VM is headless Ubuntu 24.04 x86-64 without access to the owner's physical Windows laptop (Dell Precision 5540) or physical USB drive `J:`. Physical USB hardware certification **has not yet been executed** and must NOT be claimed passed until run on the workstation.

### Exact Commands to Run on the Owner's Windows Workstation (Dell Precision 5540)
1. **Strictly read-only hardware identification & safety gate on `J:`:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\tools\Test-PhysicalUsbSafe.ps1 -DriveLetter J
   ```
2. **After verifying the read-only inventory on `J:`**, run safe disposable-folder write/SHA-256 preservation & 16 MiB I/O check (never touches existing user files):
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\tools\Test-PhysicalUsbSafe.ps1 -DriveLetter J -RunWriteTests
   ```
3. **Manual GUI rows 1–9 and 12** in `docs/production/PHYSICAL_USB_TEST.md` using the unsigned Windows candidate artifacts from CI run `51857914558` (v1.3.1 PR #11).

### Explicit Owner Approvals Required Next
1. **Destructive physical USB `J:` tests (optional):** Explicit confirmation that `J:` has no irreplaceable data before running Ventoy install (row 10), Mode C2 Erase & Rebuild Entire USB (v1.4.0), or whole-drive destructive fake-capacity write testing.
2. **v1.3.1 Stable Release Publication:** After `J:` non-destructive pass, owner sign-off to merge PR #11 -> PR #9 -> PR #7 -> `main`, tag `v1.3.1` (accepting unsigned status under `$0` limit), and run `scripts/sync-forgerems-release.mjs v1.3.1` on the website.
3. **Sponsorship / Distribution Decisions:**
   - `APR-FEMS-001`: Choose Microsoft Store Individual (`$0` personal/non-commercial) vs defer Company (`$0` after NJ business registration + D-U-N-S).
   - `APR-FEMS-002`: Approve Flathub `LicenseRef-proprietary` submission & AI-disclosure wording after `v1.3.1` ships.
   - `APR-FEMS-003`: Select hardware vendors (Plugable/Kingston/Sabrent/WD) to contact after checking active Lenovo deadlines (`FDS-HW-001` **2026-12-31**, `APR-P2-004` **2027-01-03**) and pending SanDisk reply (`FDS-HW-005`).
   - Ingest `FORGEREMS_COMMAND_CENTER_INTEGRATION.json` into the local Windows `Command_Center/data/fds_resource_acquisition.db` when ready.

---

## 5. Exact Next Commands for the Next Agent

```bash
# 1. Always put .NET 10.0.405 on PATH if continuing in this VM
export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT="$HOME/.dotnet"

# 2. Check current PR stack status
gh pr list --repo Forger-Digital-Solutions/ForgerEMS --state open

# 3. On Windows workstation with physical J: attached:
# powershell -ExecutionPolicy Bypass -File .\tools\Test-PhysicalUsbSafe.ps1 -DriveLetter J
```
