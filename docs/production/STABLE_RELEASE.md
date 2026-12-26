# Stable release 1.3.1

[v1.3.1-preview.2](https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/tag/v1.3.1-preview.2) is the current unsigned public preview. Stable 1.3.1 requires completion of the remaining hardware and installer checks and the owner's explicit approval.

## Signing and support checks

The [SignPath Foundation conditions](https://signpath.org/terms) require an open-source license.
The repository uses a proprietary license. Do not assume eligibility or change that license.
[Microsoft Store signing](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)
covers certified Store MSIX packages. It does not sign the existing standalone EXE.
No signing sponsorship has been approved. Preserve Authenticode verification for in-app installer downloads.
For manual release verification, run the repository's published-file workflow and verify the GitHub
attestations against the release workflow, repository and exact source revision.

Run `.\tools\Get-CertificationInventory.ps1 -ObserveSeconds 120` before an owner-assisted idle reconnect.
Compare session tokens, drive letters and partition blocks. The inventory never authorizes writes.
A new session has a new key. Do not paste raw disk serials, drive labels or private logs into issues.
Record a separate result for each row of [the physical checklist](PHYSICAL_USB_TEST.md).
Use a disposable Windows desktop for interactive UAC and repair checks. Keep Windows security enabled.
Only test physical Linux USB, boot and full-capacity writes with dedicated authorized media.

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
| 3 | Windows: install, upgrade from 1.2.4 and 1.3.0-preview.1, uninstall, roll back, settings and reports kept | `windows-install-test.yml` on Server 2022, Server 2025, Windows 11 on Arm |
| 4 | Linux: install and start on the listed distributions | `linux.yml` |
| 5 | Drive features, including a fake-capacity drive and a nearly full one; the user's files never removed or overwritten | `tools/ci/test-virtual-usb.sh` (Linux), `tools/ci/Test-SmallVolume.ps1` (Windows), both on virtual drives; unit tests |
| 6 | **A real USB stick on Windows and on Linux** | You |
| 7 | **An x64 Windows 10 or 11 desktop** | You |
| 8 | **Unsigned stable accepted** | You |

CI results are recorded on the pull request. The ordinary package and Linux jobs
upload separate validation archives. To verify an integrated candidate, download
the forgerems-release-candidate artifact from the stable-release run. Verify the
individual files, including the manifest, checksums and download notes. Use the
build checkout commit (the merge commit for a pull request), not the PR head.
The workflow does this after downloading the artifact and again before drafting
a release. For a main build, use the following in Bash with the exact checkout SHA.

```bash
repo=Forger-Digital-Solutions/ForgerEMS
python3 tools/release/release_set.py verify candidate --tag v1.3.1 --commit "$commit"
for file in candidate/*; do
  gh attestation verify "$file" -R "$repo" \
    --signer-workflow "$repo/.github/workflows/stable-release.yml" \
    --source-digest "$commit" --source-ref refs/heads/main --deny-self-hosted-runners || exit 1
done
```

Checksums detect changed bytes. GitHub provenance binds those bytes to the
workflow and source. Windows publisher identification requires Authenticode.

## Your checks

Criteria 6 and 7 need your hands: follow
[PHYSICAL_USB_TEST.md](PHYSICAL_USB_TEST.md). It needs a spare USB stick, a
Windows 10 or 11 PC and, for the Linux rows, a Linux machine. Allow about an
hour, most of it the full test of the stick. Windows testing covered an isolated folder on physical USB. Full physical validation remains open.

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
