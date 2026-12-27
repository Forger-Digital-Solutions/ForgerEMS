#!/usr/bin/env python3
"""Unit tests for tools/release/sign_metadata.py covering key generation safety, 2-of-3 quorum roots, dual-quorum rotation, revocation, and release verification."""
from __future__ import annotations

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parent / "sign_metadata.py"


def run_cli(*args: str) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [sys.executable, str(SCRIPT), *args],
        text=True,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        check=False,
    )


class SignMetadataTests(unittest.TestCase):
    def test_refuses_generating_private_key_inside_git_repo(self) -> None:
        in_repo = Path(__file__).resolve().parent / "_should_never_exist"
        res = run_cli("generate-test-key", "--out-dir", str(in_repo), "--name", "bad")
        self.assertNotEqual(res.returncode, 0)
        self.assertIn("Safety refusal", res.stderr)
        self.assertFalse(in_repo.exists())

    def test_full_root_rotation_revocation_and_release_verify(self) -> None:
        with tempfile.TemporaryDirectory(prefix="forgerems-meta-test-") as td:
            d = Path(td)
            ids = {}
            for name in ("root1", "root2", "root3", "root4", "rel1", "rel2"):
                res = run_cli("generate-test-key", "--out-dir", str(d), "--name", name)
                self.assertEqual(res.returncode, 0, res.stderr)
                ids[name] = json.loads(res.stdout)["keyId"]

            # Create v1 root (2-of-3 root, 1-of-1 release)
            root_v1 = d / "root.v1.json"
            res = run_cli(
                "create-root",
                "--root-version", "1",
                "--root-threshold", "2",
                "--release-threshold", "1",
                "--root-pub", str(d / "root1.pub.pem"),
                "--root-pub", str(d / "root2.pub.pem"),
                "--root-pub", str(d / "root3.pub.pem"),
                "--release-pub", str(d / "rel1.pub.pem"),
                "--sign-key", str(d / "root1.key.pem"),
                "--sign-key", str(d / "root2.key.pem"),
                "--out", str(root_v1),
            )
            self.assertEqual(res.returncode, 0, res.stderr)

            # Rotate to v2 revoking rel1 and promoting rel2 + root4 (dual-quorum signed)
            root_v2 = d / "root.v2.json"
            res = run_cli(
                "create-root",
                "--root-version", "2",
                "--root-threshold", "2",
                "--release-threshold", "1",
                "--root-pub", str(d / "root2.pub.pem"),
                "--root-pub", str(d / "root3.pub.pem"),
                "--root-pub", str(d / "root4.pub.pem"),
                "--release-pub", str(d / "rel2.pub.pem"),
                "--revoke-key-id", ids["rel1"],
                "--sign-key", str(d / "root1.key.pem"),
                "--sign-key", str(d / "root2.key.pem"),
                "--sign-key", str(d / "root4.key.pem"),
                "--out", str(root_v2),
            )
            self.assertEqual(res.returncode, 0, res.stderr)

            # Sign an artifact with rel2 and verify through v1 -> v2 chain
            artifact = d / "ForgerEMS-v1.4.0-linux-x64.AppImage"
            artifact.write_bytes(b"forgerems-test-binary-payload-v1.4.0")
            rel_v2 = d / "release.v2.json"
            res = run_cli(
                "sign-release",
                "--artifact", str(artifact),
                "--channel", "preview",
                "--revision", "a" * 40,
                "--runtime", "linux-x64",
                "--version", "1.4.0-rc.1",
                "--sequence", "42",
                "--sign-key", str(d / "rel2.key.pem"),
                "--out", str(rel_v2),
            )
            self.assertEqual(res.returncode, 0, res.stderr)

            ver = run_cli(
                "verify",
                "--root", str(root_v1),
                "--next-root", str(root_v2),
                "--release", str(rel_v2),
                "--artifact", str(artifact),
            )
            self.assertEqual(ver.returncode, 0, ver.stderr)
            self.assertIn("VERIFIED: root v2", ver.stdout)

            # Tampered artifact must fail verification
            tampered = d / "tampered.AppImage"
            tampered.write_bytes(b"corrupted")
            bad = run_cli(
                "verify",
                "--root", str(root_v1),
                "--next-root", str(root_v2),
                "--release", str(rel_v2),
                "--artifact", str(tampered),
            )
            self.assertNotEqual(bad.returncode, 0)

            # Revoked release key rel1 must be rejected under v2 root
            rel_revoked = d / "release.revoked.json"
            run_cli(
                "sign-release",
                "--artifact", str(artifact),
                "--channel", "preview",
                "--revision", "a" * 40,
                "--runtime", "linux-x64",
                "--version", "1.4.0-rc.2",
                "--sequence", "43",
                "--sign-key", str(d / "rel1.key.pem"),
                "--out", str(rel_revoked),
            )
            rej = run_cli(
                "verify",
                "--root", str(root_v1),
                "--next-root", str(root_v2),
                "--release", str(rel_revoked),
                "--artifact", str(artifact),
            )
            self.assertNotEqual(rej.returncode, 0)


if __name__ == "__main__":
    unittest.main()
