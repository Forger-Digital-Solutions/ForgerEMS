# ForgerEMS 1.3.0: final release report

Updated 2026-12-24. **ForgerEMS `v1.3.0-preview.1` is published, and the website
is deployed and verified.** It is a preview, not a stable release. A stable
1.3.1 candidate is built and tested but **not published**; see
[1.3.1 stable candidate](#131-stable-candidate).

## Where things stand

| Area | State |
| --- | --- |
| Pull request, CI and merge into `main` | **Completed** |
| Windows package, tested on a GitHub Windows runner | **Completed** |
| Linux packages, tested on four distributions | **Completed** |
| Website deployed and checked live | **Completed** |
| Stable release 1.3.1 | **Not published**: needs your hardware checks and your authorization |
| Preview release published, public files verified | **Completed** |
| Physical USB drives, a Windows 10 or 11 desktop | **Unverified** |

## Repository

| | |
| --- | --- |
| Source branch | `claude/charming-heisenberg-pvt4dl`, merged head `3540397` |
| Pull request | [#6](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/6), merged |
| Merge commit | `e401e75`, same file tree as the tested head |
| Release tag | [`v1.3.0-preview.1`](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/tag/v1.3.0-preview.1) at `e401e75`, published 17:36 UTC by the owner |

## Version

**1.3.0.** A minor version: it adds Linux and rebuilds the interface. It cannot be
1.2.4, because that number is already published as a preview and the in-app
updater only offers a higher one.

### Why a preview and not a stable release

`release.yml` needs an Authenticode certificate and none is configured: the last
tag run, for `v1.2.4-preview.1`, failed at that step with an empty thumbprint.
`docs/UPDATE_SYSTEM.md` says unsigned candidates must never be published as
releases, although both earlier previews were published unsigned.

| Option | What it takes |
| --- | --- |
| **Publish a public preview (chosen)** | Done. Unsigned, like the earlier previews. |
| Publish a signed stable release | A certificate in the `production-release` environment, then `release.yml`, signed gate receipts and `promote-release.yml`. |
| Publish unsigned as stable | Overriding your own release rule. Not recommended. |

## Windows

Verified on a GitHub-hosted Windows Server runner, not a Windows 10 or 11 desktop.

| Check | Result |
| --- | --- |
| Build and unit tests (.NET 10) | Pass: 1785 of 1785 |
| Installer and portable ZIP, checksums | Pass |
| Silent install, self-test of installed and portable app | Pass |
| Every page opened and photographed, terms accepted, smallest window | Pass |
| Screen-reader access to each page, keyboard order | Pass |
| Install over the published 1.2.4 preview | Pass: one installed entry, reports folder kept |
| Uninstall, user data kept | Pass |
| Release files | Downloaded without signing in; match GitHub's digests and `CHECKSUMS.sha256` |
| Downloads | [ForgerEMS-Setup-v1.3.0.exe](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/download/v1.3.0-preview.1/ForgerEMS-Setup-v1.3.0.exe), [ForgerEMS-v1.3.0.zip](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/download/v1.3.0-preview.1/ForgerEMS-v1.3.0.zip) |

## Linux

| Check | Result |
| --- | --- |
| Unit tests | Pass: 54 of 54 |
| `.deb`: install, run, remove | Pass on Ubuntu 24.04, Ubuntu 22.04, Debian 12 |
| AppImage (with FUSE) and `.tar.gz`: install, run, remove | Pass on Ubuntu 24.04 |
| `.tar.gz` on Fedora 45 | Pass after `sudo dnf install openssl3-libs`; without it the app says so |
| Packages from the release | All three pass their self-test on Ubuntu and report 1.3.0 |
| Downloads | [ForgerEMS-v1.3.0-x86_64.AppImage](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/download/v1.3.0-preview.1/ForgerEMS-v1.3.0-x86_64.AppImage), [forgerems_1.3.0_amd64.deb](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/download/v1.3.0-preview.1/forgerems_1.3.0_amd64.deb), [ForgerEMS-v1.3.0-linux-x64.tar.gz](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/download/v1.3.0-preview.1/ForgerEMS-v1.3.0-linux-x64.tar.gz) |

## Website and production deployment

| | |
| --- | --- |
| Pull request | [#18](https://github.com/Forger-Digital-Solutions/forger-digital-solutions.github.io/pull/18), merged as `8eeac32` |
| Deploy run | [51640831021](https://github.com/Forger-Digital-Solutions/forger-digital-solutions.github.io/actions/runs/51640831021): security gate, tests, browser certification and publish all passed |
| Deployment | GitHub Pages `8827307191`, 18:19 UTC |
| Live page | [forgerdigitalsolutions.com/forgerems/](https://forgerdigitalsolutions.com/forgerems/) |

### Checked on the live site

| Check | Result |
| --- | --- |
| Version and labelling | `v1.3.0-preview.1`, "Public preview", "Unsigned binaries". No page calls ForgerEMS stable |
| Download buttons | Seven controls for five files, clicked in Chromium at desktop and phone width: each starts the right file |
| Files behind those buttons | Downloaded; all five match the hashes on the page and the release's checksum files |
| Copy SHA-256 | Copies the full hash |
| Install instructions, Linux | Followed as written on Ubuntu 24.04: `.deb`, `./install.sh` and AppImage all work |
| Requirements | Windows build 19041, x64 and administrator approval match the installer |
| Layout | Product page inspected at 1440 and 390 px |
| All 69 pages, before and after | All return 200. No new console errors, overflow or broken images |
| Links | 186 internal targets and 15 GitHub links on the release pages respond |
| The repository's `verify-production.cjs` | All pass |
| Previous release | 1.2.4 is still listed, and both its files download with matching hashes |

Not checked from here: the footer's GitHub organisation link and the visitor
counter, both blocked by this session's network. Present before the change: three
arcade pages without exactly one main heading.

## Defects found in this phase, all fixed

1. **Screen readers could not reach anything on any Windows page.** This is also
   true of the published 1.2.4 preview.
2. Status colours were tied to the thread that created them.
3. The Linux app crashed on Fedora 45, which ships only OpenSSL 4.
4. The apps were built on .NET 8, which stopped receiving security fixes on
   10 November 2026. They now use .NET 10.
5. The website could not deploy: advisories published after its last deploy fail
   its security gate.
6. Two misses in the version bump, caught by CI.
7. A website browser test expected the 1.2.4 hash, so recording the new release
   failed it. It now reads the release data and checks every file.
8. The rollback first written here would not have worked: a plain revert also
   removes the dependency fix, and the deploy gate then blocks it.
9. The signed-release pipeline built and published no Linux files. Fixed on the
   branch, with a test that failed first; **not yet merged**.

## Security

- No known vulnerable NuGet packages in either solution.
- Website, arcade and worker audits pass at the "high" level; the worker has one
  moderate advisory.
- Binaries are unsigned. Downloads can be checked against published SHA-256 files.
- Detail: [security review](docs/engineering/SECURITY_REVIEW.md).

## Known limitations and remaining defects

- No physical USB drive has been used on either system.
- Not tried on a consumer Windows desktop: SmartScreen, the administrator prompt,
  Ventoy installation.
- No screen-reader program has been run. What was verified is that the controls
  are exposed to one.
- Linux has no Ventoy installation, port mapping, support bundle or Dr. Forge.
- 71 Windows commands have no button, as before. The USB port map is raw text.
- `tools/Validate-ForgerEMSRelease.ps1` reports one failure for a `"0.0.0"`
  fallback that is also on `main`.
- The Linux terms differ from Windows in the product description; have them reviewed.
- The downloads page says "unsigned" twice for 1.3.0.

## Release reference

| | |
| --- | --- |
| Version | 1.3.0 |
| Release date | 2026-12-24 |
| `ForgerEMS-Setup-v1.3.0.exe` | `16816104460D70E0445D762C4F8E0748636CB7330C19F317CF572C0E84D3684E` |
| `ForgerEMS-v1.3.0.zip` | `7EC7F6DA308AF18E10365B24DE282547C49B6E51CFA57C940A82A92284AC3D55` |
| `ForgerEMS-v1.3.0-x86_64.AppImage` | `07E8AC6819D73A5BC3D4AAB4154AAD7083E8A530505B8983CAD8387400B4163E` |
| `forgerems_1.3.0_amd64.deb` | `997D83FAADC5BB9EB836BB3A5D6EC14E673628E226FC86483611FF43E8895AEE` |
| `ForgerEMS-v1.3.0-linux-x64.tar.gz` | `AC4AB9D86835245851157A54034C1F5B85B59643BFD02111DC6D01899AA4182E` |
| Previous release, kept | `v1.2.4-preview.1`, commit `fc54150` |
| Its installer | `F7C3541860015A533D437CE80B8D0D8B70DD78F0DE9CF47091353C1175B8A9BB` |
| Its ZIP | `61A000203FD3E866C10221856322AD318A38562B5CE9E122626205997373B137` |
| `main` before merge | `5a71a4b` |
| Website before this release | `dc24dc5` (GitHub Pages deployment `8736439599`) |
| Website now | `8eeac32` (GitHub Pages deployment `8827307191`) |

### Rollback

Nothing overwrites an earlier release or file.

1. Website: run these on an up-to-date `main` of the website repository. They
   restore the previous pages and keep the two dependency files.

   ```bash
   git revert -m 1 --no-commit 8eeac32
   git checkout 8eeac32 -- package.json package-lock.json
   git commit -m "revert: restore the previous ForgerEMS page"
   git push origin main
   ```

   Tried on a throwaway copy: it builds, validates with no broken links, passes
   all 1100 tests, shows 1.2.4 again and passes the dependency audit. In the
   browser suite 161 tests passed, and two failed only as they do in this
   container on the current site too.
2. Release: in GitHub, turn the new release back into a draft. The updater then
   stops offering it.
3. Users who already installed 1.3.0: uninstall, then install the 1.2.4 preview.
   Installing the older version straight over the newer one has not been tested.

## 1.3.1 stable candidate

Added 2026-12-24, after the preview was published and the website deployed.
**1.3.1 is built and tested but not published.** Pull request
[#7](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/7); policy,
signing options and publishing steps are in
[docs/production/STABLE_RELEASE.md](docs/production/STABLE_RELEASE.md).

### Defects found, all fixed on the branch

1. **The drive validator could not detect a fake-capacity drive, in any mode or
   any published version.** Each sample was read back before a later write could
   overwrite it. Shown by a failing test, then on a virtual 2 GB drive with 96 MB
   real capacity, which the fixed full test fails.
2. A preview called itself `1.3.0`, so a stable 1.3.0 would never have reached it.
3. The published preview's `release.json` omits the preview label, so 1.2.4 users
   who allow previews are told about it and offered no files. New releases cannot
   repeat this; the published one is unchanged.
4. The Windows 11 keyboard check passed against Windows' own first-sign-in screen.
5. A release could have gone out without Linux files.
6. The website says the app can tell whether a drive is as big as it claims.
   Corrected in website pull request
   [#19](https://github.com/Forger-Digital-Solutions/forger-digital-solutions.github.io/pull/19),
   merged as `1618a0a`. The data-loss warning followed in
   [#20](https://github.com/Forger-Digital-Solutions/forger-digital-solutions.github.io/pull/20),
   merged as `88cc983` and checked on the live site.

A second audit of drive detection and everything that writes to a drive found
seven more, also fixed:

7. A drive that filled up during the full test was reported as "do not trust this
   drive". It now reports a partial test.
8. Only `C:` was protected. Windows installed on another letter could be offered
   as a target.
9. On Linux, the stick a live system had booted from was listed.
10. **Setup USB deleted `README.txt` from the drive, whoever wrote it.** Shown by a
    failing CI run on a virtual disk before the fix.
11. It also renamed any `Docs` folder to `_docs`, and could delete hidden files
    along with an old folder.
12. It overwrote `Drivers\README.txt` and each driver category's `README.txt`.
13. The app's installer download refuses an unsigned installer with a bare trust
    error. It still refuses, and now says what to do.

### Data-safety audit of everything that writes, moves or deletes

Added after the findings above. All fixed on the branch.

14. **The most serious one.** After Setup USB and after Update Toolkit the app
    moved every file in the drive's `_logs` and `_reports` folders, deleted all
    but the newest 12, and deleted a file outright if one of the same name had
    been moved before.
15. It overwrote `README.html` and other pages whoever had written them.
16. Uninstalling deleted the `docs`, `backend`, `manifests` and `providers`
    folders with everything in them, and so did installing over a folder.
17. A link or junction on the drive was followed, by the drive check and by both
    toolkit scripts.
18. A drive letter reused by another stick was acted on without a second look.
19. Pulling the stick mid-check read as "do not trust this drive".
20. Run from the command line with `-DriveLetter`, or from inside an unzipped
    release, both scripts could write to `C:\`.

**Items 10 to 12, 14 and 15 are in all three published previews**,
`v1.3.0-preview.1`, `v1.2.4-preview.1` and `v1.2.3-preview.1`. The website says
so on every page that offers them;
[docs/DATA_SAFETY.md](docs/DATA_SAFETY.md) has the recovery steps.

### Results with the code as of `9d498ca`

Commits after it change documents only. The pull request records the run on the
final commit.

| Check | Result |
| --- | --- |
| Windows unit tests | 1798 passed; the 2 drive-full tests run on a virtual disk and pass |
| Windows drive safety, virtual disks | Own files kept; `C:` and junctions refused by both scripts |
| Windows install, upgrade from 1.2.4 and 1.3.0-preview.1, uninstall, roll back | Passed on Server 2022, Server 2025 and Windows 11 on Arm; settings, reports and a user's file in the install folder kept |
| Linux unit tests | 111 passed; the 5 that need a prepared drive run in their own step |
| Linux virtual drives | Honest drive passes, fake 2 GB drive with 96 MB real fails, nearly full drive is not called bad |
| Linux install, upgrade, roll back | Ubuntu 24.04 and 22.04, Debian 12, Fedora 45; user files kept |

### Candidate files

Take them from the newest successful
[`stable-release` run](https://github.com/Forger-Digital-Solutions/ForgerEMS/actions/workflows/stable-release.yml?query=branch%3Aclaude%2Fcharming-heisenberg-pvt4dl),
artifact `forgerems-release-candidate`, and check them against its `CHECKSUMS`
files. **Do not use an earlier candidate:** runs before `9d498ca` have the
data-loss defects. Publishing rebuilds from `main`, so candidate hashes are not
the release's.

### Not verified

- A physical USB stick on either system.
- An x64 Windows 10 or 11 desktop. Windows 11 was tested on Arm, running the x64
  app by emulation.
- SmartScreen and the administrator prompt as a person sees them.
- A screen-reader program.

### Remaining safety risks

- **The published previews still have the defects** and can still be downloaded.
  The website warns; their GitHub notes need your hand (below). Only publishing
  1.3.1 or withdrawing them removes the risk.
- Uninstalling a preview without upgrading first still deletes the `docs`,
  `backend`, `manifests` and `providers` folders in its install folder, and
  upgrading to 1.3.1 replaces them. Keep your own files out of the program folder.
- Two identical sticks with the same label and size are now distinguished by
  filesystem volume serial number (Windows `GetVolumeInformationW` /
  `Win32_LogicalDisk.VolumeSerialNumber`) and filesystem UUID + device serial
  (Linux `lsblk`). If a volume reports no serial/UUID at all, verification falls
  back to label and size.
- Link/junction refusal now also covers `_downloads`, `_archive`, root-level
  files, `Get-ForgerEMSToolkitHealth.ps1` (`_reports`), `UsbRootPolisher`,
  `UsbHtmlDocumentationGenerator`, `UsbFileBenchmarkEngine`, and dangling
  symlinks in `DriverHubUsbShortcutService`.
- `Get-ForgerEMSToolkitHealth.ps1` now protects both `C:\` and `$env:SystemDrive`.
- A download replaces a same-named file at its path, keeping up to five earlier
  copies in `_archive` (the v1.4.0 Full Rebuild stack adds `_forgerems/kept-files`
  and `owned-files.json` ledger tracking).
- Installing Ventoy erases the drive chosen in Ventoy's own window.
- A USB drive holding another operating system is not recognised as such;
  ForgerEMS only adds files to it.

### Additional hardening pass (Antigravity + Neon, 2026-12-25)

Built directly on top of commit `828dd2d` without discarding prior work:

- Added stable volume serial (Windows) and UUID/serial (Linux) verification to
  `UsbTargetSafety.GetChangedDriveReason`, `UsbDetectionService`, `MainViewModel`,
  `LsblkParser`, and Linux `DrivesPage`.
- Closed remaining symlink/junction traversal gaps across `Setup_Toolkit.ps1`,
  `Update-ForgerEMS.ps1`, `Get-ForgerEMSToolkitHealth.ps1`, `UsbRootPolisher`,
  `UsbHtmlDocumentationGenerator`, `ToolkitPaths`, `DriveValidationTargetSafety`,
  `UsbFileBenchmarkEngine`, and `DriverHubUsbShortcutService`.
- Required ForgerEMS's generated HTML title marker before removing
  `_docs/forgerems-usb-dashboard.html`.
- Expanded Linux live-session/system mount protection (`/efi`, `/isodevice`,
  `/rofs`, `/live/image`, `/etc`, `/opt`, `/root`, `/srv`, and sub-mounts) and
  added unlocked LUKS (`crypt`) removable-volume support.
- Fixed the `"0.0.0"` fallback false-failure in `tools/Validate-ForgerEMSRelease.ps1`
  and the file encoding warning in `ForgerEmsEnvironmentConfiguration.cs`.
- Added cross-platform category parity tests, Linux ViewModel unit tests, and
  expanded Windows/Linux symlink and drive-swap regression tests.
- Produced the reusable Sponsorship & Grant Evidence Pack at
  [docs/grants/FORGEREMS_SPONSORSHIP_AND_GRANT_EVIDENCE_PACK.md](docs/grants/FORGEREMS_SPONSORSHIP_AND_GRANT_EVIDENCE_PACK.md).
- Continuation hardening pass (`antigravity/v1.3.1-safety-continuation`, recorded in
  [docs/reports/CONTINUATION_REPORT_2026-12-25.md](docs/reports/CONTINUATION_REPORT_2026-12-25.md)):
  closed the Windows PowerShell 5.1 `Test-Path` bypass for dangling symlinks / broken NTFS junctions
  across `Setup_Toolkit.ps1`, `Update-ForgerEMS.ps1`, and `Get-ForgerEMSToolkitHealth.ps1` (with
  real NTFS VHD regression coverage in `tools/ci/Test-SmallVolume.ps1`), normalized POSIX `..` path
  traversal and added missing Unix system/live-boot roots in `UsbTargetSafety.IsProtectedUnixMountPoint`,
  and hardened Linux `LsblkParser` to mark `iso9660`/`squashfs` volumes read-only and filter blank
  `lsblk` mountpoint strings.

### Recommendation

**Do not publish 1.3.1 yet.** Publish it once you have done the three things only
you can do: try a real USB stick on Windows and Linux, try an x64 Windows desktop,
and accept releasing it unsigned.

### One thing to do on the published previews

Releases cannot be edited from this session. Please add this to the notes of
`v1.3.0-preview.1`, `v1.2.4-preview.1` and `v1.2.3-preview.1`:

> **Data-loss warning.** Setup USB and Update Toolkit can delete or overwrite
> files on your USB drive. Setup USB may delete `README.txt`, rename your `Docs`
> folder and overwrite files under `Drivers`. Both may overwrite `README.html`,
> move the files in `_logs` and `_reports` and delete all but the newest 12.
> Back up the drive first, and do not use either on a drive that holds important
> files. The drive validator also cannot detect a fake-capacity drive. Affects
> v1.3.0-preview.1, v1.2.4-preview.1 and v1.2.3-preview.1.

## Remaining steps

1. Run the [physical USB test](docs/production/PHYSICAL_USB_TEST.md). No computer
   with a USB port was available to the build session.
2. Merge pull request #7 into `main` (needs approval; publishes nothing).
3. Accept an unsigned stable release, then publish 1.3.1 as described in
   [STABLE_RELEASE.md](docs/production/STABLE_RELEASE.md) (needs authorization).

### Rolling back 1.3.1

Nothing overwrites an earlier release or file.

- **Release:** turn the 1.3.1 release back into a draft in GitHub. The updater
  stops offering it, and `v1.3.0-preview.1` is still there.
- **Installed copies on Windows:** uninstall, then install the preview. CI does
  this on each Windows runner and checks that settings and reports survive.
  Installing the older version straight over the newer one is not tested.
- **Installed copies on Linux:** remove the package or run `uninstall.sh`, then
  install the preview. Tested the same way.
- **Website, the 1.3.1 sync:** `git revert` that commit.
- **Website warnings (`88cc983`, then `1618a0a`):** `git revert -m 1`, newest
  first. Do not do this while a preview without the fix is offered: it removes
  the warning.

The `release` workflow started by the new tag failed while provisioning the
signing identity, as expected without a certificate. It changed nothing in the
release.
