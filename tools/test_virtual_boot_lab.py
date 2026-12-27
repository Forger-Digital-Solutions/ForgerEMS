import shutil
import tempfile
import unittest
from pathlib import Path

from inspect_image import inspect
from virtual_boot_lab import (
    NON_PHYSICAL_DISCLAIMER,
    build_minimal_bios_serial_mbr,
    build_minimal_gpt_esp_image,
    find_ovmf_firmware,
    run_bios_boot_check,
    run_uefi_boot_check,
)


class VirtualBootLabTests(unittest.TestCase):
    def test_synthetic_images_pass_readonly_inspector_and_boot_in_qemu_when_installed(self):
        with tempfile.TemporaryDirectory() as tmp:
            base = Path(tmp)
            bios_img = base / "bios.img"
            bios_bytes = build_minimal_bios_serial_mbr()
            bios_img.write_bytes(bios_bytes)

            uefi_img = base / "uefi.img"
            uefi_bytes = build_minimal_gpt_esp_image()
            uefi_img.write_bytes(uefi_bytes)

            # Verify synthetic UEFI image passes strict GPT CRC32 + FAT32 inspection.
            inspected = inspect(uefi_img)
            self.assertTrue(inspected["gpt"]["present"])
            self.assertTrue(inspected["gpt"]["headerCrcValid"])
            self.assertTrue(inspected["gpt"]["entriesCrcValid"])
            self.assertEqual(len(inspected["gpt"]["activePartitions"]), 1)

            bios_res = run_bios_boot_check(bios_img)
            self.assertEqual(bios_res["disclaimer"], NON_PHYSICAL_DISCLAIMER)
            if shutil.which("qemu-system-x86_64"):
                self.assertEqual(bios_res["status"], "PASS", bios_res)
                self.assertTrue(bios_res["markerObserved"])
            else:
                self.assertEqual(bios_res["status"], "UNAVAILABLE")

            uefi_res = run_uefi_boot_check(uefi_img)
            self.assertEqual(uefi_res["disclaimer"], NON_PHYSICAL_DISCLAIMER)
            code, _ = find_ovmf_firmware()
            if shutil.which("qemu-system-x86_64") and code:
                self.assertEqual(uefi_res["status"], "PASS", uefi_res)
                self.assertTrue(uefi_res["firmwareInitialized"])
            else:
                self.assertEqual(uefi_res["status"], "UNAVAILABLE")

            # Virtual boot tests MUST NOT mutate the readonly-attached disposable images.
            self.assertEqual(bios_img.read_bytes(), bios_bytes)
            self.assertEqual(uefi_img.read_bytes(), uefi_bytes)


if __name__ == "__main__":
    unittest.main()
