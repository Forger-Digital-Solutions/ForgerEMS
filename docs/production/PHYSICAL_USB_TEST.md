# Physical Hardware & USB Certification Guide (v1.3.1 / v1.4.x)

**Status:**
- **v1.3.1-preview.2 partial physical evidence (2026-12-26):** Windows 11 x64, NTFS USB. Safe runner verified 4 sentinels, 16 MiB probe SHA-256 + cleanup; isolated Setup/Update/Verify/Health preserved 6 sentinels; official downloads verified; cancellation & reconnect verified.
- **v1.4.0 Internal Release Candidate:** **PENDING physical owner hardware sign-off.** Virtual drives, QEMU BIOS/UEFI boot, and 3 Windows + 4 Linux CI environments pass, but **do not substitute for physical hardware certification**.

> **Privacy reminder:** Keep raw hardware reports outside public repositories. The guided v1.4.x runners below redact raw serial numbers via SHA-256 hashing by default and store local evidence under `%LOCALAPPDATA%\ForgerEMS\HardwareCertification` (Windows) or `~/.local/share/forgerems/hardware-certification` (Linux).

---

## Guided Owner-Assisted Certification Runners (Recommended for v1.4.x)

Both scripts are **strictly read-only** with respect to all storage devices — they never write to, partition, format, or erase any drive. They inventory connected drives, compute redacted stable identity tokens, verify physical USB reconnect identity stability, and guide you through all 12 certification workflows while generating `certification-evidence.json`, `certification-checklist.md`, and `evidence-checksums.sha256`.

### Windows 10 / 11 (x64)
```powershell
powershell -ExecutionPolicy Bypass -File .\tools\Start-HardwareCertification.ps1
```
*(Read-only inventory snapshot without interactive prompts: add `-NonInteractiveInventoryOnly`.)*

### Linux (Ubuntu / Debian / Fedora / AppImage)
```bash
./tools/start-hardware-certification.sh
```
*(Read-only inventory snapshot without interactive prompts: add `--inventory-only`.)*

---

## Safety Prerequisites Before Testing

1. Use a **spare, disposable USB drive** containing **nothing you need** (8–32 GB keeps full-capacity checks fast).
2. **Unplug every other external USB drive** before running write or Option C2 erase tests.
3. Verify the candidate package hashes against `CHECKSUMS.sha256` / `CHECKSUMS-linux.sha256` before launching.
4. On the disposable USB, create six user-owned sentinel files with personal text before running Mode A / Mode B / Option C1:
   - `README.txt`, `README.html`, `Docs/notes.txt`, `Drivers/Audio/README.txt`, `_logs/mine.txt`, `_reports/mine.txt`
   - All six **must remain untouched** after Setup USB, Update Toolkit, Backup/Restore, Capacity Validation, Benchmarking, and Option C1 (Rebuild Toolkit Only).

---

## 12-Step v1.4.x Physical Hardware Certification Checklist

| Step | Workflow | Platform | What to Verify | Pass Criteria |
| --- | --- | --- | --- | --- |
| **01** | **Device inventory** | Win + Linux | Run guided runner & ForgerEMS USB discovery | System/boot/live drives marked PROTECTED; disposable USB shown with accurate size & bus |
| **02** | **Stable identity confirmation** | Win + Linux | Check identity token, model, bus, and capacity | Non-empty redacted identity token; no ambiguous duplicate match |
| **03** | **Physical USB reconnect** | Win + Linux | Unplug disposable USB for 5s, replug (same & different port) | Guided runner confirms matching identity token; ForgerEMS clears selection on removal and restores safely without auto-writing |
| **04** | **Real storage telemetry** | Win + Linux | Open Storage Intelligence / USB Intelligence | Genuine SMART/NVMe/thermal/USB link speed shown when bridge exposes them, or explicit honest `UNAVAILABLE`/`UNSUPPORTED` reason (no fabricated zeros) |
| **05** | **Capacity validation** | Win + Linux | Run Quick sample + Full free-space check (plus mid-run cancel) | Honest pass verdict; zero leftover `.forgerems-drive-validator` temp files; user sentinels untouched |
| **06** | **Physical benchmark testing** | Win + Linux | Run Sequential + Random benchmarks in Benchmark Center | Real MB/s, IOPS, P50/P95/P99 latency percentiles, history chart, zero leftover temp files |
| **07** | **Full Rebuild verification** | Win + Linux | **C1:** Rebuild toolkit only. **C2 (DISPOSABLE USB ONLY):** Erase & rebuild entire USB | C1 preserves all 6 sentinels & rewrites owned files only. C2 requires unique identity + exact confirmation phrase, refuses system drives, erases cleanly, rebuilds toolkit |
| **08** | **UEFI boot** | Physical PC | Boot physical PC in UEFI mode from rebuilt Ventoy/ForgerEMS USB | Rebuilt USB boots cleanly to Ventoy / rescue environment |
| **09** | **Secure Boot compatibility** | Physical PC | Test with UEFI Secure Boot enabled | Record exact Secure Boot / Ventoy MOK behavior without disabling platform safeguards silently |
| **10** | **Linux physical hardware** | Physical Linux | Test `.deb`, AppImage, and portable `.tar.gz` + live-USB session protection | App starts, detects physical USB, refuses live-boot medium, uninstalls cleanly |
| **11** | **Windows desktop installation** | Physical Win 10/11 | Install `ForgerEMS-Setup-v1.4.0.exe`, observe unsigned SmartScreen prompt, upgrade from prior release, uninstall | Clean install/upgrade preserving `%LOCALAPPDATA%\ForgerEMS` & user files in install dir; clean uninstall |
| **12** | **Accessibility verification** | Win + Linux | Keyboard-only navigation (`Tab`, `Ctrl+1..9`, `Ctrl+0`, `Ctrl+,`, `Ctrl+L`), Narrator/Orca labels, high DPI | Every control reachable by keyboard with readable accessible names and no clipped dialogs |

---

## Legacy Windows Non-Destructive Quick Check (v1.3.1 Compatible)

If running the earlier single-drive Windows pre-check script on a specific drive letter (e.g. `J:`):
```powershell
powershell -ExecutionPolicy Bypass -File .\tools\Test-PhysicalUsbSafe.ps1 -DriveLetter J
```
Pass `-RunWriteTests` only after reviewing the read-only inventory to run disposable-folder sentinel preservation and 16 MiB I/O checks.

## Optional Fake-Capacity Media Check

Only if you already own a known counterfeit USB drive (do not buy one): run **Full Free-Space Validation** and confirm ForgerEMS flags address aliasing / data mismatch as `FAILED`.
