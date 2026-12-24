# Stable release 1.3.1

Written 2026-12-24. `v1.3.0-preview.1` is published and labelled a preview.
**ForgerEMS has never had a stable release.** 1.3.1 is prepared as the first and
is not published.

## Can it ship unsigned?

It can be done honestly. It is your decision, because it changes this
repository's rule that unsigned builds are never published as releases.

What unsigned costs users:

- Windows shows an unknown publisher, and SmartScreen may warn.
- Nothing in the file itself proves who made it.
- The app's installer download refuses an unsigned installer. Its ZIP download,
  checked by hash, still works.

What still protects them:

- SHA-256 checksums on the release, and again on the website, which is deployed
  from a separate repository.
- A [GitHub build attestation](https://github.com/actions/attest-build-provenance)
  for every file, free for public repositories. `gh attestation verify <file> -R
  Forger-Digital-Solutions/ForgerEMS` confirms this repository's workflow built
  it. It does not remove Windows warnings.
- The in-app updater checks the hash and `release.json`, and installs nothing by
  itself.
- Optional, in the repository settings: immutable releases, so published files
  cannot be replaced.

**Policy this branch proposes** (in effect once merged): an unsigned stable
release is allowed only when `stable-release.yml` built it from `main`, the
acceptance criteria below are met, you tick the acknowledgement, and the release
page and website say it is unsigned. It is never described as signed or
certified. `release.yml` and `promote-release.yml` remain the signed path.

## Signing without spending

Checked 2026-12-24 with web search. Confirm on the provider's pages before acting.

| Route | Cost | Fit |
| --- | --- | --- |
| [Microsoft Store](https://learn.microsoft.com/en-us/windows/apps/publish/faq/get-started-with-the-microsoft-store), as an MSIX package | Free: [registration is free for individuals](https://blogs.windows.com/windowsdeveloper/2025/09/10/free-developer-registration-for-individual-developers-on-microsoft-store/) and [companies](https://blogs.windows.com/windowsdeveloper/2026/05/07/publish-to-microsoft-store-as-a-company-now-with-free-registration-and-faster-onboarding/), and Microsoft signs MSIX packages | **The one free route found.** A second channel: it signs the Store package, not the GitHub downloads. Needs MSIX packaging, and administrator and drive access must be tried inside it. |
| [SignPath Foundation](https://signpath.org/terms) | Free | Not eligible: requires an open-source licence for every component. ForgerEMS is proprietary. |
| [Azure Artifact Signing](https://learn.microsoft.com/en-us/azure/artifact-signing/faq) | About $10 a month | [Free, trial and sponsored subscriptions are not supported](https://learn.microsoft.com/en-us/azure/artifact-signing/faq), so free Azure credit does not pay for it. Individuals only in the US and Canada. Reports differ on how much business history an organisation needs. |
| OV certificate from a CA | About $300 to $500 a year | Keys must stay in hardware or a cloud HSM. |

No sponsorship or credit programme that signs proprietary software for free was
found. Nothing was bought or applied for.

The signed pipeline still needs work when you choose a paid route: it expects an
exportable certificate file, and requires the certificate name
`Forger Digital Solutions`.

## Acceptance criteria

| # | Criterion | How it is met |
| --- | --- | --- |
| 1 | All checks on the release commit pass | CI |
| 2 | Every Windows and Linux file present, unchanged, correctly labelled | `tools/release/release_set.py`, run by every publishing path |
| 3 | Windows: install, upgrade from 1.2.4 and 1.3.0-preview.1, uninstall, settings and reports kept | `windows-install-test.yml` on Server 2022, Server 2025, Windows 11 on Arm |
| 4 | Linux: install and start on the listed distributions | `linux.yml` |
| 5 | Drive features, including a fake-capacity drive | `tools/ci/test-virtual-usb.sh` (virtual drives) |
| 6 | **A real USB stick on Windows and on Linux** | You |
| 7 | **An x64 Windows 10 or 11 desktop** | You |
| 8 | **Unsigned stable accepted** | You |

CI results are recorded on the pull request.

## Your checks (about 30 minutes)

Use a small USB stick with nothing on it you need: the full test writes all of
it and can take an hour on 64 GB. Download the candidate from the artifacts of
[this `stable-release` run](https://github.com/Forger-Digital-Solutions/ForgerEMS/actions/runs/51649760169)
(kept until late January 2027).

1. Windows 10 or 11 PC: run the installer over your current version. Confirm the
   top bar says 1.3.1 and your settings are still there.
2. Plug in the stick. Confirm it is listed and your system drive is not offered.
3. Run the speed check, then **Full Free-Space Validation** on a small stick.
4. USB Builder: build the toolkit layout, or install Ventoy if you use it.
5. Uninstall, and confirm the program is gone.
6. On a Linux machine: install the `.deb` or run the AppImage, and repeat 2 and 3.

## Publishing, once the criteria are met

1. Merge the pull request.
2. Actions, `stable-release`, run on `main` with both boxes ticked. It builds,
   tests and creates a **draft**.
3. Review and publish the draft. `verify-release` then checks the public files.
   The signed `release` workflow will also start and fail for lack of a
   certificate; it publishes nothing.
4. In the website repository:
   `node scripts/sync-forgerems-release.mjs v1.3.1`, then merge that change.

## Version numbers

The published preview calls itself `1.3.0`, so a stable 1.3.0 would not be
offered to its users. That is why stable is 1.3.1. Preview builds now carry their
label, so this cannot recur. Do not publish another preview numbered 1.3.0.
