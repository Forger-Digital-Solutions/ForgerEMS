# ForgerEMS Application & Onboarding Packet 01 — Microsoft Store Free Developer Onboarding & Free MSIX Code Signing

- **Packet ID:** `FEMS-PKT-001`
- **Proposed Approval ID:** `APR-FEMS-001`
- **Status:** `READY_FOR_OWNER_DECISION` (NOT submitted; zero external action taken)
- **Date Verified:** 2026-12-25
- **Official URLs (Live-Verified 2026-12-25):**
  - Entry point (required for `$0` onboarding): https://storedeveloper.microsoft.com
  - Account onboarding steps (updated Oct 29, 2026): https://learn.microsoft.com/en-us/windows/apps/publish/partner-center/open-a-developer-account
  - Windows code signing comparison (updated Nov 10, 2026): https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options
- **Cost:** `$0.00` registration fee (Individual AND Company via `storedeveloper.microsoft.com`); `$0.00` Microsoft MSIX code signing and CDN hosting.

---

## 1. Why This Is High-Value for ForgerEMS

Direct GitHub Releases Windows `.exe` downloads currently trigger Windows SmartScreen unknown-publisher warnings because FDS operates under a `$0.00` budget (preventing purchase of Azure Artifact Signing at `$9.99/mo` or an OV certificate at `$150–$300/yr`).

Per Microsoft's November 2026 documentation:
- **MSIX submissions published through the Microsoft Store are automatically re-signed by Microsoft at `$0.00`**, display **zero SmartScreen warnings**, and include Store CDN delivery and automatic updates.
- **Note:** Non-MSIX Win32 `.exe`/`.msi` Store submissions are *not* re-signed by Microsoft (they still require a CA certificate chaining to the Microsoft Trusted Root Program). Therefore, the `$0.00` signing benefit applies specifically to an **MSIX package**.

---

## 2. Verified Eligibility & Critical Legal Choice (Owner Decision Required)

Microsoft's October 29, 2026 Partner Center policy states two non-convertible account tracks:

| Track | Fee | Eligible Applicants | Required Verification | Caveat |
| --- | --- | --- | --- | --- |
| **Individual Developer Account** | `$0.00` | Independent developers publishing apps **not** in relation to a business, trade, or profession (personal/hobbyist/free non-commercial utility). | Personal Microsoft Account (MSA) + government-issued ID + mobile selfie. | **Cannot be converted to a Company account later.** Publishes under personal name (`Edward Schmidt`). |
| **Company Developer Account** | `$0.00` | Independent developers, freelancers, or businesses publishing in relation to a business, trade, or profession (`Forger Digital Solutions`). | D-U-N-S number **or** official business registration/formation document + matching work domain email (`edward@forgerdigitalsolutions.com`). | Currently blocked until FDS completes legal business registration (NJ LLC/DBA) and obtains a D-U-N-S number (`$0` after formation). |

---

## 3. Technical Packaging Checklist (Before Any Submission)

1. Build an x64 MSIX packaging project (`ForgerEMS.Package`) wrapping `ForgerEMS.Wpf` (targeting `v1.3.1` stable once physical `J:` tests pass).
2. Declare the `runFullTrust` capability (required for WPF desktop bridge + PowerShell/WMI/USB operations) and document its justification clearly for Microsoft Store Certification reviewers.
3. Verify Store certification policy compatibility for:
   - Free distribution (`$0.00`, no ads, no mandatory account, local-first).
   - Non-destructive `v1.3.1` behavior (keep Mode C2 Erase & Rebuild or Ventoy elevation clearly documented; note Store certification evaluates elevated/disk-management utilities on a case-by-case basis).
4. Optional pre-launch check: use **Private audience** visibility in Partner Center first to test Store-signed MSIX installs on Edward's Dell Precision 5540 before making the listing public.

---

## 4. Draft Store Listing Copy (Ready for Owner Review)

- **App Name:** ForgerEMS — Technician USB Toolkit & Drive Checker
- **Short Description:** Local-first Windows technician workbench for building repair USB toolkits, verifying drive speed and true capacity, browsing official vendor driver pages, and inspecting system hardware.
- **Privacy Policy URL:** https://github.com/Forger-Digital-Solutions/ForgerEMS/blob/main/docs/PRIVACY_AND_DATA_HANDLING.md
- **Support Contact:** `support@forgerdigitalsolutions.com`
- **Website:** https://forgerdigitalsolutions.com/forgerems/
- **Data Collection Disclosure:** Zero telemetry, zero automatic uploads, no user account required. Network connections occur only when the user checks for updates, downloads verified official tools, or opens an official vendor link.

---

## 5. Exact Owner Approval Gate

**Do NOT register or submit automatically.** Owner must choose one option:
- **Option A (Immediate `$0` path for free personal edition):** Owner personally opens an Individual account at `https://storedeveloper.microsoft.com` (government ID + selfie) ONLY if Edward confirms ForgerEMS is distributed as a free non-commercial personal utility under his name.
- **Option B (Recommended for commercial FDS branding):** Defer Microsoft Store Company onboarding (`$0`) until FDS registers a legal business entity (NJ LLC/DBA) and obtains a free D-U-N-S number, then onboard under `edward@forgerdigitalsolutions.com`.
- **Option C (Defer):** Continue GitHub Releases distribution with SHA-256 checksums + GitHub Build Provenance Attestations until code-signing funding (`$9.99/mo` Azure Artifact Signing) or Store Company registration is ready.
