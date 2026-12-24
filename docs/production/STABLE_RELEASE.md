# Stable release: what is still needed

Written 2026-12-24. `v1.3.0-preview.1` is published and labelled a preview.
**ForgerEMS has never had a stable release**, and none can be produced yet.

## Unsigned distribution, as it stands

- The Windows installer, the portable ZIP and `ForgerEMS.exe` inside it carry no
  Authenticode signature. Windows shows an unknown publisher and SmartScreen may
  warn. The Linux packages have no signature either.
- `CHECKSUMS.sha256` and `CHECKSUMS-linux.sha256` show that a download is intact.
  They do not prove who built it.
- This is stated in the release notes, on the release page, on the website and in
  the README.

## Blockers

| # | Requirement | State |
| --- | --- | --- |
| 1 | A code-signing identity | None. Needs a purchase and identity validation by you. |
| 2 | A pipeline that can use it | `release.yml` expects an exportable PFX (`FORGEREMS_SIGNING_PFX_BASE64`). Publicly trusted keys issued since June 2023 must be held in hardware or a cloud HSM, so a newly bought certificate cannot be loaded that way. |
| 3 | Certificate name `Forger Digital Solutions` | The certification script requires exactly this name, so a certificate in a personal name fails. It needs an organisation registered under that name. |
| 4 | Signed gate receipts | Build, signing, lifecycle and security receipts for the exact signed bytes, each signed by a pinned identity (`FORGEREMS_RECEIPT_SIGNER_THUMBPRINT`). None has been produced for any version. Lifecycle needs a licensed Windows 10 or 11 machine or VM. |
| 5 | Physical checks | Drive checks on real USB hardware, Windows and Linux. None reported. |
| 6 | Version number | See below. |

CI covers build, tests, install, upgrade from 1.2.4, uninstall and a self-test on
Windows Server. That is good evidence, but it is not a signed receipt and not a
consumer desktop.

### Version number

The preview already calls itself `1.3.0`, so the in-app updater would **not**
offer a stable release also numbered `1.3.0` to preview users. Either:

- release stable as **1.3.1** (recommended): preview users are offered it; or
- keep 1.3.0 and tell preview users to download and install it themselves.

## Signing options

Checked 2026-12-24. Confirm prices and eligibility with the provider before
buying. Nothing has been purchased.

| Option | Cost | Effect on this repository |
| --- | --- | --- |
| [Azure Artifact Signing](https://learn.microsoft.com/en-us/azure/artifact-signing/overview) | About $10 a month | Keys held by Azure, works from GitHub Actions. Certificates [renew daily and last 72 hours](https://learn.microsoft.com/en-us/azure/trusted-signing/concept-trusted-signing-cert-management), so thumbprint pinning in the two workflows and the certification script must become identity pinning. Eligibility depends on country and organisation. |
| OV certificate from a CA, with its cloud signing service | [About $300 to $500 a year](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options) | Thumbprint pinning keeps working. `release.yml` needs the provider's signing step. [Certificates last at most 460 days](https://cabforum.org/working-groups/code-signing/requirements/). |
| Microsoft Store, as an MSIX package | Signing is free | A different package and channel. ForgerEMS needs administrator rights and drive access, which have not been tried in MSIX. Submitting the current EXE installer would still need your own certificate. |

Free programmes for open-source projects do not apply: the licence is proprietary.

**Recommendation:** check whether your business qualifies for Azure Artifact
Signing. If it does, it is the cheapest route, and the pinning change is ordinary
engineering work.

## Ready now

- The preview path (build, test, draft, publish, website) has run end to end.
- `release.yml` builds the Linux packages and `promote-release.yml` attaches
  them, so a stable release keeps the Linux downloads.
- The website records a stable tag and labels it "Stable release" (tried with a
  made-up `v1.3.1`; all 1100 site tests passed).

## Still to change when a signed build exists

- `release.yml`: the signing step for the chosen provider.
- Website `scripts/sync-forgerems-release.mjs`: it always records "Unsigned
  binaries". It should read the signed state of the release.
- Website `src/pages/forged.astro`: one sentence says "unsigned preview binaries".

## Order of work

1. Choose a signing provider and complete identity validation (you).
2. Adapt the pipeline to it; produce a signed candidate.
3. Run the lifecycle checks on a licensed Windows machine and sign the receipts.
4. Try both platforms with real USB drives.
5. Set the version, tag, run `release.yml`, then `promote-release.yml`.
6. Record the release on the website.
