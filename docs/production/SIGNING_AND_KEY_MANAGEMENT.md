# ForgerEMS Production Signing, Trusted Root & Key-Management Runbook

**Status:** Engineering complete; awaiting owner identity verification, external signing service enrollment, and offline root key ceremony.  
**Additional spending incurred during engineering:** \$0.  
**Production private keys generated or held by automation:** **NONE.**

---

## 1. Architecture Overview (Defense in Depth)

ForgerEMS v1.4.x separates **platform binary trust**, **signed update metadata**, and **CI build provenance** into three independent verification layers:

| Layer | Mechanism | Tooling in Repository | Enforced By |
| --- | --- | --- | --- |
| **1. Windows Binary Trust (Authenticode)** | SHA-256 PE/Installer/MSIX signature + RFC 3161 timestamp | [`tools/release/Sign-WindowsArtifacts.ps1`](../../tools/release/Sign-WindowsArtifacts.ps1), [`tools/sign-release-artifact.ps1`](../../tools/sign-release-artifact.ps1) | Windows SmartScreen / WinVerifyTrust / ForgerEMS updater |
| **2. Signed Update Metadata (TUF-aligned)** | Versioned M-of-N ECDSA P-256 trust root + dual-quorum root rotation + monotonic key revocation + persistent rollback watermarks | [`tools/release/sign_metadata.py`](../../tools/release/sign_metadata.py), [`ProductionUpdateTrustEngine.cs`](../../src/ForgerEMS.Core/Services/UpdateTrust/ProductionUpdateTrustEngine.cs) | ForgerEMS Windows & Linux clients before accepting any update |
| **3. Build Provenance (SLSA / Sigstore)** | GitHub Artifact Attestations tied to exact repo, workflow, and commit SHA | [`.github/workflows/stable-release.yml`](../../.github/workflows/stable-release.yml), [`tools/release/release_set.py`](../../tools/release/release_set.py) | CI verification + operator `gh attestation verify` |

> **Fail-closed guarantee:** ForgerEMS **never** allows unattended installation of unsigned executables on Windows (`UnattendedUnsignedInstallAllowed = false`, `AuthenticodeStillRequiredOnWindows = true`).

---

## 2. Authenticode Integration Options & FDS Eligibility Analysis

### Option A — Azure Artifact Signing (Recommended for FDS Standalone EXEs)
- **Service:** Microsoft Azure Artifact Signing (formerly Azure Trusted Signing), FIPS 140-2 Level 3 HSM-backed short-lived (~72-hour) certificates with built-in RFC 3161 timestamping (`http://timestamp.acs.microsoft.com`).
- **Indicative cost:** Basic tier ~\$9.99/month (up to 5,000 signatures/month).
- **Verified 2026 eligibility constraints:**
  - *Public Trust — Organization:* Requires an eligible legal business entity in supported regions (US, Canada, EU, UK) with **3+ years of verifiable business history** (business registration, tax history, DUNS/domain records).
  - *Public Trust — Individual:* Available to individual developers in the **United States or Canada** using an Azure billing account of type `Individual` matching government-issued ID via Microsoft Entra Verified ID.
- **Microsoft for Startups / Azure Credits eligibility:**
  - Microsoft for Startups (restructured from Founders Hub in 2025–2026) offers milestone-based Azure credits (\$200–\$150,000) for privately held for-profit software startups after business verification.
  - **Owner action required:** Verify in FDS's Microsoft Azure / Startup portal whether FDS has active Azure sponsorship credits and whether Azure Artifact Signing Public Trust validation can be billed against the subscription (or whether individual vs organization identity validation applies to Forger Digital Solutions).

### Option B — Commercial EV/OV Code Signing Certificate in Cloud HSM (Azure Key Vault Premium / DigiCert / SSL.com)
- **Best fit if:** Organization history is under 3 years and publisher display name must read `Forger Digital Solutions` rather than an individual legal name.
- **Key custody:** Private key MUST remain in a FIPS 140-2 Level 3 hardware token or Azure Key Vault Premium HSM — never exported as a plaintext `.pfx` into GitHub Secrets or cloud folders.
- **Integration:** Supported natively by `tools/release/Sign-WindowsArtifacts.ps1 -Provider CertificateStore` and `tools/sign-release-artifact.ps1`.

### Option C — Microsoft Store Distribution (MSIX)
- **Verified 2026 fee update:** Microsoft waived onboarding registration fees (\$0 for individual accounts globally since September 2025, and \$0 for company accounts since May 2026; government ID / business verification still required).
- **Signing scope:** Microsoft re-signs certified Store MSIX packages with Microsoft's Store certificate at no certificate cost, **but this does NOT sign standalone GitHub EXEs**.
- **Technical caveat:** See [`docs/audits/next-generation/distribution.md`](../audits/next-generation/distribution.md) and the disposable Windows MSIX feasibility report for `runFullTrust` elevation and Store policy `10.1` constraints.

### Option D — Open-Source Sponsorship (SignPath Foundation)
- SignPath Foundation requires an OSI-approved open-source license. **Not applicable** — ForgerEMS preserves proprietary Forger Digital Solutions licensing.

---

## 3. Secure CI Identity Configuration (Zero Long-Lived Secrets)

When FDS activates production signing, configure GitHub Actions using **OIDC workload identity federation** rather than static credentials:

1. **Protected GitHub Environment:** Create a `production-release` environment in `Forger-Digital-Solutions/ForgerEMS` requiring:
   - Explicit owner manual approval before any signing job executes.
   - Deployment branch policy restricted strictly to `main` and signed `v*` release tags.
2. **Azure Entra Federated Credential (for Azure Artifact Signing):**
   - Subject claim: `repo:Forger-Digital-Solutions/ForgerEMS:environment:production-release`
   - Least-privilege RBAC role: **`Artifact Signing Certificate Profile Signer`** scoped exclusively to the single ForgerEMS certificate profile (never Contributor/Owner).
   - GitHub Actions workflow permissions: `id-token: write`, `contents: read`, `attestations: write`.
3. **Environment variables (non-secret identifiers only):**
   - `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`
   - `FORGEREMS_ACS_ENDPOINT`, `FORGEREMS_ACS_ACCOUNT`, `FORGEREMS_ACS_PROFILE`
   - `FORGEREMS_EXPECTED_PUBLISHER="Forger Digital Solutions"`
4. **Invocation in release CI:**
   ```powershell
   .\tools\release\Sign-WindowsArtifacts.ps1 `
     -Provider AzureArtifactSigning `
     -ArtifactPaths @("release\current\ForgerEMS-Setup-v$ver.exe", "dist\publish\ForgerEMS.exe") `
     -ArtifactSigningEndpoint $env:FORGEREMS_ACS_ENDPOINT `
     -ArtifactSigningAccountName $env:FORGEREMS_ACS_ACCOUNT `
     -ArtifactSigningProfileName $env:FORGEREMS_ACS_PROFILE `
     -ArtifactSigningDlibPath $dlibPath `
     -ExpectedPublisher $env:FORGEREMS_EXPECTED_PUBLISHER `
     -AuditLogPath "release\current\signing-audit.json"
   ```

---

## 4. Offline TUF Root Key Ceremony & Signed Update Metadata

ForgerEMS's update trust engine ([`ProductionUpdateTrustEngine.cs`](../../src/ForgerEMS.Core/Services/UpdateTrust/ProductionUpdateTrustEngine.cs)) enforces TUF-aligned ECDSA P-256 (NIST `secp256r1`, IEEE P1363 raw 64-byte `r||s` signature over SHA-256) verification.

### Recommended Production Key Topology
- **Root Keys (3 keys, threshold `RootThreshold = 2`):**
  - Generated strictly offline on an air-gapped Linux live session with networking physically disabled.
  - Stored on three separate encrypted hardware keys / offline encrypted USB vaults in separate physical locations (e.g., Primary Owner Safe, Secondary Backup Safe, Hardware Security Token).
  - Validity: 3 years (rotate at 24 months).
  - **NEVER** placed in GitHub repositories, CI secrets, Google Drive, or application packages.
- **Release Signing Keys (2 keys, threshold `ReleaseThreshold = 1` or `2`):**
  - Separate from Root keys; used solely to sign `release-metadata.signed.json` envelopes for each release.
  - Short freshness window per release manifest (`Expires = Issued + 90 days`).
  - Rotated annually or immediately on suspected exposure via a Root-signed root bump.

### Offline Ceremony Commands (Isolated Test Mode vs Production)
`tools/release/sign_metadata.py` refuses to write private keys inside any Git worktree.

```bash
# Example (using isolated temp directory OUTSIDE any repository for test verification only):
python3 tools/release/sign_metadata.py generate-test-key --out-dir /tmp/forgerems-ceremony-test --name root1
python3 tools/release/sign_metadata.py generate-test-key --out-dir /tmp/forgerems-ceremony-test --name root2
python3 tools/release/sign_metadata.py generate-test-key --out-dir /tmp/forgerems-ceremony-test --name root3
python3 tools/release/sign_metadata.py generate-test-key --out-dir /tmp/forgerems-ceremony-test --name release1

# Create signed v1 trust root (2-of-3 root quorum, 1-of-1 release quorum)
python3 tools/release/sign_metadata.py create-root \
  --root-version 1 \
  --publisher "Forger Digital Solutions" \
  --root-threshold 2 \
  --release-threshold 1 \
  --root-pub /tmp/forgerems-ceremony-test/root1.pub.pem \
  --root-pub /tmp/forgerems-ceremony-test/root2.pub.pem \
  --root-pub /tmp/forgerems-ceremony-test/root3.pub.pem \
  --release-pub /tmp/forgerems-ceremony-test/release1.pub.pem \
  --sign-key /tmp/forgerems-ceremony-test/root1.key.pem \
  --sign-key /tmp/forgerems-ceremony-test/root2.key.pem \
  --valid-days 1095 \
  --out /tmp/forgerems-ceremony-test/root.v1.signed.json
```

Only the **public** `root.v1.signed.json` envelope is embedded in ForgerEMS releases as the pinned initial trust anchor.

---

## 5. Rotation, Emergency Revocation & Timestamping

### Planned Rotation (Root `vN` → `vN+1`)
1. Generate replacement key(s) offline.
2. Author `TrustRootMetadata` with `RootVersion = N + 1`, retaining all prior `RevokedKeyIds` (monotonic revocation is strictly enforced by `ProductionUpdateTrustEngine.ValidateRootTransition`).
3. Sign the `vN+1` envelope with **BOTH** the active `vN` root quorum (`>= old RootThreshold`) **AND** the new `vN+1` root quorum (`>= new RootThreshold`) — dual-quorum rule.
4. Publish `root.v{N+1}.signed.json` alongside the update feed; clients persist the verified rotation chain (`PersistentTrustState.RootChain`) and refuse rollback to `vN`.

### Emergency Revocation (Compromised Release or Root Key)
1. Immediately disable the `production-release` GitHub environment and revoke the Azure Entra federated credential / HSM access.
2. If an Authenticode certificate was compromised (EV/OV/HSM), request immediate CRL/OCSP revocation from the CA (Azure Artifact Signing's ~72-hour short-lived certs expire rapidly, and the profile can be disabled immediately in Azure Portal).
3. Convene 2-of-3 offline Root key holders to sign `root.v{N+1}.signed.json` adding the compromised Key ID(s) to `RevokedKeyIds` and adding fresh replacement key(s).
4. Publish the rotated root envelope and a security advisory; `ProductionUpdateTrustEngine` immediately rejects any metadata signed by a revoked Key ID.

### RFC 3161 Timestamping & Validation Policy
- Every Windows binary signature MUST carry an RFC 3161 SHA-256 timestamp so signatures remain valid after the short-lived or annual signing certificate expires.
- `Sign-WindowsArtifacts.ps1` enforces ordered TSA fallback:
  1. `http://timestamp.acs.microsoft.com`
  2. `http://timestamp.digicert.com`
  3. `http://timestamp.sectigo.com`
- Post-sign verification runs BOTH `signtool verify /pa /v` AND PowerShell `Get-AuthenticodeSignature`, failing closed if `Status != Valid`, `SimpleName != ExpectedPublisher`, or `TimeStamperCertificate == null`.

---

## 6. Artifact Attestation Verification & Failure Recovery

### Verifying CI Provenance (All Channels)
```bash
gh attestation verify ForgerEMS-Setup-v1.4.0.exe \
  --repo Forger-Digital-Solutions/ForgerEMS \
  --signer-workflow Forger-Digital-Solutions/ForgerEMS/.github/workflows/stable-release.yml
python3 tools/release/release_set.py verify --dir ./forgerems-release-candidate --allow-unsigned
```

### Failure Recovery Matrix
| Failure Mode | Immediate Behavior | Recovery Action |
| --- | --- | --- |
| **TSA server unreachable** | `Sign-WindowsArtifacts.ps1` retries next RFC 3161 TSA; if all fail, exits non-zero (fail-closed) | Re-run release job after TSA recovers; never ship untimestamped binaries |
| **Partial artifact signing failure** | Workflow aborts before checksum/manifest generation and before upload | Discard partial staging folder; re-run clean build from scratch |
| **Publisher CN mismatch** | Verification fails closed before artifact upload | Correct `FORGEREMS_EXPECTED_PUBLISHER` or certificate profile before retry |
| **Client persisted trust state corrupted/tampered** | `ProductionUpdateTrustEngine.Initialize` rejects tampered root chain and blocks auto-update | User verifies official release checksum/Authenticode manually and reinstalls clean release |
| **Expired trust root on dormant installation** | Client refuses new update envelopes until rotated root chain is applied | Ship fresh signed installer carrying updated bundled root chain |
