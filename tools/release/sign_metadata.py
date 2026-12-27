#!/usr/bin/env python3
"""
ForgerEMS TUF-aligned ECDSA P-256 metadata signing & verification CLI.

Produces and verifies SignedEnvelope JSON payloads byte-for-byte compatible with
ForgerEMS.Core.Services.UpdateTrust.ProductionUpdateTrustEngine (.NET ECDsa P-256
SHA-256 using IEEE P1363 64-byte raw r||s signatures).

Zero third-party Python dependencies (uses standard library + system OpenSSL).
Safety guard: refuses to write private keys inside a Git repository worktree.
"""
from __future__ import annotations

import argparse
import base64
import datetime as dt
import hashlib
import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path
from typing import Dict, Iterable, List, Sequence, Tuple


P256_FIELD_BYTES = 32


def _run_openssl(args: Sequence[str], stdin_bytes: bytes | None = None) -> bytes:
    proc = subprocess.run(
        ["openssl", *args],
        input=stdin_bytes,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        check=False,
    )
    if proc.returncode != 0:
        err = proc.stderr.decode("utf-8", errors="replace").strip()
        raise RuntimeError(f"openssl {' '.join(args)} failed ({proc.returncode}): {err}")
    return proc.stdout


def _is_inside_git_repo(path: Path) -> bool:
    cur = path.resolve()
    for candidate in (cur, *cur.parents):
        if (candidate / ".git").exists():
            return True
    return False


def compute_key_id(public_key_pem: str) -> str:
    """Matches ProductionUpdateTrustEngine.ComputeKeyId: lowercase first 16 hex chars of SHA-256(SPKI DER)."""
    spki_der = _run_openssl(["pkey", "-pubin", "-outform", "DER"], stdin_bytes=public_key_pem.encode("utf-8"))
    return hashlib.sha256(spki_der).hexdigest()[:16].lower()


def _der_to_p1363(der: bytes, field_bytes: int = P256_FIELD_BYTES) -> bytes:
    """Decode ASN.1 DER ECDSA signature SEQUENCE { INTEGER r, INTEGER s } into raw r||s."""
    idx = 0
    if len(der) < 8 or der[idx] != 0x30:
        raise ValueError("Invalid DER ECDSA signature header.")
    idx += 1
    seq_len = der[idx]
    idx += 1
    if seq_len & 0x80:
        num_len_bytes = seq_len & 0x7F
        seq_len = int.from_bytes(der[idx : idx + num_len_bytes], "big")
        idx += num_len_bytes
    if idx + seq_len != len(der):
        raise ValueError("Truncated DER ECDSA signature.")

    def read_int() -> int:
        nonlocal idx
        if der[idx] != 0x02:
            raise ValueError("Expected ASN.1 INTEGER in ECDSA signature.")
        idx += 1
        length = der[idx]
        idx += 1
        if length & 0x80:
            n = length & 0x7F
            length = int.from_bytes(der[idx : idx + n], "big")
            idx += n
        raw = der[idx : idx + length]
        idx += length
        return int.from_bytes(raw, "big")

    r = read_int()
    s = read_int()
    if idx != len(der):
        raise ValueError("Trailing bytes in DER ECDSA signature.")
    return r.to_bytes(field_bytes, "big") + s.to_bytes(field_bytes, "big")


def _p1363_to_der(sig: bytes, field_bytes: int = P256_FIELD_BYTES) -> bytes:
    """Encode raw IEEE P1363 r||s ECDSA signature into ASN.1 DER for OpenSSL verification."""
    if len(sig) != field_bytes * 2:
        raise ValueError(f"Expected {field_bytes * 2}-byte P1363 signature, got {len(sig)}.")

    def enc_int(raw: bytes) -> bytes:
        stripped = raw.lstrip(b"\x00") or b"\x00"
        if stripped[0] & 0x80:
            stripped = b"\x00" + stripped
        return bytes([0x02, len(stripped)]) + stripped

    body = enc_int(sig[:field_bytes]) + enc_int(sig[field_bytes:])
    if len(body) >= 0x80:
        return bytes([0x30, 0x81, len(body)]) + body
    return bytes([0x30, len(body)]) + body


def derive_public_pem_from_private(private_key_path: Path) -> str:
    return _run_openssl(["pkey", "-in", str(private_key_path), "-pubout"]).decode("utf-8")


def sign_payload_bytes(payload: bytes, private_key_path: Path) -> Tuple[str, str]:
    """Sign raw payload bytes with ECDSA P-256 SHA-256 and return (key_id, base64(p1363_sig))."""
    pub_pem = derive_public_pem_from_private(private_key_path)
    key_id = compute_key_id(pub_pem)
    der_sig = _run_openssl(["dgst", "-sha256", "-sign", str(private_key_path)], stdin_bytes=payload)
    p1363 = _der_to_p1363(der_sig)
    return key_id, base64.b64encode(p1363).decode("ascii")


def verify_signature(payload: bytes, sig_b64: str, public_key_pem: str) -> bool:
    try:
        raw_sig = base64.b64decode(sig_b64, validate=True)
        der_sig = _p1363_to_der(raw_sig)
    except Exception:
        return False

    with tempfile.TemporaryDirectory(prefix="forgerems-verify-") as tmp:
        pub_file = Path(tmp) / "pub.pem"
        sig_file = Path(tmp) / "sig.der"
        pub_file.write_text(public_key_pem, encoding="utf-8")
        sig_file.write_bytes(der_sig)
        proc = subprocess.run(
            ["openssl", "dgst", "-sha256", "-verify", str(pub_file), "-signature", str(sig_file)],
            input=payload,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            check=False,
        )
        return proc.returncode == 0


def build_signed_envelope(payload_obj: dict, signing_key_paths: Sequence[Path]) -> dict:
    if not signing_key_paths:
        raise ValueError("At least one signing key is required.")
    payload_bytes = json.dumps(payload_obj, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    signatures = []
    seen = set()
    for kp in signing_key_paths:
        key_id, sig_b64 = sign_payload_bytes(payload_bytes, kp)
        if key_id in seen:
            continue
        seen.add(key_id)
        signatures.append({"KeyId": key_id, "SignatureBase64": sig_b64})
    return {
        "PayloadBase64": base64.b64encode(payload_bytes).decode("ascii"),
        "Signatures": signatures,
    }


def _sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest().lower()


def _iso_utc(ts: dt.datetime) -> str:
    return ts.astimezone(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def cmd_generate_test_key(args: argparse.Namespace) -> int:
    out_dir = Path(args.out_dir).resolve()
    if _is_inside_git_repo(out_dir) and not args.allow_in_repo_for_unit_test:
        raise SystemExit(
            f"Safety refusal: refusing to generate private keys inside a Git repository ({out_dir}). "
            "Write keys only to an offline encrypted medium or isolated /tmp test directory."
        )
    out_dir.mkdir(parents=True, exist_ok=True)
    key_path = out_dir / f"{args.name}.key.pem"
    pub_path = out_dir / f"{args.name}.pub.pem"
    if (key_path.exists() or pub_path.exists()) and not args.overwrite:
        raise SystemExit(f"Refusing to overwrite existing key files under {out_dir}")

    _run_openssl(["ecparam", "-name", "prime256v1", "-genkey", "-noout", "-out", str(key_path)])
    os.chmod(key_path, 0o600)
    pub_pem = derive_public_pem_from_private(key_path)
    pub_path.write_text(pub_pem, encoding="utf-8")
    key_id = compute_key_id(pub_pem)
    print(json.dumps({"keyId": key_id, "privateKey": str(key_path), "publicKey": str(pub_path)}, indent=2))
    return 0


def cmd_create_root(args: argparse.Namespace) -> int:
    keys: Dict[str, str] = {}
    root_key_ids: List[str] = []
    release_key_ids: List[str] = []

    for p in args.root_pub:
        pem = Path(p).read_text(encoding="utf-8")
        kid = compute_key_id(pem)
        keys[kid] = pem
        if kid not in root_key_ids:
            root_key_ids.append(kid)

    for p in args.release_pub:
        pem = Path(p).read_text(encoding="utf-8")
        kid = compute_key_id(pem)
        keys[kid] = pem
        if kid not in release_key_ids:
            release_key_ids.append(kid)

    now = dt.datetime.now(dt.timezone.utc)
    issued = now - dt.timedelta(minutes=5)
    expires = now + dt.timedelta(days=args.valid_days)

    meta = {
        "Schema": 1,
        "RootVersion": args.root_version,
        "Publisher": args.publisher,
        "Issued": _iso_utc(issued),
        "Expires": _iso_utc(expires),
        "RootThreshold": args.root_threshold,
        "ReleaseThreshold": args.release_threshold,
        "Keys": keys,
        "RootKeyIds": root_key_ids,
        "ReleaseKeyIds": release_key_ids,
        "RevokedKeyIds": list(args.revoke_key_id or []),
    }

    envelope = build_signed_envelope(meta, [Path(k) for k in args.sign_key])
    out_path = Path(args.out)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(json.dumps(envelope, indent=2) + "\n", encoding="utf-8")
    print(f"Wrote signed root v{args.root_version} to {out_path} ({len(envelope['Signatures'])} signature(s)).")
    return 0


def cmd_sign_release(args: argparse.Namespace) -> int:
    artifact = Path(args.artifact)
    if not artifact.is_file():
        raise SystemExit(f"Artifact not found: {artifact}")
    if len(args.revision) != 40 or any(c not in "0123456789abcdefABCDEF" for c in args.revision):
        raise SystemExit("--revision must be a 40-character hexadecimal Git commit SHA.")

    now = dt.datetime.now(dt.timezone.utc)
    issued = now - dt.timedelta(minutes=5)
    expires = now + dt.timedelta(days=args.valid_days)

    manifest = {
        "Product": "ForgerEMS",
        "Publisher": args.publisher,
        "Channel": args.channel,
        "Revision": args.revision.lower(),
        "Runtime": args.runtime,
        "ArtifactName": args.artifact_name or artifact.name,
        "Version": args.version,
        "Sequence": args.sequence,
        "Issued": _iso_utc(issued),
        "Expires": _iso_utc(expires),
        "Sha256": _sha256_file(artifact),
    }

    envelope = build_signed_envelope(manifest, [Path(k) for k in args.sign_key])
    out_path = Path(args.out)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(json.dumps(envelope, indent=2) + "\n", encoding="utf-8")
    print(f"Wrote signed release manifest for {manifest['ArtifactName']} v{manifest['Version']} to {out_path}.")
    return 0


def _verify_threshold(payload: bytes, signatures: Iterable[dict], keys: Dict[str, str], allowed: Sequence[str], revoked: Sequence[str]) -> int:
    allowed_set = set(allowed)
    revoked_set = set(revoked)
    good = set()
    for s in signatures:
        kid = s.get("KeyId", "")
        sig = s.get("SignatureBase64", "")
        if kid in good or kid not in allowed_set or kid in revoked_set:
            continue
        pem = keys.get(kid)
        if pem and verify_signature(payload, sig, pem):
            good.add(kid)
    return len(good)


def cmd_verify(args: argparse.Namespace) -> int:
    root_env = json.loads(Path(args.root).read_text(encoding="utf-8"))
    root_payload = base64.b64decode(root_env["PayloadBase64"])
    root = json.loads(root_payload.decode("utf-8"))

    # Verify KeyId digest bindings
    for kid, pem in root["Keys"].items():
        if compute_key_id(pem) != kid:
            raise SystemExit(f"Root KeyId mismatch for {kid}")

    valid_root_sigs = _verify_threshold(
        root_payload, root_env["Signatures"], root["Keys"], root["RootKeyIds"], root["RevokedKeyIds"]
    )
    if valid_root_sigs < root["RootThreshold"]:
        raise SystemExit(f"Root self-signature threshold not met ({valid_root_sigs} < {root['RootThreshold']}).")

    # Optional chained dual-quorum root rotation verification
    for next_root_path in args.next_root or []:
        next_env = json.loads(Path(next_root_path).read_text(encoding="utf-8"))
        next_payload = base64.b64decode(next_env["PayloadBase64"])
        next_meta = json.loads(next_payload.decode("utf-8"))
        if next_meta["RootVersion"] != root["RootVersion"] + 1:
            raise SystemExit(f"Non-sequential root version {next_meta['RootVersion']} after {root['RootVersion']}.")
        if not set(root["RevokedKeyIds"]).issubset(set(next_meta["RevokedKeyIds"])):
            raise SystemExit("Root rotation un-revoked a previously revoked key.")
        old_sigs = _verify_threshold(next_payload, next_env["Signatures"], root["Keys"], root["RootKeyIds"], root["RevokedKeyIds"])
        new_sigs = _verify_threshold(next_payload, next_env["Signatures"], next_meta["Keys"], next_meta["RootKeyIds"], next_meta["RevokedKeyIds"])
        if old_sigs < root["RootThreshold"] or new_sigs < next_meta["RootThreshold"]:
            raise SystemExit("Dual-quorum root rotation signature verification failed.")
        root = next_meta

    if args.release:
        rel_env = json.loads(Path(args.release).read_text(encoding="utf-8"))
        rel_payload = base64.b64decode(rel_env["PayloadBase64"])
        rel = json.loads(rel_payload.decode("utf-8"))
        rel_sigs = _verify_threshold(
            rel_payload, rel_env["Signatures"], root["Keys"], root["ReleaseKeyIds"], root["RevokedKeyIds"]
        )
        if rel_sigs < root["ReleaseThreshold"]:
            raise SystemExit(f"Release signature threshold not met ({rel_sigs} < {root['ReleaseThreshold']}).")
        if args.artifact:
            actual_sha = _sha256_file(Path(args.artifact))
            if actual_sha != rel["Sha256"].lower():
                raise SystemExit(f"Artifact SHA-256 mismatch: expected {rel['Sha256']}, actual {actual_sha}")
        print(
            f"VERIFIED: root v{root['RootVersion']}, release {rel['ArtifactName']} v{rel['Version']} "
            f"({rel_sigs} valid release signature(s))."
        )
    else:
        print(f"VERIFIED: root v{root['RootVersion']} ({valid_root_sigs} valid root signature(s)).")
    return 0


def build_parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(description="ForgerEMS TUF-aligned ECDSA P-256 metadata signing CLI")
    sub = p.add_subparsers(dest="command", required=True)

    g = sub.add_parser("generate-test-key", help="Generate isolated test-only ECDSA P-256 keypair outside any Git repo")
    g.add_argument("--out-dir", required=True)
    g.add_argument("--name", required=True)
    g.add_argument("--overwrite", action="store_true")
    g.add_argument("--allow-in-repo-for-unit-test", action="store_true", help=argparse.SUPPRESS)
    g.set_defaults(func=cmd_generate_test_key)

    r = sub.add_parser("create-root", help="Create a signed TrustRootMetadata envelope")
    r.add_argument("--root-version", type=int, required=True)
    r.add_argument("--publisher", default="Forger Digital Solutions")
    r.add_argument("--root-threshold", type=int, default=2)
    r.add_argument("--release-threshold", type=int, default=1)
    r.add_argument("--root-pub", action="append", required=True)
    r.add_argument("--release-pub", action="append", required=True)
    r.add_argument("--revoke-key-id", action="append", default=[])
    r.add_argument("--sign-key", action="append", required=True)
    r.add_argument("--valid-days", type=int, default=1095)
    r.add_argument("--out", required=True)
    r.set_defaults(func=cmd_create_root)

    s = sub.add_parser("sign-release", help="Sign a release artifact manifest envelope")
    s.add_argument("--artifact", required=True)
    s.add_argument("--artifact-name", default="")
    s.add_argument("--publisher", default="Forger Digital Solutions")
    s.add_argument("--channel", choices=["stable", "preview"], required=True)
    s.add_argument("--revision", required=True)
    s.add_argument("--runtime", required=True)
    s.add_argument("--version", required=True)
    s.add_argument("--sequence", type=int, required=True)
    s.add_argument("--sign-key", action="append", required=True)
    s.add_argument("--valid-days", type=int, default=90)
    s.add_argument("--out", required=True)
    s.set_defaults(func=cmd_sign_release)

    v = sub.add_parser("verify", help="Verify trust root chain, signed release envelope, and artifact hash")
    v.add_argument("--root", required=True)
    v.add_argument("--next-root", action="append", default=[])
    v.add_argument("--release", default="")
    v.add_argument("--artifact", default="")
    v.set_defaults(func=cmd_verify)
    return p


def main(argv: Sequence[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)
    return args.func(args)


if __name__ == "__main__":
    sys.exit(main())
