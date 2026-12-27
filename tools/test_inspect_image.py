import hashlib
import json
import os
import random
import struct
import tempfile
import unittest
import zlib
from pathlib import Path

from inspect_image import inspect


def build_valid_gpt_image(total_sectors: int = 256, partitions=None) -> bytearray:
    """Build a minimal valid GPT disk image in memory with valid header & entry array CRCs."""
    partitions = partitions or [(34, 200)]
    data = bytearray(total_sectors * 512)
    # Protective MBR
    data[510:512] = b"\x55\xaa"
    struct.pack_into("<B3xB3xII", data, 446, 0x00, 0xEE, 1, total_sectors - 1)

    entry_count = 128
    entry_size = 128
    entries = bytearray(entry_count * entry_size)
    for idx, (first_lba, last_lba) in enumerate(partitions):
        off = idx * entry_size
        entries[off : off + 16] = b"\xa2\xa0\xd0\xeb\xe5\xb9\x33\x44\x87\xc0\x68\xb6\xb7\x26\x99\xc7"
        entries[off + 16 : off + 32] = bytes([idx + 1] * 16)
        struct.pack_into("<QQ", entries, off + 32, first_lba, last_lba)

    entries_lba = 2
    entries_offset = entries_lba * 512
    data[entries_offset : entries_offset + len(entries)] = entries
    entries_crc = zlib.crc32(entries) & 0xFFFFFFFF

    header = bytearray(92)
    header[0:8] = b"EFI PART"
    struct.pack_into("<IIII", header, 8, 0x00010000, 92, 0, 0)
    struct.pack_into("<QQQQ", header, 24, 1, total_sectors - 1, 34, total_sectors - 34)
    header[56:72] = b"\x11" * 16
    struct.pack_into("<QIII", header, 72, entries_lba, entry_count, entry_size, entries_crc)
    header_crc = zlib.crc32(header) & 0xFFFFFFFF
    struct.pack_into("<I", header, 16, header_crc)
    data[512 : 512 + 92] = header
    return data


def build_valid_iso_image(volume_id: str = "FORGER_LAB", el_torito: bool = True, blocks: int = 32) -> bytearray:
    data = bytearray(blocks * 2048)
    # Primary Volume Descriptor at sector 16 (32768)
    pvd = bytearray(2048)
    pvd[0] = 1
    pvd[1:6] = b"CD001"
    pvd[6] = 1
    encoded_id = volume_id.encode("ascii").ljust(32, b" ")
    pvd[40:72] = encoded_id
    struct.pack_into("<I", pvd, 80, blocks)
    struct.pack_into("<H", pvd, 128, 2048)
    data[32768 : 32768 + 2048] = pvd

    next_offset = 32768 + 2048
    if el_torito:
        boot = bytearray(2048)
        boot[0] = 0
        boot[1:6] = b"CD001"
        boot[6] = 1
        boot[7 : 7 + len(b"EL TORITO SPECIFICATION")] = b"EL TORITO SPECIFICATION"
        data[next_offset : next_offset + 2048] = boot
        next_offset += 2048

    term = bytearray(2048)
    term[0] = 255
    term[1:6] = b"CD001"
    term[6] = 1
    data[next_offset : next_offset + 2048] = term
    return data


class InspectionTests(unittest.TestCase):
    def test_signatures_and_bounds(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "fixture.img"
            data = bytearray(65536)
            data[510:520] = b"\x55\xaaEFI PART"
            data[450] = 238
            data[454] = 1
            data[458] = 250
            data[32769:32774] = b"CD001"
            path.write_bytes(data)
            result = inspect(path, hashlib.sha256(data).hexdigest())
            self.assertTrue(result["gptSignatureAt512"])
            self.assertTrue(result["isoDescriptor"])
            self.assertFalse(result["mbrEntries"][0]["fits512"])
            with self.assertRaises(ValueError):
                inspect(path, "0" * 64)
            self.assertEqual(path.read_bytes(), data)

    def test_valid_gpt_and_corrupted_crc_and_overlap(self):
        with tempfile.TemporaryDirectory() as temp:
            valid = build_valid_gpt_image(256, partitions=[(34, 100), (101, 200)])
            path = Path(temp) / "valid-gpt.img"
            path.write_bytes(valid)
            result = inspect(path)
            self.assertTrue(result["gpt"]["present"])
            self.assertTrue(result["gpt"]["headerCrcValid"])
            self.assertTrue(result["gpt"]["entriesCrcValid"])
            self.assertTrue(result["gpt"]["usableBoundsValid"])
            self.assertTrue(result["gpt"]["allEntriesFit"])
            self.assertFalse(result["gpt"]["hasOverlap"])
            self.assertEqual(len(result["gpt"]["activePartitions"]), 2)

            # Corrupt one byte in the GPT header -> CRC must fail.
            corrupt_header = bytearray(valid)
            corrupt_header[512 + 56] ^= 0xFF
            bad_header_path = Path(temp) / "bad-header.img"
            bad_header_path.write_bytes(corrupt_header)
            bad_header_result = inspect(bad_header_path)
            self.assertFalse(bad_header_result["gpt"]["headerCrcValid"])

            # Overlapping partitions must be flagged.
            overlapping = build_valid_gpt_image(256, partitions=[(34, 120), (100, 200)])
            overlap_path = Path(temp) / "overlap-gpt.img"
            overlap_path.write_bytes(overlapping)
            overlap_result = inspect(overlap_path)
            self.assertTrue(overlap_result["gpt"]["hasOverlap"])

            # Out-of-bounds entry count (DoS guard) must fail closed without OOM.
            dos_gpt = bytearray(valid)
            struct.pack_into("<I", dos_gpt, 512 + 80, 0x7FFFFFFF)
            dos_path = Path(temp) / "dos-gpt.img"
            dos_path.write_bytes(dos_gpt)
            dos_result = inspect(dos_path)
            self.assertFalse(dos_result["gpt"]["entriesCrcValid"])
            self.assertTrue(dos_result["gpt"]["warnings"])

    def test_valid_iso_and_el_torito_and_truncation(self):
        with tempfile.TemporaryDirectory() as temp:
            iso_data = build_valid_iso_image("FORGER_RESCUE", el_torito=True, blocks=32)
            path = Path(temp) / "rescue.iso"
            path.write_bytes(iso_data)
            result = inspect(path)
            self.assertTrue(result["iso"]["present"])
            self.assertEqual(result["iso"]["volumeId"], "FORGER_RESCUE")
            self.assertEqual(result["iso"]["logicalBlockSize"], 2048)
            self.assertTrue(result["iso"]["volumeSpaceFits"])
            self.assertTrue(result["iso"]["elToritoBootable"])

            # Truncated ISO where declared volumeSpaceBlocks exceeds actual file size.
            truncated = bytearray(iso_data[: 32768 + 4096])
            trunc_path = Path(temp) / "truncated.iso"
            trunc_path.write_bytes(truncated)
            trunc_result = inspect(trunc_path)
            self.assertTrue(trunc_result["iso"]["present"])
            self.assertFalse(trunc_result["iso"]["volumeSpaceFits"])

    def test_refuses_symlinks_ancestors_wrong_extensions_and_bad_digests(self):
        with tempfile.TemporaryDirectory() as temp:
            base = Path(temp)
            real_dir = base / "real"
            real_dir.mkdir()
            real_img = real_dir / "disk.img"
            real_img.write_bytes(b"\x00" * 1024)

            # Wrong extension & empty file & directory
            bad_ext = base / "disk.bin"
            bad_ext.write_bytes(b"\x00" * 1024)
            with self.assertRaises(ValueError):
                inspect(bad_ext)

            empty = base / "empty.img"
            empty.write_bytes(b"")
            with self.assertRaises(ValueError):
                inspect(empty)

            dir_as_iso = base / "folder.iso"
            dir_as_iso.mkdir()
            with self.assertRaises(ValueError):
                inspect(dir_as_iso)

            # Invalid SHA-256 format & size bound
            with self.assertRaises(ValueError):
                inspect(real_img, "not-a-hex-sha")
            with self.assertRaises(ValueError):
                inspect(real_img, max_bytes=512)

            if os.name != "nt":
                direct_link = base / "link.img"
                direct_link.symlink_to(real_img)
                with self.assertRaises(ValueError):
                    inspect(direct_link)

                linked_dir = base / "linked-dir"
                linked_dir.symlink_to(real_dir)
                with self.assertRaises(ValueError):
                    inspect(linked_dir / "disk.img")

    def test_fuzz_malformed_images_never_crash_or_mutate(self):
        rng = random.Random(20261227)
        seeds = [
            build_valid_gpt_image(128),
            build_valid_iso_image("FUZZ_ISO", el_torito=True, blocks=24),
        ]
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "fuzz.img"
            for case in range(500):
                if case % 3 == 0:
                    size = rng.choice([1, 16, 511, 512, 603, 604, 1024, 32768, 32774, 40000])
                    payload = bytearray(rng.randbytes(size))
                else:
                    payload = bytearray(seeds[case % len(seeds)])
                    for _ in range(rng.randint(1, 20)):
                        pos = rng.randrange(len(payload))
                        payload[pos] = rng.randrange(256)
                    if rng.random() < 0.4:
                        payload = payload[: rng.randint(1, len(payload))]
                path.write_bytes(payload)
                expected_sha = hashlib.sha256(payload).hexdigest()
                result = inspect(path, expected_sha)
                self.assertEqual(result["bytes"], len(payload))
                self.assertEqual(result["sha256"], expected_sha)
                self.assertTrue(result["matchedExpected"])
                # Must be strictly JSON-serializable and leave bytes untouched.
                json.dumps(result)
                self.assertEqual(path.read_bytes(), payload)

    def test_filesystem_signature_detection(self):
        with tempfile.TemporaryDirectory() as temp:
            iso_path = Path(temp) / "sig.iso"
            iso_path.write_bytes(build_valid_iso_image("SIG_ISO", el_torito=True, blocks=24))
            res = inspect(iso_path)
            self.assertIn("ISO 9660", res["filesystemSignatures"])


if __name__ == "__main__":
    unittest.main()
