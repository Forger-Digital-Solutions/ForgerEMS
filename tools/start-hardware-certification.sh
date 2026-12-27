#!/usr/bin/env bash
# ForgerEMS v1.4.x — Guided Owner-Assisted Hardware Certification Collector (Linux)
#
# STRICTLY READ-ONLY WITH RESPECT TO ALL STORAGE DEVICES.
# Never writes to, mounts, partitions, or erases any block device.
# Collects sanitized disk inventory (redacted SHA-256 identity tokens), verifies
# physical USB reconnect identity stability, and records all 12 certification
# workflows into JSON + Markdown + SHA-256 evidence files.

set -euo pipefail

INVENTORY_ONLY=0
OUT_DIR=""

while [[ $# -gt 0 ]]; do
  case "$1" in
    --inventory-only)
      INVENTORY_ONLY=1
      shift
      ;;
    --out-dir)
      OUT_DIR="${2:-}"
      shift 2
      ;;
    -h|--help)
      echo "Usage: $0 [--inventory-only] [--out-dir <path>]"
      exit 0
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 2
      ;;
  esac
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
APP_VERSION="1.4.0"
if [[ -f "$REPO_ROOT/VERSION" ]]; then
  APP_VERSION="$(tr -d '[:space:]' < "$REPO_ROOT/VERSION")"
fi

TS="$(date -u +%Y%m%d-%H%M%S)"
if [[ -z "$OUT_DIR" ]]; then
  OUT_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/forgerems/hardware-certification/cert-linux-$TS"
fi
mkdir -p "$OUT_DIR"

python3 - "$APP_VERSION" "$OUT_DIR" "$INVENTORY_ONLY" <<'PY'
import datetime as dt
import hashlib
import json
import os
import platform
import subprocess
import sys
from pathlib import Path

app_version = sys.argv[1]
out_dir = Path(sys.argv[2]).resolve()
inventory_only = sys.argv[3] == "1"


def redacted_hash(raw: str) -> str:
    if not raw.strip():
        return "none"
    return "sha256:" + hashlib.sha256(raw.strip().encode("utf-8")).hexdigest()[:16]


def read_only_inventory() -> list[dict]:
    cmd = ["lsblk", "-J", "-b", "-o", "NAME,KNAME,TYPE,TRAN,RM,RO,SIZE,MODEL,VENDOR,SERIAL,MOUNTPOINTS"]
    proc = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, check=False)
    if proc.returncode != 0:
        return []
    data = json.loads(proc.stdout)
    root_mounts = {"/", "/boot", "/boot/efi", "/home", "/var", "/usr", "/cdrom", "/run/live/medium", "/lib/live/mount/medium"}
    results = []

    def collect_mounts(node: dict) -> list[str]:
        m = [x for x in (node.get("mountpoints") or []) if x]
        for child in node.get("children") or []:
            m.extend(collect_mounts(child))
        return m

    for dev in data.get("blockdevices") or []:
        if dev.get("type") != "disk":
            continue
        name = dev.get("name") or ""
        if name.startswith(("loop", "ram", "zram")):
            continue
        mounts = collect_mounts(dev)
        tran = (dev.get("tran") or "").lower()
        rm = bool(dev.get("rm"))
        ro = bool(dev.get("ro"))
        size = int(dev.get("size") or 0)
        protected = any(mp in root_mounts or mp.startswith(("/run/live", "/lib/live")) for mp in mounts) or tran != "usb"
        eligible = (not protected) and tran == "usb" and (not ro) and size > 0
        serial = dev.get("serial") or ""
        model = (dev.get("model") or "").strip()
        vendor = (dev.get("vendor") or "").strip()
        token = redacted_hash(f"{vendor}|{model}|{serial}|{size}")
        results.append({
            "device": f"/dev/{name}",
            "vendor": vendor,
            "model": model,
            "transport": tran or "unknown",
            "removable": rm,
            "readOnly": ro,
            "sizeBytes": size,
            "sizeGiB": round(size / (1024 ** 3), 2),
            "mountPoints": mounts,
            "protected": protected,
            "eligibleDisposableUsb": eligible,
            "stableIdentityToken": token,
            "serialRedacted": "present-redacted" if serial else "not-reported",
        })
    return results


WORKFLOWS = [
    ("01-device-inventory", "Device inventory (read-only)", "Confirm system/live disks are marked PROTECTED and disposable USB appears accurately."),
    ("02-stable-identity", "Stable identity confirmation", "Verify the disposable USB drive has a stable identity token and accurate size."),
    ("03-physical-reconnect", "Physical USB reconnect", "Unplug the disposable USB drive, wait 5s, plug back in, and verify token matches."),
    ("04-real-telemetry", "Real storage telemetry (sysfs/hwmon/smartctl)", "In ForgerEMS Storage Intelligence, verify genuine telemetry or honest UNAVAILABLE/UNSUPPORTED reasons."),
    ("05-capacity-validation", "Capacity validation", "In ForgerEMS Capacity Validator, run Quick or Full check on disposable USB and verify cleanup."),
    ("06-physical-benchmark", "Physical benchmark testing", "In ForgerEMS Benchmark Center, verify throughput, IOPS, P50/P95/P99 latency charts, and history."),
    ("07-full-rebuild", "Full Rebuild verification (Option C1 + Option C2)", "On DISPOSABLE USB ONLY: verify Option C1 preserves user files and Option C2 requires explicit confirmation."),
    ("08-uefi-boot", "UEFI boot verification", "Boot physical hardware in UEFI mode from the rebuilt ForgerEMS/Ventoy USB."),
    ("09-secure-boot", "Secure Boot compatibility", "Record physical UEFI Secure Boot observation (MOK enrollment or expected policy behavior)."),
    ("10-linux-physical", "Linux physical desktop & distro packaging", "Verify AppImage, DEB, and portable tar.gz launch, hot-plug detection, and uninstall on physical Linux hardware."),
    ("11-windows-desktop-install", "Windows desktop cross-check", "Reference Windows physical desktop run from tools/Start-HardwareCertification.ps1."),
    ("12-accessibility", "Accessibility & keyboard navigation", "Verify Ctrl+1..9, Ctrl+0, Ctrl+,, Ctrl+L, Tab order, and readability on physical display."),
]

print("=" * 70)
print(f" ForgerEMS v{app_version} — Guided Hardware Certification (Linux)")
print(" STRICTLY READ-ONLY COLLECTOR: Zero disk writes or erases performed.")
print("=" * 70)

inv = read_only_inventory()
print("\nDetected block disks (read-only):")
for idx, d in enumerate(inv):
    tag = "[PROTECTED]" if d["protected"] else "[ELIGIBLE USB]"
    print(f"  [{idx}] {d['device']} | {d['vendor']} {d['model']} | bus={d['transport']} | {d['sizeGiB']} GiB | token={d['stableIdentityToken']} | {tag}")
if not inv:
    print("  (No physical non-loop disks reported by lsblk in this environment.)")

selected_token = ""
selected_label = ""
reconnect_verified = False
steps = []

if inventory_only:
    for wid, title, _ in WORKFLOWS:
        status = "PASS" if wid == "01-device-inventory" else "PENDING"
        notes = f"Captured read-only inventory of {len(inv)} disk(s)." if wid == "01-device-inventory" else "Awaiting owner physical execution."
        steps.append({"id": wid, "title": title, "status": status, "notes": notes})
else:
    eligible = [(i, d) for i, d in enumerate(inv) if d["eligibleDisposableUsb"]]
    if eligible:
        raw = input("\nEnter index of DISPOSABLE test USB (or press Enter to skip selection): ").strip()
        if raw:
            matches = [d for i, d in eligible if str(i) == raw]
            if not matches:
                raise SystemExit(f"Safety refusal: index '{raw}' is not an eligible non-protected USB device.")
            chosen = matches[0]
            selected_token = chosen["stableIdentityToken"]
            selected_label = f"{chosen['device']} ({chosen['vendor']} {chosen['model']}, {chosen['sizeGiB']} GiB)"
            print(f"Tracking disposable USB: {selected_label} [{selected_token}]")
    else:
        print("\nNo eligible removable USB drives attached; continuing in checklist-recording mode.")

    for wid, title, prompt in WORKFLOWS:
        print(f"\n--- [{wid}] {title} ---\n{prompt}")
        auto_note = ""
        if wid == "03-physical-reconnect" and selected_token:
            input("Press Enter AFTER unplugging and replugging the disposable USB drive...")
            after = read_only_inventory()
            found = [d for d in after if d["stableIdentityToken"] == selected_token]
            if found:
                reconnect_verified = True
                auto_note = f"Re-verified token {selected_token} on {found[0]['device']}."
                print(f"PASS: {auto_note}")
            else:
                auto_note = f"Token {selected_token} not found after reconnect."
                print(f"WARN: {auto_note}")

        status = ""
        while status not in ("PASS", "FAIL", "SKIP", "PENDING"):
            raw = input("Result [PASS / FAIL / SKIP / PENDING] (default PENDING): ").strip().upper()
            status = raw or "PENDING"
        notes = input("Notes / evidence filename (optional): ").strip()
        combined = " | ".join(x for x in (auto_note, notes) if x)
        steps.append({"id": wid, "title": title, "status": status, "notes": combined})

evidence = {
    "schema": 1,
    "product": "ForgerEMS",
    "version": app_version,
    "platform": "Linux",
    "kernel": platform.release(),
    "architecture": platform.machine(),
    "capturedUtc": dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
    "readOnlyCollector": True,
    "selectedDisposableUsb": {
        "label": selected_label,
        "stableIdentityToken": selected_token,
        "reconnectVerified": reconnect_verified,
    },
    "diskInventory": inv,
    "workflows": steps,
}

json_path = out_dir / "certification-evidence.json"
json_path.write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")

lines = [
    f"# ForgerEMS v{app_version} — Physical Hardware Certification Evidence (Linux)",
    "",
    f"- **Captured UTC:** {evidence['capturedUtc']}",
    f"- **Kernel / Arch:** {evidence['kernel']} ({evidence['architecture']})",
    "- **Collector safety:** Strictly read-only (zero disk writes/erases)",
    f"- **Selected Disposable USB:** {selected_label + ' (`' + selected_token + '`)' if selected_label else 'None selected yet'}",
    f"- **Reconnect Identity Re-verified:** {reconnect_verified}",
    "",
    "## Sanitized Disk Inventory (Read-Only)",
    "",
    "| Device | Vendor / Model | Bus | Size (GiB) | Protected | Eligible USB | Stable Identity Token |",
    "| --- | --- | --- | --- | --- | --- | --- |",
]
for d in inv:
    vm = f"{d['vendor']} {d['model']}".strip() or "Unknown"
    lines.append(
        f"| {d['device']} | {vm} | {d['transport']} | {d['sizeGiB']} | {d['protected']} | {d['eligibleDisposableUsb']} | `{d['stableIdentityToken']}` |"
    )
lines += [
    "",
    "## 12-Step Physical Certification Matrix",
    "",
    "| Step | Workflow | Status | Notes / Evidence |",
    "| --- | --- | --- | --- |",
]
for s in steps:
    notes_clean = s["notes"].replace("|", "/")
    lines.append(f"| {s['id']} | {s['title']} | **{s['status']}** | {notes_clean} |")

md_path = out_dir / "certification-checklist.md"
md_path.write_text("\n".join(lines) + "\n", encoding="utf-8")

sha_lines = []
for f in (json_path, md_path):
    h = hashlib.sha256(f.read_bytes()).hexdigest()
    sha_lines.append(f"{h}  {f.name}")
sha_path = out_dir / "evidence-checksums.sha256"
sha_path.write_text("\n".join(sha_lines) + "\n", encoding="utf-8")

print(f"\nEvidence saved under: {out_dir}")
print(f"  - {json_path}")
print(f"  - {md_path}")
print(f"  - {sha_path}")
PY
