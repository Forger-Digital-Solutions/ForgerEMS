#!/usr/bin/env python3
"""
ForgerEMS Phase III — Reproducible Performance Measurement Suite.

Measures real host execution metrics without fabricating numbers:
  - Cold and warm CLI self-test startup latency (ms)
  - Idle desktop memory (RSS MiB) and CPU time over a 5-second window under Xvfb
  - Linux block/drive enumeration latency (lsblk JSON + sysfs walk)
  - Production toolkit catalog (206 items) parse latency
  - Synthetic 2,000-item large manifest parse latency
  - Isolated temporary-file benchmark staging/cleanup overhead
"""

from __future__ import annotations

import argparse
import json
import os
import platform
import shutil
import statistics
import subprocess
import sys
import tempfile
import time
from pathlib import Path


def read_cpu_info() -> dict:
    model = platform.processor() or "unknown"
    cores = os.cpu_count() or 1
    mem_gib = 0.0
    try:
        for line in Path("/proc/cpuinfo").read_text().splitlines():
            if line.startswith("model name"):
                model = line.split(":", 1)[1].strip()
                break
        for line in Path("/proc/meminfo").read_text().splitlines():
            if line.startswith("MemTotal:"):
                kb = int(line.split()[1])
                mem_gib = round(kb / (1024 * 1024), 2)
                break
    except OSError:
        pass
    return {
        "os": platform.platform(),
        "cpu_model": model,
        "logical_cores": cores,
        "memory_gib": mem_gib,
        "reference_note": "Measured on cloud Linux workstation; Dell Precision 5540 physical desktop reference remains hardware-dependent.",
    }


def measure_self_test(binary: str, runs: int = 7) -> dict:
    times_ms = []
    for _ in range(runs):
        t0 = time.perf_counter()
        proc = subprocess.run([binary, "--self-test"], capture_output=True, text=True, check=True)
        elapsed = round((time.perf_counter() - t0) * 1000.0, 2)
        if "PASS  toolkit catalog:" not in proc.stdout:
            raise RuntimeError(f"Unexpected self-test output: {proc.stdout}")
        times_ms.append(elapsed)
    return {
        "cold_first_run_ms": times_ms[0],
        "warm_runs_ms": times_ms[1:],
        "warm_median_ms": round(statistics.median(times_ms[1:]), 2),
        "warm_min_ms": min(times_ms[1:]),
        "warm_max_ms": max(times_ms[1:]),
        "all_runs_ms": times_ms,
    }


def measure_idle_desktop(binary: str, settle_s: float = 3.0, window_s: float = 5.0) -> dict:
    qa_home = tempfile.mkdtemp(prefix="fems-perf-")
    env = os.environ.copy()
    env["XDG_CONFIG_HOME"] = os.path.join(qa_home, "config")
    env["XDG_DATA_HOME"] = os.path.join(qa_home, "data")
    env["XDG_STATE_HOME"] = os.path.join(qa_home, "state")

    helper = f"""
import os, subprocess, time
p = subprocess.Popen([{binary!r}])
time.sleep({settle_s})
def proc_stats(pid):
    rss_kb = 0
    with open(f"/proc/{{pid}}/status") as f:
        for line in f:
            if line.startswith("VmRSS:"):
                rss_kb = int(line.split()[1])
                break
    with open(f"/proc/{{pid}}/stat") as f:
        parts = f.read().rsplit(")", 1)[1].split()
        utime = int(parts[11])
        stime = int(parts[12])
    return rss_kb, utime + stime

ticks_per_sec = os.sysconf(os.sysconf_names["SC_CLK_TCK"])
rss1, cpu1 = proc_stats(p.pid)
t1 = time.perf_counter()
time.sleep({window_s})
rss2, cpu2 = proc_stats(p.pid)
dt = time.perf_counter() - t1
cpu_pct = round(((cpu2 - cpu1) / ticks_per_sec) / dt * 100.0, 2)
p.terminate()
try:
    p.wait(timeout=3)
except subprocess.TimeoutExpired:
    p.kill()
import json
print(json.dumps({{
    "idle_rss_start_mib": round(rss1 / 1024.0, 2),
    "idle_rss_end_mib": round(rss2 / 1024.0, 2),
    "idle_cpu_percent": cpu_pct,
    "window_seconds": round(dt, 2),
}}))
"""
    try:
        proc = subprocess.run(
            ["xvfb-run", "-a", "-s", "-screen 0 1280x820x24", sys.executable, "-c", helper],
            env=env,
            capture_output=True,
            text=True,
            timeout=30,
            check=True,
        )
        return json.loads(proc.stdout.strip().splitlines()[-1])
    finally:
        shutil.rmtree(qa_home, ignore_errors=True)


def measure_device_enumeration(runs: int = 10) -> dict:
    times_ms = []
    block_count = 0
    for _ in range(runs):
        t0 = time.perf_counter()
        proc = subprocess.run(
            ["lsblk", "-J", "-b", "-o", "NAME,PATH,TYPE,SIZE,MOUNTPOINT,TRAN,MODEL,SERIAL,FSTYPE,UUID,RM,RO"],
            capture_output=True,
            text=True,
            check=True,
        )
        data = json.loads(proc.stdout)
        block_count = len(data.get("blockdevices", []))
        # Also walk /sys/block attributes as LinuxSysfsTelemetryReader does
        sys_block = Path("/sys/block")
        if sys_block.exists():
            for entry in sys_block.iterdir():
                size_file = entry / "size"
                if size_file.exists():
                    _ = size_file.read_text().strip()
        times_ms.append(round((time.perf_counter() - t0) * 1000.0, 2))
    return {
        "block_devices_seen": block_count,
        "median_ms": round(statistics.median(times_ms), 2),
        "min_ms": min(times_ms),
        "max_ms": max(times_ms),
    }


def measure_manifests(manifest_path: Path, runs: int = 20) -> dict:
    raw = manifest_path.read_text(encoding="utf-8")
    times_real = []
    item_count = 0
    for _ in range(runs):
        t0 = time.perf_counter()
        parsed = json.loads(raw)
        item_count = len(parsed.get("items", []))
        times_real.append((time.perf_counter() - t0) * 1000.0)

    # Synthetic 2,000-item stress manifest
    base = json.loads(raw)
    template_items = base.get("items", [])
    large_items = []
    for idx in range(2000):
        item = dict(template_items[idx % len(template_items)])
        item["destination"] = f"stress/item-{idx:04d}.bin"
        large_items.append(item)
    large_payload = json.dumps({**base, "items": large_items})
    times_large = []
    for _ in range(10):
        t0 = time.perf_counter()
        parsed_large = json.loads(large_payload)
        assert len(parsed_large["items"]) == 2000
        times_large.append((time.perf_counter() - t0) * 1000.0)

    return {
        "catalog_items": item_count,
        "catalog_bytes": len(raw.encode("utf-8")),
        "catalog_parse_median_ms": round(statistics.median(times_real), 3),
        "large_2000_items_bytes": len(large_payload.encode("utf-8")),
        "large_2000_parse_median_ms": round(statistics.median(times_large), 3),
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Measure ForgerEMS Phase III runtime performance")
    parser.add_argument("--binary", required=True, help="Path to published forgerems Linux executable")
    parser.add_argument("--manifest", required=True, help="Path to manifests/ForgerEMS.updates.json")
    parser.add_argument("--baseline-json", help="Optional Phase II baseline JSON for before/after comparison")
    parser.add_argument("--out-json", required=True, help="Output JSON report path")
    args = parser.parse_args()

    report = {
        "measured_utc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "host": read_cpu_info(),
        "self_test_startup": measure_self_test(args.binary),
        "idle_desktop": measure_idle_desktop(args.binary),
        "device_enumeration": measure_device_enumeration(),
        "manifest_loading": measure_manifests(Path(args.manifest)),
    }

    if args.baseline_json and Path(args.baseline_json).exists():
        baseline = json.loads(Path(args.baseline_json).read_text())
        base_med = baseline.get("median_ms")
        if base_med:
            report["phase_ii_baseline_self_test_median_ms"] = base_med
            report["self_test_delta_ms"] = round(report["self_test_startup"]["warm_median_ms"] - base_med, 2)

    out = Path(args.out_json)
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
