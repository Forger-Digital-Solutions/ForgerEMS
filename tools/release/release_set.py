#!/usr/bin/env python3
"""Decide whether a folder of files may be released, and describe it.

    release_set.py assemble DIR --tag v1.3.1 --windows DIR --linux DIR
    release_set.py verify DIR --tag v1.3.1 [--commit SHA]
    release_set.py manifest DIR --tag v1.3.1 --commit SHA --notes docs/RELEASE_NOTES_v1.3.1.md

`verify` exits 1 and lists every problem. A release needs both the Windows and the Linux
files; there is no option to leave a platform out. `manifest` verifies, then writes
release-manifest.json, which the website records releases from.
"""
import argparse
import hashlib
import json
import re
import shutil
import sys
from pathlib import Path

MANIFEST = "release-manifest.json"
TAG = re.compile(r"v(\d+\.\d+\.\d+)(-(?:preview|beta|rc)\.\d+)?")


def packages(core):
    """name, platform, kind, checksum file"""
    return [
        (f"ForgerEMS-Setup-v{core}.exe", "windows", "installer", "CHECKSUMS.sha256"),
        (f"ForgerEMS-v{core}.zip", "windows", "portable", "CHECKSUMS.sha256"),
        ("release.json", "windows", "metadata", "CHECKSUMS.sha256"),
        (f"ForgerEMS-v{core}-x86_64.AppImage", "linux", "appimage", "CHECKSUMS-linux.sha256"),
        (f"forgerems_{core}_amd64.deb", "linux", "deb", "CHECKSUMS-linux.sha256"),
        (f"ForgerEMS-v{core}-linux-x64.tar.gz", "linux", "tar", "CHECKSUMS-linux.sha256"),
    ]


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def read_checksums(path):
    entries = {}
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        match = re.fullmatch(r"([0-9A-Fa-f]{64})\s+\*?(.+?)\s*", line)
        if match:
            entries[match[2]] = match[1].lower()
    return entries


def present(path):
    return path.is_file() and path.stat().st_size > 0


def required_files(core):
    return [name for name, *_ in packages(core)] + ["CHECKSUMS.sha256", "CHECKSUMS-linux.sha256", "DOWNLOAD_BETA.txt"]


def assemble(folder, tag, windows, linux):
    """Copy exactly the release files out of the two build outputs. Returns what was missing."""
    match = TAG.fullmatch(tag)
    if not match:
        return [f"'{tag}' is not a release tag"]
    folder.mkdir(parents=True, exist_ok=True)
    linux_names = {name for name, platform, *_ in packages(match[1]) if platform == "linux"}
    linux_names.add("CHECKSUMS-linux.sha256")
    problems = []
    for name in required_files(match[1]):
        source = (linux if name in linux_names else windows) / name
        if source.is_file():
            shutil.copy2(source, folder / name)
        else:
            problems.append(f"{name} was not built")
    return problems


def verify(folder, tag, commit=None):
    """Returns the list of problems; empty means the set is releasable."""
    match = TAG.fullmatch(tag)
    if not match:
        return [f"'{tag}' is not a release tag such as v1.3.1 or v1.4.0-preview.1"]
    core, version = match[1], tag[1:]
    problems = []

    required = required_files(core)
    problems += [f"{name} is missing or empty" for name in required if not present(folder / name)]

    listed = {}
    for checksum_file in ("CHECKSUMS.sha256", "CHECKSUMS-linux.sha256"):
        if not present(folder / checksum_file):
            continue
        entries = listed[checksum_file] = read_checksums(folder / checksum_file)
        for name, expected in entries.items():
            path = folder / name
            if Path(name).name != name or not path.is_file():
                problems.append(f"{checksum_file} lists {name}, which is not in the set")
            elif sha256(path) != expected:
                problems.append(f"{name} does not match {checksum_file}")
    for name, _, _, checksum_file in packages(core):
        if checksum_file in listed and name not in listed[checksum_file]:
            problems.append(f"{checksum_file} does not list {name}")

    if present(folder / "release.json"):
        metadata = json.loads((folder / "release.json").read_text(encoding="utf-8-sig"))
        if metadata.get("version") != version:
            problems.append(
                f"release.json says version {metadata.get('version')!r}; installed copies require {version!r}")
        if metadata.get("runtime") != "win-x64":
            problems.append(f"release.json runtime is {metadata.get('runtime')!r}, not 'win-x64'")
        if commit and metadata.get("sourceHead") != commit:
            problems.append(f"release.json was built from {metadata.get('sourceHead')}, not {commit}")

    # The in-app updater offers any .zip or .exe on a release.
    for path in sorted(folder.iterdir()):
        if path.suffix.lower() in (".exe", ".zip", ".msi", ".deb", ".appimage", ".gz") and path.name not in required:
            problems.append(f"unexpected program file {path.name}")

    manifest_path = folder / MANIFEST
    if manifest_path.is_file():
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        if commit and manifest.get("commit") != commit:
            problems.append(f"{MANIFEST} names commit {manifest.get('commit')}, not {commit}")
        if manifest.get("tag") != tag:
            problems.append(f"{MANIFEST} is for {manifest.get('tag')!r}, not {tag!r}")
        described = {asset["name"]: asset for asset in manifest.get("assets", [])}
        for name, *_ in packages(core):
            asset = described.get(name)
            path = folder / name
            if asset is None:
                problems.append(f"{MANIFEST} does not describe {name}")
            elif path.is_file() and (asset["sha256"] != sha256(path) or asset["size"] != path.stat().st_size):
                problems.append(f"{MANIFEST} disagrees with the file {name}")

    return problems


def plain(markdown):
    """One line of text without the Markdown used in our release notes."""
    text = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", markdown)
    return " ".join(re.sub(r"[*`]", "", text).split())


def read_notes(path):
    """The first paragraph is the summary; the bullets under '## Known limits' the limitations."""
    text = path.read_text(encoding="utf-8").replace("\r\n", "\n")
    blocks = [block.strip() for block in re.split(r"\n\s*\n", text)]
    summary = next((plain(b) for b in blocks if b and not b.startswith(("#", ">", "-"))), "")
    section = re.search(r"^## Known limits\n(.*?)(?=^## |\Z)", text, re.M | re.S)
    limits = []
    if section:
        for item in re.split(r"^- ", section[1], flags=re.M)[1:]:
            limits.append(plain(item))
    if not summary or not limits:
        raise SystemExit(f"{path}: needs a summary paragraph and a '## Known limits' list")
    return summary, limits


def write_manifest(folder, tag, commit, notes):
    version, core = tag[1:], TAG.fullmatch(tag)[1]
    summary, limits = read_notes(notes)
    signed = json.loads((folder / "release.json").read_text(encoding="utf-8-sig")).get("signed") is True
    files = [(name, platform, kind) for name, platform, kind, _ in packages(core)]
    files += [("CHECKSUMS.sha256", "windows", "checksums"), ("CHECKSUMS-linux.sha256", "linux", "checksums")]
    manifest = {
        "schema": 1,
        "product": "ForgerEMS",
        "tag": tag,
        "version": version,
        "channel": "preview" if "-" in version else "stable",
        "commit": commit,
        "codeSigning": {"windows": "authenticode" if signed else "unsigned", "linux": "unsigned"},
        "summary": summary,
        "knownLimitations": limits,
        "assets": [
            {"name": name, "platform": platform, "kind": kind,
             "size": (folder / name).stat().st_size, "sha256": sha256(folder / name)}
            for name, platform, kind in files
        ],
    }
    (folder / MANIFEST).write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    for name in ("assemble", "verify", "manifest"):
        command = commands.add_parser(name)
        command.add_argument("folder", type=Path)
        command.add_argument("--tag", required=True)
        command.add_argument("--commit", required=name == "manifest")
        if name == "manifest":
            command.add_argument("--notes", type=Path, required=True)
        if name == "assemble":
            command.add_argument("--windows", type=Path, required=True)
            command.add_argument("--linux", type=Path, required=True)
    args = parser.parse_args()

    if args.command == "manifest":
        (args.folder / MANIFEST).unlink(missing_ok=True)
    if args.command == "assemble":
        problems = assemble(args.folder, args.tag, args.windows, args.linux)
    else:
        problems = verify(args.folder, args.tag, args.commit)
    if problems:
        print(f"NOT RELEASABLE ({len(problems)} problem(s)):", file=sys.stderr)
        for problem in problems:
            print(f"  - {problem}", file=sys.stderr)
        return 1
    if args.command == "manifest":
        write_manifest(args.folder, args.tag, args.commit, args.notes)
        print(f"wrote {args.folder / MANIFEST}")
    elif args.command == "verify":
        print(f"release set for {args.tag} is complete and consistent")
    else:
        print(f"assembled {args.folder}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
