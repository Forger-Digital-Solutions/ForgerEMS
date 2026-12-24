# ForgerEMS 1.3.0: final release report

Prepared 2026-12-24. **Nothing has been merged, tagged, published or deployed.**
Everything up to those steps is done and waiting for the owner's approval.

## Where things stand

| Area | State |
| --- | --- |
| Draft pull request and CI | **Completed** |
| Windows package, tested on a GitHub Windows runner | **Completed** |
| Linux packages, tested on four distributions | **Completed** |
| Website page and download data | **Completed**, not deployed |
| Stable release | **Blocked**: no code-signing certificate |
| Merge, release, deployment | **Waiting for approval** |
| Physical USB drives, a Windows 10/11 desktop, the website after deployment | **Unverified** |

## Repository

| | |
| --- | --- |
| Source branch | `claude/charming-heisenberg-pvt4dl`, code commit `fd1f258` |
| Pull request | [#6](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/6), draft |
| Merge commit | None yet |
| Release tag | None yet. Proposed: `v1.3.0-preview.1` |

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
| **Publish a public preview (recommended)** | Approval. Unsigned, like the earlier previews. |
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
| Download link | Created by publication; does not exist yet |

## Linux

| Check | Result |
| --- | --- |
| Unit tests | Pass: 54 of 54 |
| `.deb`: install, run, remove | Pass on Ubuntu 24.04, Ubuntu 22.04, Debian 12 |
| AppImage (with FUSE) and `.tar.gz`: install, run, remove | Pass on Ubuntu 24.04 |
| `.tar.gz` on Fedora 45 | Pass after `sudo dnf install openssl3-libs`; without it the app says so |
| Download links | Created by publication; do not exist yet |

## Website

| | |
| --- | --- |
| Pull request | [#18](https://github.com/Forger-Digital-Solutions/forger-digital-solutions.github.io/pull/18), draft |
| Changed | ForgerEMS page rebuilt; release facts across the site read from one file; sync script; dependency fix |
| Checks | On GitHub: security gate, unit tests, production build and browser certification pass. Locally: 1100 of 1100 tests |
| Browser checks (Chromium, 360 to 1920 px) | No overflow, console errors or serious accessibility findings; all images load |
| Downloads | The current preview's two files were downloaded and match the site's SHA-256. The new files do not exist yet. |
| Deployment | Not deployed |
| Live URL | `https://forgerdigitalsolutions.com/forgerems/`: checked before deployment. It serves `v1.2.4-preview.1`, and its two download links and hashes match the published files |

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

## Release reference

| | |
| --- | --- |
| Version | 1.3.0 |
| Release date | Set on publication |
| Checksums | Produced by the release run: `CHECKSUMS.sha256`, `CHECKSUMS-linux.sha256` |
| Previous release, kept | `v1.2.4-preview.1`, commit `fc54150` |
| Its installer | `F7C3541860015A533D437CE80B8D0D8B70DD78F0DE9CF47091353C1175B8A9BB` |
| Its ZIP | `61A000203FD3E866C10221856322AD318A38562B5CE9E122626205997373B137` |
| `main` before merge | `5a71a4b` |
| Website in production | `dc24dc5` (GitHub Pages deployment `8736439599`) |

### Rollback

Nothing overwrites an earlier release or file.

1. Website: revert the merge commit on `main`; `deploy.yml` redeploys the previous page.
2. Release: turn the new release back into a draft. The updater then stops offering it.
3. Users who already installed 1.3.0: uninstall, then install the 1.2.4 preview.
   Installing the older version straight over the newer one has not been tested.

## Approval needed, in order

1. **Merge** ForgerEMS pull request #6 into `main`.
2. **Run** the `preview-release` workflow with tag `v1.3.0-preview.1`. It builds,
   tests and creates a draft release.
3. **Publish** that draft after reviewing it.
4. The website branch then records the release
   (`node scripts/sync-forgerems-release.mjs v1.3.0-preview.1`).
5. **Merge** website pull request #18, which deploys it.
6. Check the live page and both download buttons.
