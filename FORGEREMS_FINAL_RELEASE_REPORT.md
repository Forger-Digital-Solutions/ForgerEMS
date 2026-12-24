# ForgerEMS 1.3.0: final release report

Updated 2026-12-24. **ForgerEMS `v1.3.0-preview.1` is published, and the website
is deployed and verified.** It is a preview, not a stable release.

## Where things stand

| Area | State |
| --- | --- |
| Pull request, CI and merge into `main` | **Completed** |
| Windows package, tested on a GitHub Windows runner | **Completed** |
| Linux packages, tested on four distributions | **Completed** |
| Website deployed and checked live | **Completed** |
| Stable release | **Blocked**: no code-signing certificate |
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

## Remaining steps

1. Try 1.3.0 on a Windows 10 or 11 PC with a spare USB stick. No test results
   have been reported.
2. Merge the branch's report, stable-release note and pipeline fix into `main`
   (needs a pull request).
3. Stable release: see [what is still needed](docs/production/STABLE_RELEASE.md).
   The main decisions are buying code signing and the version number: preview
   users would not be offered a stable release also numbered 1.3.0.

The `release` workflow started by the new tag failed while provisioning the
signing identity, as expected without a certificate. It changed nothing in the
release.
