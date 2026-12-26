# ForgerEMS — Frequently asked questions

**ForgerEMS** = **Forger Engineering Maintenance Suite**, built by **Forger Digital Solutions**.

**Support:** [ForgerDigitalSolutions@outlook.com](mailto:ForgerDigitalSolutions@outlook.com)

This page is practical guidance, not legal advice. See also [TERMS_OF_USE.md](TERMS_OF_USE.md), [PRIVACY_AND_DATA_HANDLING.md](PRIVACY_AND_DATA_HANDLING.md), and [LEGAL_NOTICES.md](LEGAL_NOTICES.md). Environment variables: [ENVIRONMENT.md](ENVIRONMENT.md). Campaign FAQ: [marketing/PUBLIC-FAQ.md](marketing/PUBLIC-FAQ.md).

ForgerEMS is independent and is not affiliated with, sponsored by, or endorsed by Microsoft, Linux distributions, hardware vendors, driver vendors, or third-party tools referenced in the app. Names are used only to identify compatibility, official resources, or supported technician workflows.

---

## Quick-start FAQ

### What is ForgerEMS?
ForgerEMS (Forger Engineering Maintenance Suite) is a Windows technician workbench built by Forger Digital Solutions for USB toolkit creation, drive validation, USB/port intelligence, system information, Driver Hub vendor guidance, and local-first diagnostics.

### What does it do?
It gives technicians one local app to prepare USB repair media, validate removable drives, map USB ports, look up official vendor driver/support pages, and inspect local system context. It does not repair devices automatically or replace professional judgment.

### Is it free?
ForgerEMS preview builds are distributed at no cost. Future licensing tiers may be introduced; the current preview does not enforce paid licensing.

### Which Windows versions are supported?
Windows 10 build 19041 (20H1) or later, x64. Windows 11 is recommended. Wine/VM environments are experimental and not production-certified.

### Does it require installation?
No. The **portable ZIP** runs without installation after extraction. A separate **installer EXE** is available for users who prefer an installed app.

### What is the difference between the installer and the portable ZIP?
- **Portable ZIP:** extract anywhere and run `ForgerEMS.exe` or `START_HERE.bat`. Leaves no Windows Installer footprint and is easy to move between PCs.
- **Installer:** writes the app into `Program Files`, creates Start-menu shortcuts, and can enable optional Deep Sensor Mode. Both packages contain the same app files.

### Does it need administrator privileges?
Most features work as a normal user. Only optional actions such as Elevated Scan or Deep Sensor Mode may request administrator approval through Windows UAC. The app never silently elevates.

### Does it install drivers?
No. ForgerEMS does not install, load, start, or ship a kernel driver in this preview. The optional Deep Sensor Mode uses bundled user-mode read-only sensor providers where packaged. Driver Hub only opens vendor web pages or copies shortcuts.

### Does it modify system settings?
No global system changes are made. The installer writes its own registry keys and shortcuts. The app reads Windows/driver information only; it does not change Windows Update settings, install drivers, or modify system configuration.

### Does it require internet access?
Core local workflows work offline. Internet is used only for user-triggered actions such as update checks, `Verify Links` metadata probes, or opening vendor web pages from Driver Hub.

### Does it collect diagnostic information?
ForgerEMS stores logs, reports, and profiles **locally** under `%LOCALAPPDATA%\ForgerEMS\`. No automatic telemetry or diagnostic upload to Forger Digital Solutions occurs. Support bundles are exported only when you explicitly choose to and confirm.

### How is personal information handled?
ForgerEMS keeps personal/device context on your machine. It does not sell user data or upload it automatically. Support emails should include only sanitized screenshots and short log excerpts; never send passwords, keys, serial numbers, or private customer data.

### How do I update ForgerEMS?
Use the in-app update check (Settings → check for updates). It reads public GitHub Releases for this repo and lists eligible newer versions; nothing is downloaded or installed unless you confirm. You can also download the latest ZIP manually from the [releases page](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases).

### How do I uninstall it?
- **Portable:** delete the extracted folder and remove `%LOCALAPPDATA%\ForgerEMS\` if you no longer want your local data.
- **Installer:** use **Add or remove programs** (or **Apps → Installed apps**) and uninstall **ForgerEMS**. You may also remove leftover data under `%LOCALAPPDATA%\ForgerEMS\` if desired.

### Where can I report bugs?
Email [ForgerDigitalSolutions@outlook.com](mailto:ForgerDigitalSolutions@outlook.com) with the app version, Windows version, steps to reproduce, expected vs actual behavior, and sanitized logs. Do not send secrets. See [BETA_ISSUE_REPORT_TEMPLATE.md](BETA_ISSUE_REPORT_TEMPLATE.md).

### How can I request features?
Send a short description of the workflow or problem to [ForgerDigitalSolutions@outlook.com](mailto:ForgerDigitalSolutions@outlook.com) or open a focused GitHub issue/discussion if public feedback is enabled.

### What limitations apply to preview releases?
Preview builds are unsigned, may contain bugs, and are not production-certified. Features, UI, packaging, and docs may change. Diagnostics and guidance are advisory, not guaranteed. The current installer lifecycle certification is incomplete.

### How do I identify the authentic official download?
Only download from the official GitHub repository: `Forger-Digital-Solutions/ForgerEMS`. The release page shows the exact filenames `ForgerEMS-v<version>.zip` and `ForgerEMS-Setup-v<version>.exe` (Linux: `.deb`, `.AppImage` and `.tar.gz`) with published SHA-256 hashes. Verify the hash with `Get-FileHash` in PowerShell before running.

---

## What should I download first?

**The portable ZIP — not the standalone EXE first.** On [GitHub Releases](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases), under **Assets**, choose `ForgerEMS-v<version>.zip`, extract, review the included docs, then run **`START_HERE.bat`** or **`ForgerEMS.exe`**.

Step-by-step: [FIRST_TESTER_DOWNLOAD_FLOW.md](FIRST_TESTER_DOWNLOAD_FLOW.md) · Browser issues: [DOWNLOAD_TROUBLESHOOTING.md](DOWNLOAD_TROUBLESHOOTING.md).

---

## Why is Windows warning me?

**SmartScreen** and similar protections flag **new or less-known** programs. ForgerEMS beta builds are expected to show **more friction** on a raw **installer EXE** than on a **ZIP** you extract yourself.

ForgerEMS does **not** ask you to disable Windows security. Prefer **ZIP → `START_HERE.bat`**, and verify **`CHECKSUMS.sha256`** when you can. Details: [DOWNLOAD_TROUBLESHOOTING.md](DOWNLOAD_TROUBLESHOOTING.md).

---

## Why should I download the ZIP instead of the EXE?

You get a portable app folder with `ForgerEMS.exe`, `START_HERE.bat`, verification hints, checksums, and legal/help docs — a clearer first path than double-clicking an unfamiliar **`.exe`** straight from the browser. Chrome and Edge also behave differently on `.exe` vs `.zip`.

---

## Why is the command-center background static?

ForgerEMS uses a packaged static command-center image so the app stays responsive while logs and toolkit checks run.

---

## What is `START_HERE.bat`?

It is the **supported entry point** after you extract the release ZIP. It walks you through checks and launches the portable app from the verified folder you chose. The first app launch shows the Terms of Use gate before main tools unlock.

---

## Do I need to accept Terms before using the app?

Yes. On first launch, ForgerEMS shows a Terms of Use gate before the main tools are usable. Acceptance is stored locally with the terms version, accepted timestamp, app version/build, and terms hash. If the terms version changes, the app prompts again.

---

## Does Terms acceptance allow log or report sharing?

No. Exporting support bundles, logs, or reports requires a separate confirmation because those files may include local device/context information. Review exported files before sending them.

---

## How do updates work?

The app checks **official GitHub Releases** for this repo (not every git commit). New versions appear when maintainers publish a **tagged GitHub Release**. The app picks the **highest eligible semantic-version** release (stable only by default; drafts and malformed release metadata are skipped), then inspects assets (**ZIP** recommended, **EXE** advanced in the UI).

Read: [UPDATE_SYSTEM.md](UPDATE_SYSTEM.md).

---

## Why is not my USB detected?

Common causes: the volume is **too small** or is a **special boot slice** (pick the large **data** partition), the device is **locked** by another app, or Windows has not finished mounting it. In **USB Intelligence** / **USB Builder**, pick a **large removable data** partition, not tiny EFI-style slices unless the flow explicitly asks for them.

If a benchmark was never run for the current selection, speed may show as **not measured yet** until you complete a run.

---

## What does “Manual Required” mean in Toolkit Manager?

Licensing, vendor rules, or verification limits mean ForgerEMS **cannot legally or safely auto-download** that item. Use the **link or instructions** in the app, place files where the manifest expects, then run **Refresh Health**.
If a managed file is present but checksum source resolution is currently unavailable, ForgerEMS reports it as present with pending verification rather than missing.
If a related managed download is already installed and checksum-verified, a missing info shortcut can show as **covered by managed download** / **shortcut suppressed** with **no action needed**. That is not a Manual Required blocker.

## When does Toolkit Manager inspect a USB?

ForgerEMS does **not** run Toolkit Manager health inspection at app startup, when you select a USB, or when a USB is plugged in. The Toolkit Manager shows its idle or cached state until you explicitly select **Refresh Health** or **Full Verify**. This keeps startup responsive and avoids background directory enumeration, hashing, PowerShell health checks, and removable-drive inspection.

USB insertion and removal still refresh the lightweight USB Builder and Port / USB Intelligence device lists through Windows device notifications after a short debounce. This does not start Toolkit Manager, USB Builder setup, package downloads, or any write operation.

## Why is Setup USB red?

The red **Setup USB** action is deliberately prominent because it starts the confirmed USB preparation workflow. Selecting a drive does not start it. The existing target validation, warning, and confirmation steps still apply before any preparation action can run.

## Which package updates are automatic?

Only manifest-approved managed downloads with checksum coverage participate in managed update and download workflows. ForgerEMS verifies downloads before accepting them and does not silently execute installers. BIOS/firmware, OEM drivers, vendor utilities, license-restricted packages, and browser-gated vendor items remain manual/vendor-directed links. Automatic checks or downloads remain controlled by the existing explicit settings and update workflows; they do not run during application startup or target selection.

## Why does CrystalDiskInfo still show an update available?

The managed CrystalDiskInfo ZIP remains pinned at **9.8.0**. The official Crystal Dew World / SourceForge project currently lists **9.9.1** (`CrystalDiskInfo9_9_1.zip`), but does not provide a machine-readable SHA-256 or SHA-512 value that ForgerEMS can bind to that exact artifact. ForgerEMS therefore reports the update truthfully without downloading or replacing the known-good 9.8.0 file. The official download-page shortcut remains available for technician review.

For every managed package, **downloaded** means the temporary payload was retrieved; **verified/staged** means its required checksum passed and it was atomically promoted to the local package destination; **applied** means a separate, explicit, target-confirmed USB Builder action copied content to a toolkit. Startup and USB insertion do not begin checks, downloads, installer execution, or removable-target writes.

## What is Driver Hub?

**Driver Hub** is a curated official-link app-store-style catalog for GPU utilities, OEM support portals, chipset/network/audio driver pages, BIOS/firmware support links, and Linux driver guidance.

It is **not** a sketchy driver-updater clone. Each card shows **one clear primary action** — `Get`, `Open Driver Page`, `Open Support Page`, `Open Official Download`, or `Open Firmware Guidance` — that opens the official vendor/project page. Helper actions (**Copy Link**, **Add Shortcut to USB**, and **Open Page** when it differs from the primary URL) are tucked behind a small `⋯` overflow button on each card so the catalog stays scannable like the App Store / Microsoft Store. ForgerEMS does **not** claim a driver is outdated or current unless a real version comparison exists, does **not** auto-run installers, does **not** auto-download model-specific OEM packages, does **not** upload service tags or serial numbers, and does **not** automate BIOS/firmware flashing.

Recommendations are hints only, based on detected manufacturer/GPU/CPU/platform data from System Intelligence when available. Brand tiles are text monograms, not bundled vendor logo assets. Firmware cards remind you to confirm the exact model, power, battery/AC state, and vendor instructions before updates.

Releases run an optional link-health pass via `tools/Test-DriverHubLinks.ps1` (source checkout only — developer tooling is not shipped in the package), which probes each catalog URL with a reasonable timeout and a real-browser user agent. Some vendor pages reject automated checkers (HTTP 401 / 403 / 429) even when the page opens fine in a real browser — the script reports those as `ForbiddenLikelyOk` and only fails on confirmed 404s. The unit tests never depend on live vendor reachability.

---

## What is the USB Builder Profile?

The **USB Builder tab → USB Builder Profile** lets you pick which toolkit packs Setup USB and Update USB seed or refresh on the selected target. Each pack is one of:

- **Core ForgerEMS USB structure** (required, cannot be turned off): the folders, logs, manifest, and Ventoy safety structure ForgerEMS needs to operate.
- **ForgerEMS Portable App** (default on): packaged app files under `_apps\ForgerEMS`, legal/help docs under `_docs\ForgerEMS`, and local support folders under `_logs\ForgerEMS`.
- **Windows installers and recovery** (default on): official Microsoft Windows 10 / 11 / Server download shortcuts, ADK / WinPE references, and the modern Windows workflow folders.
- **Legacy Windows manual media drop folders** (default on): tracking folders for Windows 8.1 and older. ForgerEMS never downloads legacy Windows ISOs.
- **Linux rescue and installer tools** (default on): managed Linux rescue ISOs and installer/recovery workflows.
- **Diagnostic Tools for USB** (default on): USB/downloadable disk, imaging, hardware-test utility links, security, and portable technician utilities. This is not the removed in-app Diagnostics tab; expanded repair analysis and advanced system inventory are moving to Dr. Forge.
- **OEM recovery links and vendor tools** (default on): official vendor support, driver, and recovery utility shortcuts.
- **macOS installer workflow** (default off, manual media required).
- **Android platform tools and firmware workflow** (default off, manual media required).
- **iOS / iPadOS restore workflow** (default off, manual media required).

Buttons: **Select recommended** restores the default set, **Select all** turns every pack on, **Reset to defaults** matches a fresh install. Each pack card also has a **Pick items** button that opens a focused picker for that category, where you can check or uncheck individual downloads, OS installers, ISOs, drop folders, recovery links, and vendor shortcuts. The picker only edits the selection — nothing downloads until you run a build/download action — and Cancel discards changes. Your choice is saved per user at `%LOCALAPPDATA%\ForgerEMS\Runtime\config\usb-builder-profile.json`.

Important behavior:

- **Unchecking a pack only skips seeding/updating it on this run.**
- **It does not delete files already on the USB.** Existing user-supplied media, drop folders, and prior toolkit content are left alone.
- Core safety structure always runs even if everything else is off.

---

## Does ForgerEMS auto-download macOS, iOS / iPadOS, or Android media?

**No.** ForgerEMS is Windows-first and does not redistribute or auto-download:

- macOS installers, DMGs, or PKGs.
- iOS / iPadOS IPSW files.
- Android OEM firmware (Samsung, Motorola, OnePlus, etc.).

What the mobile/macOS packs do provide:

- **macOS**: shortcuts to Apple's official download, recovery, and `createinstallmedia` guides. A compatible Mac may be required. Drop user-supplied installer media into `ISO\macOS\macOS-Manual-Installer-Drop\<version>\` for tracking. ForgerEMS does not redistribute Apple installers.
- **Android**: official download shortcuts for Android SDK Platform-Tools (adb / fastboot), Google Pixel factory / OTA images, and AOSP source/build documentation. Samsung, Motorola, and OnePlus open the official vendor support sites. Drop user-supplied firmware into `ISO\Android\Android-Manual-Firmware-Drop\<vendor>\`. Flashing the wrong firmware can wipe data or brick devices. ForgerEMS does not redistribute Android firmware.
- **iOS / iPadOS**: shortcuts to Apple's official Apple Devices for Windows, Finder / iTunes, recovery mode, and Apple Configurator restore guides. IPSW files are user-supplied; drop them into `ISO\iOS-iPadOS\iOS-Manual-IPSW-Drop\<device>\`. Restores can erase devices. Activation Lock and Apple ID ownership are outside ForgerEMS. ForgerEMS does not use third-party IPSW indexes.

ForgerEMS never bypasses licenses, activation, DRM, account locks, or vendor authorization flows.

---

## What do the toolkit action labels mean?

Every catalog item uses one of these labels in its `.url` filename or display:

- **DOWNLOAD** / **AUTO DOWNLOAD**: ForgerEMS can safely download or update this item from an official, redistributable, machine-resolvable source. Checksum verified when the upstream publishes one.
- **MANUAL DOWNLOAD**: ForgerEMS opens an official vendor page; you must choose the variant, sign in, accept license terms, or pick the right device/model. ForgerEMS does not bypass that flow.
- **MANUAL MEDIA REQUIRED** / **MANUAL ISO REQUIRED** / **MANUAL INSTALLER REQUIRED** / **MANUAL IPSW REQUIRED** / **MANUAL FIRMWARE REQUIRED**: you must supply the ISO, installer, IPSW, or firmware yourself. Used for legacy Windows, macOS installers, iOS / iPadOS IPSW, and OEM Android firmware. Drop your legally obtained file in the matching folder; ForgerEMS does not redistribute these.
- **GUIDE**: official how-to instructions (Apple `createinstallmedia`, recovery mode, AOSP build guide, etc.).
- **INFO**: true reference material — release notes, lifecycle pages, ADK references. Not a substitute for a missing download.

---

## What does “Verify Links” do in Toolkit Manager?

**Verify Links** asks ForgerEMS to contact official toolkit URLs using **safe HTTP metadata checks** — typically **HEAD**, with a **small ranged GET** fallback when some hosts block HEAD. The verifier records reachability, HTTP status (when available), redirect hosts, content-length hints when exposed, and compares those signals to your manifest/checksum columns **without fetching entire installers or ISOs** and **without executing anything it downloads**. Runs are **timeout-bounded** and **cancellable**, and work gracefully **offline** (results fall back to Unknown / Offline rather than pretending links were validated).

---

## What is the Toolkit Readiness Score?

A 0–100 score for your current toolkit state on the selected USB target. It starts at 100 and is reduced by: missing required items (−12 each, max −50), checksum verification failures (−15 each, max −40), managed updates available (−6 each), pending verification items (−3 each), link verification failures from **Verify Links** (−6 each, max −18), USB target warnings, and Ventoy issues. Labels: **Ready** (≥85), **Mostly Ready** (70–84), **Needs Attention** (45–69), **Not Ready** (<45 or hard blockers present). Run **Refresh Health** to recalculate. The score also shows your top strengths, top blockers, and a next recommended action.

---

## What is a machine profile?

A local file ForgerEMS saves under `%LOCALAPPDATA%\ForgerEMS\Runtime\profiles\` to remember this machine's health score, toolkit readiness, USB benchmark results, best-use category, and resale estimates between sessions. The profile uses a ForgerEMS-generated ID — not your hardware serial number. It is never uploaded automatically.

---

## Is this safe?

No beta program can promise “100% safe,” but ForgerEMS is designed for **technician workflows**: confirmations for risky steps, **ZIP-first** distribution with checksums, and **local-first** scans. **You** remain responsible for what you download and run, including third-party ISOs and tools. See [LEGAL.md](LEGAL.md).

---

## How do I verify `CHECKSUMS.sha256`?

Open PowerShell in the folder that contains the ZIP and `CHECKSUMS.sha256`. For example:

```powershell
Get-FileHash .\ForgerEMS-v1.3.1.zip -Algorithm SHA256
```

Compare the `Hash` line to the line in `CHECKSUMS.sha256` for that filename.

---

## Why does USB speed say “Not measured yet”?

Read/write labels come from a **USB benchmark** on a **safe removable** target you selected. Until a benchmark completes for that selection, the UI shows that speed has not been measured.
When Windows cache effects are suspected, ForgerEMS marks read speed as unverified and prioritizes measured write speed plus topology/port evidence for builder recommendations. A later clean benchmark can replace the suspect reading.

---

## How do I use USB mapping?

In **USB Intelligence**: **Start USB Mapping** → **Capture Current Port** → move the device to another physical port → **Detect Port Change** → enter a short label → **Save Port Label**. Labels are stored in your **local** machine profile.

---

## Does ForgerEMS upload my system info?

There is **no automatic upload** to Forger Digital Solutions when you run local scans. Reports and logs stay under **`%LOCALAPPDATA%\ForgerEMS\`**.

---

## What is Dr. Forge Intake?

Dr. Forge Intake is ForgerEMS' local bridge to a packaged **Dr. Forge CLI**. Select `drforge.exe` in Toolkit Manager or place the package under an app-local Dr. Forge tools folder, then use **Check Package**, **Refresh Status**, **Generate Report**, or **Generate Archive**.

ForgerEMS consumes the packaged CLI/Core contract through a process boundary. It reads `drforge-cli-release-manifest.json` when available, verifies `SHA256SUMS.txt` when present, runs readiness checks with `drforge --version`, `drforge sensor-core --help`, and `drforge sensors driver-status --json`, then writes generated reports under the local Runtime reports folder.

The card can show the package/configured state, CLI version/commit when available, safe driver-status summary, last successful scan/report time, recent app-managed Dr. Forge report/archive history, and a local read-only report preview with parsed sections plus Raw Preview when supported. **Open Report Folder** opens the local app-managed reports folder; **Copy Status Summary** copies the local status text; **Copy Report Summary** copies a concise selected-report summary without full raw contents.

If the package is missing or not configured, ForgerEMS shows **Not configured** / setup-needed copy instead of crashing. ForgerEMS does not load Dr. Forge WPF/provider internals.

---

## Does Dr. Forge replace full hardware-monitor tools?

No. Dr. Forge runs as a local user-mode hardware intake/report tool. ForgerEMS treats the current no-driver/user-mode fallback driver-status as normal and safe: no production sensor driver is shipped or loaded, no driver install/start/load/elevation action is taken, and driver-required readings stay **Unavailable** until a future signed-driver phase. Unavailable readings are shown as **Unavailable**, not zero.

ForgerEMS does **not** claim full HWiNFO / CPU-Z / LibreHardwareMonitor parity. Reports may include local device/context information, so review them before sharing. Dr. Forge report/archive files are included in support bundles only when you explicitly choose to include them. Report history is read from the app-managed Runtime reports folder only; ForgerEMS does not crawl arbitrary folders or upload reports automatically.

## Can I preview local Dr. Forge reports inside ForgerEMS?

Yes. Toolkit Manager can select an app-managed Dr. Forge report/archive/snapshot and show a safe local preview. Preview is read-only: known JSON reports can show parsed Report Summary, Device / System, CPU, Memory, Storage, Battery, Thermals / Sensors, Driver / Safety Status, and Report Metadata sections; unknown JSON uses capped Raw Preview fallback; Markdown is capped plain text; ZIP/archive previews are metadata-only. Reports stay in Dr. Forge app-managed storage unless you explicitly export or include them in a support bundle. No driver install, start, load, or elevation action is performed.

---

## Does ForgerEMS require HWiNFO, AIDA64, CPU-Z, or vendor tools?

No. ForgerEMS uses its own local **Forger Sensor Stack**. Forger Sensor Core is active by default, and approved bundled providers are used only where legally allowed. There is no paid third-party tool requirement and no user-required HWiNFO, AIDA64, CPU-Z, or vendor-tool download for System Intelligence.

---

## What is the difference between Standard Scan and Elevated Scan?

**Standard Scan** runs without administrator privileges and covers most hardware, health, USB, and toolkit checks. It is always available and is the default.

**Elevated Scan** is an optional deeper scan that requests Windows administrator access to extend coverage — for example, certain security checks, low-level sensor data, and system areas that Windows restricts to admin processes. If ForgerEMS is already running as administrator, the Elevated Scan path runs directly without a UAC prompt. If ForgerEMS is not elevated, the app requests UAC by relaunching itself as administrator and continues the scan automatically after approval.

If Windows or your security policy blocks the admin handoff (UAC cancelled, endpoint security policy, execution policy, or SmartScreen), ForgerEMS now shows a friendly explanation rather than a raw error code. The Standard Scan result remains available and is not affected.

**Restart as Administrator** is optional. It improves Elevated Scan and Deep Sensor Mode coverage but is not required for normal use. **Copy Admin Command** remains a beta diagnostic fallback for environments where UAC launch cannot be automated.

---

## What is Deep Sensor Mode?

Deep Sensor Mode is an optional local read-only sensor mode inside the Forger Sensor Stack. It may improve **Hardware X-Ray** coverage for temperatures, clocks, load, fan RPM, and storage wear when supported. It enables bundled reviewed sensor providers where packaged and does not require separate user downloads; it is not permanent administrator permission and it is not an external tool bridge.

Forger Sensor Service is a future optional local service and is not installed in this build. Forger Deep Sensor Driver is roadmap only and is not included in this build.

---

## Does ForgerEMS control my fans, voltage, clocks, BIOS, or firmware?

No. ForgerEMS only reads supported sensor data. It does not control fans, voltages, clocks, overclocking, undervolting, BIOS, or firmware.

---

## Why are some sensors missing?

Some machines do not expose certain sensors through Windows, firmware, drivers, permissions, or available read-only providers. Unavailable readings are coverage limits, not failures.

---

## Does ForgerEMS upload my sensor data?

No automatic upload. Reports and logs stay local unless you choose to copy, export, or share them.

---

## Can Deep Sensor Mode require administrator access?

Some sensors may require admin access, vendor drivers, firmware support, or the future Forger Deep Sensor Driver, but Deep Sensor Mode itself is not the same as admin permission. Windows may ask for UAC approval when you run Elevated Scan. ForgerEMS reports unavailable readings honestly when approval or hardware support is not available.

This is not a failure. Many laptops do not expose CPU package power, fan speed, VRM, or EC telemetry through standard Windows APIs.

---

## Is LibreHardwareMonitor included?

Yes, where packaged, ForgerEMS includes **LibreHardwareMonitorLib** as a bundled local read-only sensor provider under MPL-2.0 with license and notice files included.

---

## Can I turn Deep Sensor Mode off?

Deep Sensor Mode defaults to **Off**. The in-app Settings toggle was retired in v1.2.4-preview.1; the mode is only enabled through the optional installer checkbox or an environment variable/testing override, and older saved values are ignored safely when unsupported.

Related docs: [FORGER-SENSOR-STACK.md](FORGER-SENSOR-STACK.md), [SENSOR-LIMITATIONS.md](SENSOR-LIMITATIONS.md), and [FORGER-DEEP-SENSOR-DRIVER-ROADMAP.md](FORGER-DEEP-SENSOR-DRIVER-ROADMAP.md).

---

## What is Free vs Pro preview?

During beta, **Pro** or preview capabilities may be visible for feedback; **licensing is not enforced** yet. Treat preview labels as informational.

---

## Where are logs stored?

Typical locations: **`%LOCALAPPDATA%\ForgerEMS\logs`** and **`%LOCALAPPDATA%\ForgerEMS\Runtime\logs`**. Reports often appear under **`%LOCALAPPDATA%\ForgerEMS\Runtime\reports`**. Review and **redact** before sharing.

---

## How do I report beta issues?

Email **ForgerDigitalSolutions@outlook.com** with app version, Windows version, steps, expected vs actual, and screenshots. Attach **sanitized** log excerpts only. **Do not** send API keys, tokens, passwords, product keys, serial numbers, or private files. Template: [BETA_ISSUE_REPORT_TEMPLATE.md](BETA_ISSUE_REPORT_TEMPLATE.md).

---

## What is Drive Validator?

**Drive Validator** (USB Builder tab → **Open Drive Validator** opens the Drive Validator Wizard) writes **temporary ForgerEMS test files** into **free space** on a selected removable USB target, reads them back, and checks for verification errors or suspicious capacity behavior. It does **not** format the drive and does **not** delete your existing files — only files under `.forgerems-drive-validator` are created and removed afterward.

- The **Drive Validator Wizard** walks you through **Select target → Choose mode → Safety review → Running → Results** with a live **media integrity map** of region tiles. The compact card on the USB Builder tab is the entry point and shows the last validation status/age for the selected drive.
- **Quick Safe Check** and **Sampled Check** write a few MB to a few tens of MB and read them back. They find read and write errors. They **cannot reveal a fake-capacity drive**, which needs far more data than that. A passing result begins **"No issues found in sampled validation"** and does **not** prove the drive is genuine, healthy, or fit for any specific use.
- **Full Free-Space Validation** writes **all free space** and only then reads it back, which is what reveals a fake-capacity drive. It tests only as far as the free space reaches, so run it on an empty drive. It is **slow** (hours on large drives), causes **heavy USB writes**, and requires an explicit acknowledgement. On a fake drive it can **damage files already there**, so copy them off first. A clean pass is evidence of correct file-system-visible behavior, **not** a sector-level guarantee.
- Versions before 1.3.1 read each sample back immediately after writing it, so **none of their modes could detect a fake-capacity drive**. Re-test drives you checked with them.
- **Destructive Full Media validation** is **not available in this build**. The wizard surfaces it as "not available". If it is ever enabled later, it will require typing an exact confirmation phrase and will erase the entire drive.
- Drive Validator cannot **directly inspect NAND chips** through normal Windows file I/O. Safe modes operate at the file-system level. They can detect failing media, short reads and writes and I/O errors, and the full test can detect fake capacity — but a passing result is advisory evidence, **not** a 100% authenticity certificate.
- Drive Validator **refuses to run** against the Windows OS drive, system / boot / EFI / VTOYEFI / recovery partitions, BitLocker-encrypted volumes, and internal fixed disks. The existing USB Builder hard safety blocks still apply.
- A **failed drive should not be trusted for a ForgerEMS/Ventoy toolkit**. The wizard's results step explains the recommended next step (run Full Free-Space Validation, or consider replacing the drive).
- Drive Validator results are **advisory evidence for a technician**. They are not a warranty, certification, or replacement for vendor diagnostics. **Back up** important data before any heavy validation, and ForgerEMS is **not responsible** for failing media or any destructive action you explicitly confirm.
- Cached results are keyed by a composite identity (root path + best-effort volume serial + drive model + size + label) so a different drive that mounts on the same letter is **not** treated as already validated. Entries older than 30 days expire.

### How is Drive Validator different from Speed Benchmark?

**Speed Benchmark** measures throughput; some of its reads may be served from OS cache, so a fast number does not prove the drive can faithfully return what was written. **Drive Validator** writes unique deterministic signatures into bounded regions and verifies the *content* on read-back, looking for mismatches, aliasing, zero/0xFF fills, short reads/writes, and per-region speed collapse. A fast drive can still fail validation. A slow drive can still be valid but may not be ideal for a technician toolkit.

---

## What is ForgerEMS in one sentence?

A Windows technician utility suite for **USB toolkit building**, **USB Intelligence / port mapping**, **drive validation**, **local device snapshots (battery health and system specs)**, **Driver Hub**, and **Toolkit Manager**.

---

## Does ForgerEMS guarantee repair, data recovery, malware removal, hardware diagnosis, or compatibility?

**No.** ForgerEMS is **technician-assist software**, not a replacement for professional judgement. ForgerEMS builds do not promise guaranteed repair, guaranteed data recovery, guaranteed malware removal, guaranteed hardware diagnosis, guaranteed driver/component compatibility, guaranteed pricing or marketplace accuracy, or guaranteed legal/regulatory compliance. System Intelligence and Hardware X-Ray may report **Unknown**, **NotExposed**, or **Inferred** when firmware, drivers, permissions, or sensor providers do not expose data — these are coverage limits, not failures. Confirm critical decisions with additional testing and treat third-party tools, OS images, and vendor utilities under their own licenses and terms.

---

## Are support bundles uploaded automatically?

**No.** Support bundles are user-controlled. ForgerEMS attempts to redact local usernames, private paths, API keys, tokens, bearer values, and product keys from logs, diagnostics, and exported bundles, but you should still **review every bundle before sharing it**. The app does not automatically upload bundles, sensor data, scan reports, or USB inventories anywhere.

---

## Can I run ForgerEMS on Linux through Wine?

**Experimentally, yes — not production-certified.** ForgerEMS detects Wine on startup, forces WPF
into `SoftwareOnly` render mode, and shows a yellow compatibility banner
at the top of the window. Catalog browsing, profiles, and the Drive Validator
wizard (read-only) still work. USB drive write actions — Setup
USB, Update USB, Rename USB, Install/Update Ventoy, Toolkit Update, and
Full Managed Download — are disabled under Wine in this prerelease. Use
native Windows for any USB writing step. See
[docs/LINUX-WINE-COMPATIBILITY.md](LINUX-WINE-COMPATIBILITY.md) for the
full guide, tested distros, launch flags, and how to collect logs for a
bug report.

---

## Which Windows versions are supported?

ForgerEMS v1.3.1 requires **Windows 10 build 19041 (20H1) or later**, x64. On Windows 10, run a **supported servicing release** — after end of support, that means an LTSC/ESU-serviced build; the app cannot make an unserviced Windows 10 edition supported. **Windows 11** (all currently serviced releases) is the recommended platform. Other OSes (Wine, VMs without pass-through hardware) are experimental and not production-certified.

## What does Windows maintenance / Driver Hub actually do?

It is **read-only**. The Windows maintenance scan reports service states, pending-reboot indicators, applicable update *offers* reported by Windows Update (group policy permitting), policy values, and — where inventoried — read-only Driver Store package classifications. ForgerEMS does **not** install, remove, roll back, or repair drivers, and does not change Windows Update settings. "Open Windows Update" links launch the native Windows settings page only when you click them. Driver Store entries marked for possible superseding or rollback are **diagnostic hints only** — always protected, never actionable from ForgerEMS.

## Will ForgerEMS install or update drivers for me?

**No.** Driver Hub provides official vendor page shortcuts and informational guidance only. Driver installation, removal, and rollback are outside the app's actions and are the technician's responsibility using vendor tools.
