# ForgerEMS Hardware Sponsorship & Test-Bench Outreach Packet 03 — USB Storage, Hubs & Workstations

- **Packet ID:** `FEMS-PKT-003`
- **Proposed Approval ID:** `APR-FEMS-003`
- **Status:** `DRAFT_QUEUED_FOR_OWNER_APPROVAL` (NOT sent; coordinates with existing `FDS_Resource_Acquisition/Hardware_Infrastructure/` records without duplicating submitted forms)
- **Date Verified:** 2026-12-25
- **Budget Constraint:** `$0.00` purchase/shipping outlay; all equipment must be fully sponsored or no-cost evaluation loan with written terms reviewed by owner before acceptance.

---

## 1. Reconciliation with Existing FDS Hardware Tracker (Zero Duplicates)

| Existing Command Center ID | Vendor / Program | Current Status (2026-12-25) | How ForgerEMS Strengthens FDS's Case |
| --- | --- | --- | --- |
| `FDS-HW-005` | **SanDisk Ambassador Program** | **Submitted 2026-12-20** (`ROKOKO/LOGITECH/SANDISK` wave) — awaiting reply. Do NOT resubmit duplicate form. | If SanDisk responds, attach `FORGEREMS_SPONSORSHIP_AND_GRANT_EVIDENCE_PACK.md` showing real unbuffered USB read/write benchmarking and capacity validation software that tests external SSDs & flash media on Windows and Linux. |
| `FDS-HW-001` | **Lenovo Legion Tower 5i Creator Gig** | **Open call — Deadline 2026-12-31 4:59 PM** (owner review open). | ForgerEMS provides shipped public Windows + Linux software engineering proof (1,800+ automated tests, live website, GitHub Releases) alongside Devil's Country. |
| `APR-P2-004` | **Lenovo Legion 34W-2c Ultrawide Monitor** | **Deadline 2027-01-03** (owner approved Packet 02). | Same creator session as `FDS-HW-001`; ForgerEMS HiDPI/multi-pane desktop QA strengthens technical creator credibility. |
| `FDS-HW-021` | **Kingston Technology** | Tracked (`unverified` / corporate channel only; not sent). | Direct engineering fit: multi-capacity USB 3.2 flash drives & external SSDs for ForgerEMS physical USB certification matrix. |
| `FDS-HW-022` | **Western Digital** | Tracked (`unverified` / technology alliances; not sent). | External USB-C NVMe/HDD test targets for Windows + Linux `lsblk`/`udisks2` validation. |
| `FDS-HW-026` / `FDS-OPP-160` | **Sabrent** | Tracked (`unverified` / support/partner contacts; not sent). | USB-C NVMe enclosures & multi-port powered USB hubs for simultaneous multi-drive swap/disconnect testing. |
| **NEW SCREENED LEAD (`FDS-HW-FEMS-01`)** | **Plugable Technologies** (`plugable.com/pages/press` / `partner-program`) | Screened 2026-12-25: explicitly emphasizes **Windows + Linux cross-platform docking stations, USB hubs, and NVMe adapters**; press/partner channel only (no open public grant form). | Strongest single-vendor hardware fit for ForgerEMS's Windows + Linux USB port mapping, multi-drive selection, and hot-plug disconnect QA. |

---

## 2. Specific Technical Hardware Matrix Requested (Honest, Scoped Need)

To complete full physical USB certification (`docs/production/PHYSICAL_USB_TEST.md`) beyond the owner's single existing Dell Precision 5540 and test drive `J:`, ForgerEMS needs:
1. **Multi-controller USB flash & external SSD test set (4–6 units, 16 GB–256 GB, USB 2.0 / 3.0 / 3.2 Gen 2):** Enables testing exFAT, FAT32, NTFS, Ventoy dual-partition layouts, speed benchmarks, and non-destructive/destructive rebuild paths without risking personal storage.
2. **Powered multi-port USB 3.2 hub / USB-C docking station with individual port switches (1 unit):** Directly tests ForgerEMS's Windows USB Port Mapping Wizard, multi-drive disambiguation, and safe disconnect recovery.
3. **Secondary Linux x86-64 test laptop/mini-PC (1 unit):** Enables bare-metal Ubuntu 24.04 / Debian 12 / Fedora physical USB & live-USB boot-device exclusion testing (currently verified via Docker + `scsi_debug` kernel module only).

---

## 3. Reusable, Non-Confidential Vendor Outreach Draft (For Owner Approval Before Sending)

**Suggested Channels (after owner approval):** Plugable Press/Partner Desk (`plugable.com/pages/press`), Kingston/Sabrent developer/review inquiries, or SanDisk follow-up if they reply to `FDS-HW-005`.  
**Sending Mailbox:** `edward@forgerdigitalsolutions.com` (SPF/DKIM/DMARC verified live).

> **Subject:** Hardware Testing Collaboration Inquiry — ForgerEMS (Windows & Linux USB Toolkit & Drive Validator)
>
> Hello [Vendor] Team,
>
> My name is Edward Schmidt, solo founder of Forger Digital Solutions (New Jersey, USA). I develop **ForgerEMS** (`https://forgerdigitalsolutions.com/forgerems/`), a local-first Windows and Linux desktop application for IT technicians that builds portable maintenance USB toolkits, runs unbuffered read/write speed benchmarks, validates true free-space capacity to catch counterfeit flash media, and protects system disks during USB operations.
>
> ForgerEMS `v1.3.0-preview.1` is publicly downloadable on GitHub Releases for Windows 10/11 x64 and Linux x86-64 (AppImage, `.deb`, and portable `.tar.gz`), backed by over 1,800 automated Windows tests and 190+ Linux tests. As we prepare our `v1.3.1` safety release and `v1.4.0` Full Rebuild USB workflow, we are expanding from virtual-disk CI validation to a physical multi-controller USB hardware test bench.
>
> I am reaching out to ask whether [Vendor] has a developer test-hardware loan, evaluation sample, or technical creator collaboration program suitable for an independent solo software developer. Specifically, [1 powered multi-port USB hub / 2–4 small-capacity USB 3.2 flash drives or NVMe enclosure] would allow us to verify real-world controller behavior across Windows and Linux and share honest, non-confidential technical compatibility documentation if mutually appropriate.
>
> Because Forger Digital Solutions operates on a strict `$0` out-of-pocket budget, I can only participate in fully sponsored or no-cost evaluation programs and would review any shipping, ownership, return, or disclosure terms in writing before proceeding.
>
> Thank you for your time,  
> **Edward Schmidt**  
> Founder, Forger Digital Solutions  
> `edward@forgerdigitalsolutions.com` | `https://forgerdigitalsolutions.com/forgerems/`  
> `https://github.com/Forger-Digital-Solutions/ForgerEMS`

---

## 4. Exact Owner Approval Gate

**Do NOT send any vendor outreach automatically.** Before sending any email or filling any inquiry form, owner must:
1. Select which specific vendor(s) to contact (avoiding duplicate outreach to SanDisk `FDS-HW-005` while the Dec 20 submission is pending).
2. Approve the exact recipient address and message text.
3. Review shipping cost (`$0` DDP), equipment ownership vs loan return obligation, promotional deliverables, and US 1099-MISC tax FMV implications before accepting any hardware.
