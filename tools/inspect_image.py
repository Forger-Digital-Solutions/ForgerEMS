"""Read-only lab inspection of regular ISO and IMG files. No device, mount, or extraction operations."""
import argparse
import hashlib
import hmac
import json
import os
import stat
import struct
import zlib
from pathlib import Path

ALLOWED_SUFFIXES = {".img", ".iso"}
MAX_INSPECT_BYTES = 64 * 1024 * 1024 * 1024  # 64 GiB upper safety bound
MAX_GPT_ENTRY_COUNT = 1024
MAX_GPT_ARRAY_BYTES = 512 * 1024
MAX_ISO_DESCRIPTORS = 16
HEAD_READ_BYTES = 32768 + 2048 * MAX_ISO_DESCRIPTORS  # 64 KiB bounded header read


def _has_symlink_ancestor(path: Path) -> bool:
    if path.is_symlink():
        return True
    current = path.parent
    while True:
        if current.is_symlink():
            return True
        if current.parent == current:
            return False
        current = current.parent


def _parse_mbr(head: bytes, file_size: int):
    entries = []
    ranges = []
    if len(head) >= 512 and head[510:512] == b"\x55\xaa":
        for index in range(4):
            offset = 446 + 16 * index
            status, kind, first, sectors = struct.unpack_from("<B3xB3xII", head, offset)
            if kind:
                end_byte = (first + sectors) * 512
                fits = first > 0 and sectors > 0 and end_byte <= file_size
                entries.append(
                    dict(
                        slot=index + 1,
                        type=kind,
                        bootable=status == 0x80,
                        firstLba=first,
                        sectors=sectors,
                        fits512=fits,
                    )
                )
                if first > 0 and sectors > 0:
                    ranges.append((first, first + sectors - 1))
    ranges.sort()
    overlap = any(ranges[i][1] >= ranges[i + 1][0] for i in range(len(ranges) - 1))
    return entries, overlap


def _parse_gpt(source, head: bytes, file_size: int):
    if len(head) < 604 or head[512:520] != b"EFI PART":
        return dict(present=False)

    warnings = []
    revision, header_size, header_crc, reserved = struct.unpack_from("<IIII", head, 520)
    (
        current_lba,
        backup_lba,
        first_usable,
        last_usable,
    ) = struct.unpack_from("<QQQQ", head, 536)
    entries_lba, entry_count, entry_size, entries_crc = struct.unpack_from("<QIII", head, 584)

    header_size_valid = 92 <= header_size <= 512 and (512 + header_size) <= len(head)
    header_crc_valid = False
    if header_size_valid:
        raw_header = bytearray(head[512 : 512 + header_size])
        raw_header[16:20] = b"\x00\x00\x00\x00"
        computed_crc = zlib.crc32(raw_header) & 0xFFFFFFFF
        header_crc_valid = computed_crc == header_crc
    else:
        warnings.append("GPT header size is outside valid bounds (92..512 bytes).")

    if reserved != 0:
        warnings.append("GPT header reserved field is non-zero.")
    if current_lba != 1:
        warnings.append(f"GPT current LBA is {current_lba} instead of 1.")

    usable_bounds_valid = (
        first_usable > 0
        and last_usable >= first_usable
        and (last_usable + 1) * 512 <= file_size
    )
    if not usable_bounds_valid:
        warnings.append("GPT usable LBA range exceeds image size or is inverted.")

    entries_crc_valid = False
    active_partitions = []
    all_entries_fit = False
    has_overlap = False

    if entry_size not in (128, 256, 512) or entry_count > MAX_GPT_ENTRY_COUNT:
        warnings.append("GPT partition entry table parameters exceed safe inspection bounds.")
    else:
        array_offset = entries_lba * 512
        array_bytes = entry_count * entry_size
        if array_bytes > MAX_GPT_ARRAY_BYTES or array_offset + array_bytes > file_size:
            warnings.append("GPT partition entry array exceeds file bounds or memory limit.")
        else:
            source.seek(array_offset)
            raw_entries = source.read(array_bytes)
            if len(raw_entries) == array_bytes:
                entries_crc_valid = (zlib.crc32(raw_entries) & 0xFFFFFFFF) == entries_crc
                ranges = []
                all_entries_fit = True
                for idx in range(entry_count):
                    start = idx * entry_size
                    type_guid = raw_entries[start : start + 16]
                    if type_guid == b"\x00" * 16:
                        continue
                    p_first, p_last = struct.unpack_from("<QQ", raw_entries, start + 32)
                    fits = (
                        p_first > 0
                        and p_last >= p_first
                        and (p_last + 1) * 512 <= file_size
                        and (not usable_bounds_valid or (p_first >= first_usable and p_last <= last_usable))
                    )
                    if not fits:
                        all_entries_fit = False
                    active_partitions.append(
                        dict(slot=idx + 1, firstLba=p_first, lastLba=p_last, fits512=fits)
                    )
                    if p_first > 0 and p_last >= p_first:
                        ranges.append((p_first, p_last))
                ranges.sort()
                has_overlap = any(ranges[i][1] >= ranges[i + 1][0] for i in range(len(ranges) - 1))

    return dict(
        present=True,
        revision=f"0x{revision:08x}",
        headerSize=header_size,
        headerCrcValid=header_crc_valid,
        entriesCrcValid=entries_crc_valid,
        currentLba=current_lba,
        backupLba=backup_lba,
        usableBoundsValid=usable_bounds_valid,
        entryCount=entry_count,
        entrySize=entry_size,
        activePartitions=active_partitions,
        allEntriesFit=all_entries_fit,
        hasOverlap=has_overlap,
        warnings=warnings,
    )


def _parse_iso(head: bytes, file_size: int):
    if len(head) < 32774 or head[32769:32774] != b"CD001":
        return dict(present=False)

    volume_id = None
    logical_block_size = None
    volume_space_blocks = None
    volume_space_fits = False
    el_torito = False

    for index in range(MAX_ISO_DESCRIPTORS):
        offset = 32768 + index * 2048
        if offset + 2048 > len(head):
            break
        desc = head[offset : offset + 2048]
        if desc[1:6] != b"CD001":
            break
        kind = desc[0]
        if kind == 255:  # Volume Descriptor Set Terminator
            break
        if kind == 1 and volume_id is None:
            volume_id = desc[40:72].decode("ascii", errors="replace").strip()
            volume_space_blocks = struct.unpack_from("<I", desc, 80)[0]
            logical_block_size = struct.unpack_from("<H", desc, 128)[0]
            volume_space_fits = (
                logical_block_size in (512, 1024, 2048)
                and volume_space_blocks > 0
                and volume_space_blocks * logical_block_size <= file_size
            )
        elif kind == 0:
            boot_system = desc[7:39].rstrip(b"\x00 ")
            if boot_system.startswith(b"EL TORITO SPECIFICATION"):
                el_torito = True

    return dict(
        present=True,
        volumeId=volume_id,
        logicalBlockSize=logical_block_size,
        volumeSpaceBlocks=volume_space_blocks,
        volumeSpaceFits=volume_space_fits,
        elToritoBootable=el_torito,
    )


def _open_regular_readonly(path: Path):
    flags = os.O_RDONLY
    if hasattr(os, "O_NOFOLLOW"):
        flags |= os.O_NOFOLLOW
    if hasattr(os, "O_BINARY"):
        flags |= os.O_BINARY
    fd = os.open(path, flags)
    try:
        return os.fdopen(fd, "rb")
    except Exception:
        os.close(fd)
        raise


def inspect(path: Path, expected: str | None = None, max_bytes: int = MAX_INSPECT_BYTES):
    path = Path(path)
    if path.suffix.lower() not in ALLOWED_SUFFIXES or _has_symlink_ancestor(path) or not path.is_file():
        raise ValueError("Choose a regular ISO or IMG file without symbolic links")

    if expected is not None:
        normalized = expected.strip().lower()
        if len(normalized) != 64 or any(c not in "0123456789abcdef" for c in normalized):
            raise ValueError("Expected SHA-256 must be 64 hexadecimal characters")
    else:
        normalized = None

    with _open_regular_readonly(path) as source:
        start = os.fstat(source.fileno())
        if not stat.S_ISREG(start.st_mode):
            raise ValueError("Regular files only")
        if start.st_size <= 0:
            raise ValueError("Image file is empty")
        if start.st_size > max_bytes:
            raise ValueError(f"Image exceeds inspection limit ({max_bytes} bytes)")

        head = source.read(min(HEAD_READ_BYTES, start.st_size))
        gpt = _parse_gpt(source, head, start.st_size)
        fs_signatures = _detect_fs_signatures(source, head, start.st_size)
        source.seek(0)
        digest = hashlib.file_digest(source, "sha256").hexdigest()
        end = os.fstat(source.fileno())
        if (start.st_dev, start.st_ino, start.st_size, start.st_mtime_ns) != (
            end.st_dev,
            end.st_ino,
            end.st_size,
            end.st_mtime_ns,
        ):
            raise ValueError("The image changed during inspection")

    if normalized is not None and not hmac.compare_digest(normalized, digest):
        raise ValueError("SHA-256 mismatch")

    mbr_entries, mbr_overlap = _parse_mbr(head, start.st_size)
    iso = _parse_iso(head, start.st_size)
    return dict(
        bytes=start.st_size,
        sha256=digest,
        matchedExpected=normalized is not None,
        isoDescriptor=len(head) >= 32774 and head[32769:32774] == b"CD001",
        gptSignatureAt512=len(head) >= 520 and head[512:520] == b"EFI PART",
        mbrEntries=mbr_entries,
        mbrOverlap=mbr_overlap,
        gpt=gpt,
        iso=iso,
        filesystemSignatures=fs_signatures,
    )


def _inspect_fs_buffer(buf: bytes, found: set[str]):
    if len(buf) >= 11 and buf[3:11] == b"EXFAT   ":
        found.add("exFAT")
    if len(buf) >= 11 and buf[3:11] == b"NTFS    ":
        found.add("NTFS")
    if len(buf) >= 90 and buf[82:90] == b"FAT32   ":
        found.add("FAT32")
    if len(buf) >= 62 and buf[54:62] in (b"FAT16   ", b"FAT12   "):
        found.add("FAT12/16")
    if len(buf) >= 1082 and buf[1080:1082] == b"\x53\xef":
        found.add("ext2/3/4")
    if len(buf) >= 4 and buf[0:4] == b"hsqs":
        found.add("SquashFS")


def _detect_fs_signatures(source, head: bytes, file_size: int) -> list[str]:
    found: set[str] = set()
    _inspect_fs_buffer(head, found)
    if len(head) >= 512 and head[510:512] == b"\x55\xaa":
        for idx in range(4):
            off = 446 + 16 * idx
            kind = head[off + 4]
            first_lba = struct.unpack_from("<I", head, off + 8)[0]
            if kind in (0, 0xEE) or first_lba == 0:
                continue
            byte_off = first_lba * 512
            if byte_off + 1088 <= file_size:
                source.seek(byte_off)
                _inspect_fs_buffer(source.read(2048), found)
    if len(head) >= 32774 and head[32769:32774] == b"CD001":
        found.add("ISO 9660")
    return sorted(found)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("image", type=Path)
    parser.add_argument("--sha256")
    args = parser.parse_args()
    print(json.dumps(inspect(args.image, args.sha256), indent=2))
