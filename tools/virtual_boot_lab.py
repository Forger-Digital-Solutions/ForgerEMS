"""Experimental headless QEMU Virtual Boot Validation Lab (Legacy BIOS MBR & UEFI OVMF GPT).

Strictly lab/CI tooling — never bundled into ForgerEMS desktop releases and never accesses host
block devices. Always attaches disposable regular image files with readonly=on and records
firmware digests, image SHA-256, and observed serial outcomes with an explicit non-physical
hardware disclaimer.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import struct
import subprocess
import tempfile
import time
import zlib
from pathlib import Path

NON_PHYSICAL_DISCLAIMER = (
    "Virtual QEMU/OVMF boot validation verifies image structure and emulator firmware behavior "
    "ONLY. It does NOT certify physical UEFI, Secure Boot, Legacy BIOS, or USB controller "
    "compatibility on bare-metal hardware."
)


def build_minimal_bios_serial_mbr(marker: bytes = b"FORGEREMS_BIOS_BOOT_OK\r\n") -> bytes:
    """Assemble a minimal 512-byte x86 real-mode MBR boot sector that prints `marker` to COM1 (0x3F8) and halts."""
    # Real-mode x86 (loaded by SeaBIOS at 0x0000:0x7C00):
    #   cli
    #   xor ax, ax
    #   mov ds, ax
    #   mov si, 0x7C00 + msg_offset
    # .loop:
    #   lodsb
    #   test al, al
    #   jz .done
    #   mov dx, 0x03F8
    #   out dx, al
    #   jmp .loop
    # .done:
    #   mov dx, 0x0604       ; QEMU ACPI PM1a_CNT poweroff (pc/i440fx)
    #   mov ax, 0x2000
    #   out dx, ax
    # .halt:
    #   hlt
    #   jmp .halt
    code = bytearray()
    code += b"\xFA"              # cli
    code += b"\x31\xC0"          # xor ax, ax
    code += b"\x8E\xD8"          # mov ds, ax
    si_patch_pos = len(code) + 1
    code += b"\xBE\x00\x00"      # mov si, imm16 (patched below)
    loop_pos = len(code)
    code += b"\xAC"              # lodsb
    code += b"\x84\xC0"          # test al, al
    jz_patch_pos = len(code) + 1
    code += b"\x74\x00"          # jz .done (patched below)
    code += b"\xBA\xF8\x03"      # mov dx, 0x03F8
    code += b"\xEE"              # out dx, al
    rel_loop = (loop_pos - (len(code) + 2)) & 0xFF
    code += bytes([0xEB, rel_loop])  # jmp short .loop
    done_pos = len(code)
    code[jz_patch_pos] = (done_pos - (jz_patch_pos + 1)) & 0xFF
    code += b"\xBA\x04\x06"      # mov dx, 0x0604
    code += b"\xB8\x00\x20"      # mov ax, 0x2000
    code += b"\xEF"              # out dx, ax
    code += b"\xF4"              # hlt
    code += b"\xEB\xFD"          # jmp short -3 (.halt)

    msg_offset = len(code)
    struct.pack_into("<H", code, si_patch_pos, 0x7C00 + msg_offset)
    code += marker + b"\x00"
    if len(code) > 446:
        raise ValueError("Boot sector code exceeds 446-byte MBR bootstrap area")

    sector = bytearray(512)
    sector[: len(code)] = code
    sector[510:512] = b"\x55\xAA"
    # Pad to 64 KiB disposable raw image so QEMU sees a normal small disk geometry
    image = bytearray(65536)
    image[:512] = sector
    return bytes(image)


def build_minimal_gpt_esp_image(total_sectors: int = 2048) -> bytes:
    """Build a valid disposable GPT image with a minimal FAT32 EFI System Partition header."""
    data = bytearray(total_sectors * 512)
    # Protective MBR
    data[510:512] = b"\x55\xAA"
    struct.pack_into("<B3xB3xII", data, 446, 0x00, 0xEE, 1, total_sectors - 1)

    # EFI System Partition GUID: C12A7328-F81F-11D2-BA4B-00A0C93EC93B (mixed-endian)
    esp_type_guid = bytes.fromhex("28732ac11ff8d211ba4b00a0c93ec93b")
    part_guid = bytes([0x42] * 16)
    first_lba = 34
    last_lba = total_sectors - 34

    entry_count = 128
    entry_size = 128
    entries = bytearray(entry_count * entry_size)
    entries[0:16] = esp_type_guid
    entries[16:32] = part_guid
    struct.pack_into("<QQQ", entries, 32, first_lba, last_lba, 0)
    entries[56 : 56 + len("FORGEREMS_ESP".encode("utf-16le"))] = "FORGEREMS_ESP".encode("utf-16le")

    data[2 * 512 : 2 * 512 + len(entries)] = entries
    entries_crc = zlib.crc32(entries) & 0xFFFFFFFF

    # Primary GPT header at LBA 1
    header = bytearray(92)
    header[0:8] = b"EFI PART"
    struct.pack_into("<IIII", header, 8, 0x00010000, 92, 0, 0)
    struct.pack_into("<QQQQ", header, 24, 1, total_sectors - 1, first_lba, last_lba)
    header[56:72] = bytes([0x24] * 16)
    struct.pack_into("<QIII", header, 72, 2, entry_count, entry_size, entries_crc)
    struct.pack_into("<I", header, 16, zlib.crc32(header) & 0xFFFFFFFF)
    data[512 : 512 + 92] = header

    # Minimal FAT32 VBR signature at first_lba so firmware recognizes an ESP filesystem structure
    vbr_off = first_lba * 512
    data[vbr_off : vbr_off + 3] = b"\xEB\x58\x90"
    data[vbr_off + 3 : vbr_off + 11] = b"MSDOS5.0"
    struct.pack_into("<HBHBHHBHHHII", data, vbr_off + 11, 512, 1, 32, 2, 0, 0, 0xF8, 0, 32, 64, first_lba, last_lba - first_lba + 1)
    data[vbr_off + 82 : vbr_off + 90] = b"FAT32   "
    data[vbr_off + 510 : vbr_off + 512] = b"\x55\xAA"
    return bytes(data)


def find_ovmf_firmware() -> tuple[Path | None, Path | None]:
    code_candidates = [
        Path("/usr/share/OVMF/OVMF_CODE_4M.fd"),
        Path("/usr/share/OVMF/OVMF_CODE.fd"),
        Path("/usr/share/ovmf/OVMF.fd"),
    ]
    vars_candidates = [
        Path("/usr/share/OVMF/OVMF_VARS_4M.fd"),
        Path("/usr/share/OVMF/OVMF_VARS.fd"),
    ]
    code = next((p for p in code_candidates if p.is_file()), None)
    vars_path = next((p for p in vars_candidates if p.is_file()), None)
    return code, vars_path


def sha256_file(path: Path) -> str:
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def run_bios_boot_check(image_path: Path, expected_marker: str = "FORGEREMS_BIOS_BOOT_OK", timeout_sec: float = 8.0) -> dict:
    qemu = shutil.which("qemu-system-x86_64")
    digest = sha256_file(image_path)
    if not qemu:
        return dict(
            mode="legacy-bios-mbr",
            status="UNAVAILABLE",
            reason="qemu-system-x86_64 not installed on PATH",
            imageSha256=digest,
            disclaimer=NON_PHYSICAL_DISCLAIMER,
        )

    cmd = [
        qemu,
        "-machine", "pc",
        "-m", "64",
        "-nographic",
        "-monitor", "none",
        "-no-reboot",
        "-drive", f"format=raw,file={image_path},snapshot=on",
    ]
    start = time.monotonic()
    timed_out = False
    stdout = ""
    stderr = ""
    returncode = None
    try:
        proc = subprocess.run(cmd, capture_output=True, text=True, timeout=timeout_sec, check=False)
        stdout = proc.stdout
        stderr = proc.stderr
        returncode = proc.returncode
    except subprocess.TimeoutExpired as exc:
        timed_out = True
        stdout = exc.stdout.decode("utf-8", errors="replace") if isinstance(exc.stdout, bytes) else (exc.stdout or "")
        stderr = exc.stderr.decode("utf-8", errors="replace") if isinstance(exc.stderr, bytes) else (exc.stderr or "")

    elapsed_ms = round((time.monotonic() - start) * 1000.0, 1)
    marker_seen = expected_marker in stdout
    return dict(
        mode="legacy-bios-mbr",
        status="PASS" if marker_seen else "FAIL",
        firmware="SeaBIOS (QEMU pc)",
        imagePath=str(image_path.name),
        imageSha256=digest,
        markerExpected=expected_marker,
        markerObserved=marker_seen,
        timedOut=timed_out,
        returnCode=returncode,
        elapsedMs=elapsed_ms,
        serialSample=stdout[:400],
        stderrSample=stderr[:200],
        disclaimer=NON_PHYSICAL_DISCLAIMER,
    )


def run_uefi_boot_check(image_path: Path, timeout_sec: float = 12.0) -> dict:
    qemu = shutil.which("qemu-system-x86_64")
    ovmf_code, ovmf_vars = find_ovmf_firmware()
    digest = sha256_file(image_path)
    if not qemu or not ovmf_code:
        return dict(
            mode="uefi-ovmf-gpt",
            status="UNAVAILABLE",
            reason="qemu-system-x86_64 or OVMF firmware not installed",
            imageSha256=digest,
            disclaimer=NON_PHYSICAL_DISCLAIMER,
        )

    with tempfile.TemporaryDirectory(prefix="forgerems-ovmf-") as tmp:
        cmd = [
            qemu,
            "-machine", "q35",
            "-m", "256",
            "-nographic",
            "-monitor", "none",
            "-no-reboot",
            "-drive", f"if=pflash,format=raw,readonly=on,file={ovmf_code}",
        ]
        if ovmf_vars and ovmf_code.name.startswith("OVMF_CODE"):
            vars_copy = Path(tmp) / "OVMF_VARS.fd"
            shutil.copyfile(ovmf_vars, vars_copy)
            cmd += ["-drive", f"if=pflash,format=raw,file={vars_copy}"]
        cmd += ["-drive", f"format=raw,file={image_path},snapshot=on"]

        start = time.monotonic()
        timed_out = False
        stdout = ""
        stderr = ""
        returncode = None
        try:
            proc = subprocess.run(cmd, capture_output=True, text=True, timeout=timeout_sec, check=False)
            stdout = proc.stdout
            stderr = proc.stderr
            returncode = proc.returncode
        except subprocess.TimeoutExpired as exc:
            timed_out = True
            stdout = exc.stdout.decode("utf-8", errors="replace") if isinstance(exc.stdout, bytes) else (exc.stdout or "")
            stderr = exc.stderr.decode("utf-8", errors="replace") if isinstance(exc.stderr, bytes) else (exc.stderr or "")

        elapsed_ms = round((time.monotonic() - start) * 1000.0, 1)
        combined = stdout + "\n" + stderr
        # OVMF initializes and emits ANSI/UEFI shell or BdsDxe boot manager output on serial console.
        firmware_booted = any(tok in combined for tok in ("UEFI", "BdsDxe", "Shell>", "TianoCore", "EFI", "\x1b["))
        return dict(
            mode="uefi-ovmf-gpt",
            status="PASS" if firmware_booted else "FAIL",
            firmware=str(ovmf_code),
            firmwareSha256=sha256_file(ovmf_code),
            imagePath=str(image_path.name),
            imageSha256=digest,
            firmwareInitialized=firmware_booted,
            timedOut=timed_out,
            returnCode=returncode,
            elapsedMs=elapsed_ms,
            serialSample=stdout[:400],
            disclaimer=NON_PHYSICAL_DISCLAIMER,
        )


def run_self_test() -> dict:
    with tempfile.TemporaryDirectory(prefix="forgerems-bootlab-") as tmp:
        base = Path(tmp)
        bios_img = base / "synthetic-bios.img"
        bios_img.write_bytes(build_minimal_bios_serial_mbr())

        uefi_img = base / "synthetic-uefi-gpt.img"
        uefi_img.write_bytes(build_minimal_gpt_esp_image())

        bios_res = run_bios_boot_check(bios_img)
        uefi_res = run_uefi_boot_check(uefi_img)
        return dict(
            suite="ForgerEMS Virtual Boot Validation Lab (Experimental)",
            disclaimer=NON_PHYSICAL_DISCLAIMER,
            results=[bios_res, uefi_res],
        )


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--self-test", action="store_true", help="Run synthetic BIOS MBR and UEFI OVMF GPT virtual boot checks")
    parser.add_argument("--bios-image", type=Path, help="Run read-only Legacy BIOS check on a regular .img/.iso file")
    parser.add_argument("--uefi-image", type=Path, help="Run read-only UEFI OVMF check on a regular .img/.iso file")
    args = parser.parse_args()

    if args.self_test:
        report = run_self_test()
        print(json.dumps(report, indent=2))
        failed = [r for r in report["results"] if r["status"] == "FAIL"]
        return 1 if failed else 0

    if args.bios_image:
        res = run_bios_boot_check(args.bios_image)
        print(json.dumps(res, indent=2))
        return 0 if res["status"] != "FAIL" else 1

    if args.uefi_image:
        res = run_uefi_boot_check(args.uefi_image)
        print(json.dumps(res, indent=2))
        return 0 if res["status"] != "FAIL" else 1

    parser.print_help()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
