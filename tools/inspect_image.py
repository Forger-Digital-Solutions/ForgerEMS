"""Read-only lab inspection of regular image files. No device or mount operations."""
import argparse
import hashlib
import json
import os
import stat
import struct
from pathlib import Path


def inspect(path, expected=None):
    if path.suffix.lower() not in {".img", ".iso"} or path.is_symlink() or not path.is_file():
        raise ValueError("Choose a regular ISO or IMG file")
    with path.open("rb") as source:
        start = os.fstat(source.fileno())
        if not stat.S_ISREG(start.st_mode):
            raise ValueError("Regular files only")
        head = source.read(32774)
        source.seek(0)
        digest = hashlib.file_digest(source, "sha256").hexdigest()
        end = os.fstat(source.fileno())
        if (start.st_size, start.st_mtime_ns) != (end.st_size, end.st_mtime_ns):
            raise ValueError("The image changed during inspection")
    if expected is not None and expected.lower() != digest:
        raise ValueError("SHA-256 mismatch")
    entries = []
    if head[510:512] == b"\x55\xaa":
        for index in range(4):
            offset = 446 + 16 * index
            kind, first, sectors = struct.unpack_from("<4xB3xII", head, offset)
            if kind:
                entries.append(dict(slot=index+1, type=kind, firstLba=first, sectors=sectors,
                                    fits512=first > 0 and sectors > 0 and
                                    (first+sectors)*512 <= start.st_size))
    return dict(bytes=start.st_size, sha256=digest, matchedExpected=expected is not None,
                isoDescriptor=head[32769:32774] == b"CD001",
                gptSignatureAt512=head[512:520] == b"EFI PART", mbrEntries=entries)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("image", type=Path)
    parser.add_argument("--sha256")
    args = parser.parse_args()
    print(json.dumps(inspect(args.image, args.sha256), indent=2))

