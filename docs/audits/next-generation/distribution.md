# Signing and distribution

## Options

- **Azure Artifact Signing** — [identity setup](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart), [pricing](https://azure.microsoft.com/en-us/pricing/details/artifact-signing/), [signing integration](https://learn.microsoft.com/en-us/azure/artifact-signing/how-to-signing-integrations). Public-trust eligibility depends on identity, geography and subscription validation (Organization validation requires 3+ years verifiable business history in supported regions; Individual validation is available in the US and Canada). Basic tier is paid (~$9.99/month). No FDS Azure credit entitlement was activated automatically; check existing Microsoft for Startups / Azure subscription eligibility before spending. Automated signing support is implemented in [`tools/release/Sign-WindowsArtifacts.ps1`](../../../tools/release/Sign-WindowsArtifacts.ps1) using least-privilege OIDC workload identity, SHA-256, RFC 3161 timestamping with TSA fallback, and mandatory post-sign verification. See [`docs/production/SIGNING_AND_KEY_MANAGEMENT.md`](../../production/SIGNING_AND_KEY_MANAGEMENT.md).
- **Commercial Authenticode certificate** — viable for proprietary EXE distribution with provider identity checks and FIPS 140-2 Level 3 HSM / Azure Key Vault Premium key custody. Supported via `Sign-WindowsArtifacts.ps1 -Provider CertificateStore` and `tools/sign-release-artifact.ps1`. No purchase made.
- **Microsoft Store MSIX** — [packaging guidance](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/publish-first-app) and [capabilities](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/app-capability-declarations). Microsoft waived developer onboarding fees ($0 for individual and company Partner Center registration; identity verification still required) and re-signs certified Store MSIX packages, which does **not** sign standalone GitHub EXEs.
- **Open-source sponsorship** — [SignPath Foundation terms](https://signpath.org/terms) require OSI open-source licensing. FDS proprietary licensing does not qualify. No license change recommended.
- **GitHub attestations** — [artifact attestations](https://docs.github.com/en/actions/concepts/security/artifact-attestations) provide CI build provenance tied to exact repository, workflow, and commit SHA. They do not provide Windows Authenticode publisher trust.

## Disposable Windows MSIX Feasibility Testing (Phase V)

Automated disposable-runner feasibility testing is implemented in [`tools/ci/Test-MsixFeasibility.ps1`](../../../tools/ci/Test-MsixFeasibility.ps1) and [`.github/workflows/msix-feasibility.yml`](../../../.github/workflows/msix-feasibility.yml). It executes exclusively on a disposable GitHub-hosted Windows Server 2025 runner using a 1-day ephemeral self-signed test certificate (deleted in `finally`; never installed on the owner's workstation, never submitted to Microsoft Store, $0 spend).

### Empirical Results (Self-Contained `.NET 10` `win-x64` + Bundled PowerShell Backend)
- **Packaging (`MakeAppx`):** Self-contained `win-x64` WPF publish + staged PowerShell backend + manifests packs cleanly (`ForgerEMS-Internal-v1.4.0.msix`, ~79 MB) alongside an in-place upgrade test package (`v1.4.0.1`).
- **Installation & Startup:** `Add-AppxPackage` installs cleanly (`PFN=ForgerDigitalSolutions.ForgerEMS.InternalExp_*`) and launches inside the true packaged identity/VFS context via `uap5:AppExecutionAlias` (`--self-test` exit `0`).
- **Runtime & Bundled PowerShell Backend:** Self-contained .NET 10 runtime resolves cleanly without external Store framework packages; `published-self-test.txt` confirms `PowerShellSucceeded: True`, `RequiredSystemIntelligenceScriptExists: True`, and `RequiredToolkitManagerScriptExists: True`.
- **Read-Only USB Discovery & Safe Diagnostics:** Packaged `backend\Invoke-ForgerEMSUsbDisk.ps1 -List` and `backend\SystemIntelligence\Invoke-ForgerEMSSystemScan.ps1` execute cleanly from the MSIX install location.
- **Settings Virtualization & Upgrade Persistence:** MSIX virtualizes `%LOCALAPPDATA%\ForgerEMS` writes into `%LOCALAPPDATA%\Packages\<PFN>\LocalCache\Local\ForgerEMS`. Settings persist cleanly across in-place MSIX upgrade (`1.4.0.0` → `1.4.0.1`) and are isolated from standalone Inno Setup/portable data.
- **Uninstallation:** `Remove-AppxPackage` removes the package cleanly.

### Microsoft Store Feasibility Verdict
**CONDITIONALLY FEASIBLE for a standard-user/companion edition — NOT a drop-in replacement for the standalone elevated Windows EXE installer.**
1. `runFullTrust` executes with standard-user privileges, not Administrator privileges.
2. Administrator-elevated raw disk operations (**Option C2: Erase and rebuild entire USB**, Ventoy disk conversion, and privileged SMART IOCTLs) still require UAC elevation / an elevated helper and face strict Microsoft Store restricted-capability (`runFullTrust` / `allowElevation`) and Store policy `10.1` review for raw disk-erasing utilities.
3. MSIX AppData virtualization isolates MSIX settings/caches from existing standalone installations and removes virtualized data on uninstall.

## Decision

1. **Primary Windows distribution (v1.4.x):** Retain the standalone Inno Setup installer (`ForgerEMS-Setup-v1.4.0.exe`) and portable ZIP (`ForgerEMS-v1.4.0.zip`) as the authoritative full-capability technician packages.
2. **Production signing:** Engineering is complete (`Sign-WindowsArtifacts.ps1`, `sign_metadata.py`, `ProductionUpdateTrustEngine.cs`, `SIGNING_AND_KEY_MANAGEMENT.md`). Activation awaits owner identity validation, Azure/CA service selection, and the offline TUF root key ceremony. Until then, unsigned builds retain clear disclosures, SHA-256 checksums, and GitHub Artifact Attestations, with unattended unsigned installs strictly blocked.
3. **Optional future Store path:** Either submit a standard-user MSIX companion edition (or Store-hosted Win32 EXE listing once Authenticode signing is active) after Partner Center identity verification and policy review. No Store submission or spend has occurred.
