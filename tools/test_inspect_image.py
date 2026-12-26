import hashlib
import tempfile
import unittest
from pathlib import Path
from inspect_image import inspect


class Inspection(unittest.TestCase):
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
                inspect(path, "0"*64)
            self.assertEqual(path.read_bytes(), data)


if __name__ == "__main__":
    unittest.main()
