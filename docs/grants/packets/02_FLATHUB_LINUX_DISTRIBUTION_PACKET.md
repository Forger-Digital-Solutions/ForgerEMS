# ForgerEMS Application & Submission Packet 02 — Flathub Linux Verified Distribution

- **Packet ID:** `FEMS-PKT-002`
- **Proposed Approval ID:** `APR-FEMS-002`
- **Status:** `READY_FOR_OWNER_REVIEW` (NOT submitted; zero external action taken)
- **Date Verified:** 2026-12-25
- **Official URLs (Live-Verified 2026-12-25):**
  - Requirements: https://docs.flathub.org/docs/for-app-authors/requirements
  - Submission guide: https://docs.flathub.org/docs/for-app-authors/submission
  - Linter rules: https://docs.flathub.org/docs/for-app-authors/linter
- **Cost:** `$0.00` (free OSTree signing, CDN hosting, and Linux desktop software-center discoverability across Ubuntu, Debian, Fedora, Linux Mint, Pop!_OS, SteamOS, etc.).

---

## 1. Verified Eligibility for Proprietary Upstream Software

Per Flathub's official Requirements and Linter documentation (verified December 2026):
- **Proprietary software IS permitted** when declared in AppStream MetaInfo as `LicenseRef-proprietary=https://github.com/Forger-Digital-Solutions/ForgerEMS/blob/main/LICENSE` (with a publicly accessible license URL).
- Because **Forger Digital Solutions is the upstream author**, submitting directly grants Flathub redistribution permission for the published Linux x86-64 release archive — no `extra-data` download wrapper is required.
- **Flathub Generative AI Policy (updated September 4, 2026):** Flathub replaced its broad AI ban with a disclosure-and-review rule. Any submission must **truthfully disclose AI-assisted engineering** in the application/review notes, and the Flatpak manifest (`com.forgerdigitalsolutions.ForgerEMS.yml`) and MetaInfo XML must be cleanly human-authored/reviewed (not raw AI boilerplate).

---

## 2. Technical Prerequisites Before Opening a Flathub PR

1. **Publish v1.3.1 Stable First:** Flathub expects a stable tagged release (`v1.3.1`, not a `-preview` with a data-loss warning).
2. **Reverse-DNS App ID & Domain Verification:** Use `com.forgerdigitalsolutions.ForgerEMS`, verifiable via a well-known file on `https://forgerdigitalsolutions.com/.well-known/org.flathub.VerifiedApps.txt` (enables the "Verified" publisher badge on Flathub at `$0.00`).
3. **Sandbox Permission Audit:** ForgerEMS Linux inspects USB drives via `lsblk`, mounts via `udisksctl` (`org.freedesktop.UDisks2` D-Bus), reads `/sys`/`/proc` hardware info, and writes toolkits to mounted removable media (`/media`, `/run/media`). Verify exact Flatpak finish-args (`--talk-name=org.freedesktop.UDisks2`, `--filesystem=/run/media`, `--filesystem=/media`, `--device=all` or portal-compatible alternatives) and document every permission in the Flathub PR reviewer notes.
4. **Screenshots & MetaInfo:** Reuse the verified 2026-12-25 Linux screenshots (100% and 200% DPI verified) and pass `flatpak-builder-lint` locally before submitting.

---

## 3. Draft AppStream Summary & Disclosure Notes

- **App ID:** `com.forgerdigitalsolutions.ForgerEMS`
- **Name:** ForgerEMS
- **Developer:** Forger Digital Solutions
- **Summary:** Build technician USB toolkits, check drive speed and real capacity, and inspect system hardware
- **License:** `LicenseRef-proprietary=https://github.com/Forger-Digital-Solutions/ForgerEMS/blob/main/LICENSE`
- **AI Assistance Disclosure (required under Sept 2026 policy):** "ForgerEMS is developed by solo founder Edward Schmidt (Forger Digital Solutions) using AI-assisted software engineering workflows with automated unit/integration/virtual-disk CI testing and human review of all release candidates and Flatpak packaging manifests."

---

## 4. Exact Owner Approval Gate

**Do NOT open a Flathub GitHub PR automatically.** Requires:
1. Promotion of `v1.3.1` to Stable after physical USB testing.
2. Owner approval of the Flathub AI-assistance disclosure text and `LicenseRef-proprietary` redistribution permission for Flathub mirrors.
3. Owner approval to add `/.well-known/org.flathub.VerifiedApps.txt` to `forgerdigitalsolutions.com` for Verified Publisher status.
