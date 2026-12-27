"""Reconcile resolved Windows and Linux NuGet inventories against shipped third-party notices."""
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]

WINDOWS_EXCLUDED_PREFIXES = (
    "runtime.android-",
    "runtime.linux-",
    "runtime.maccatalyst-",
    "runtime.osx-",
    "runtime.native.",
)

LINUX_EXCLUDED_SUFFIXES = (
    ".NativeAssets.Win32",
    ".NativeAssets.macOS",
    ".NativeAssets.WebAssembly",
)
LINUX_EXCLUDED_EXACT = {
    "Avalonia.Angle.Windows.Natives",
}


def check_inventory(inventory_path: Path, project_name: str, notices_path: Path, skip_fn):
    inventory = json.loads(inventory_path.read_text(encoding="utf-8"))
    notices = notices_path.read_text(encoding="utf-8")
    missing = []
    checked = 0
    for pkg in inventory["packages"]:
        projects = {entry["project"] for entry in pkg["projects"]}
        if project_name not in projects:
            continue
        pkg_id = pkg["id"]
        version = pkg["version"]
        if skip_fn(pkg_id):
            continue
        checked += 1
        if pkg_id not in notices or version not in notices:
            missing.append(f"{pkg_id} {version}")
    return checked, missing


def main() -> int:
    audit_dir = ROOT / "docs" / "audits" / "next-generation"
    win_checked, win_missing = check_inventory(
        audit_dir / "nuget-inventory.json",
        "ForgerEMS.Wpf.csproj",
        ROOT / "providers" / "sensors" / "THIRD-PARTY-NOTICES.txt",
        lambda pid: pid.startswith(WINDOWS_EXCLUDED_PREFIXES),
    )
    linux_checked, linux_missing = check_inventory(
        audit_dir / "nuget-inventory-linux.json",
        "ForgerEMS.Linux.csproj",
        ROOT / "src" / "ForgerEMS.Linux" / "packaging" / "THIRD-PARTY-NOTICES.txt",
        lambda pid: pid in LINUX_EXCLUDED_EXACT or pid.endswith(LINUX_EXCLUDED_SUFFIXES),
    )

    print(f"Windows runtime packages reconciled: {win_checked}, missing: {len(win_missing)}")
    print(f"Linux runtime packages reconciled:   {linux_checked}, missing: {len(linux_missing)}")
    if win_missing or linux_missing:
        for item in win_missing:
            print(f"MISSING (Windows notice): {item}", file=sys.stderr)
        for item in linux_missing:
            print(f"MISSING (Linux notice):   {item}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
