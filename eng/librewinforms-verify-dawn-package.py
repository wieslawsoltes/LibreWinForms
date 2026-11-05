#!/usr/bin/env python3
"""Compare packed companion bytes with the already-qualified staged payload."""

import argparse
import hashlib
from pathlib import Path
import zipfile


PAYLOADS = tuple(
    f"{rid}/native/{name}"
    for rid in ("win-x64", "win-arm64")
    for name in ("progpu_dawn_system_warp.dll", "progpu-dawn-system-warp.json", "Dawn-LICENSE.txt")
)
PREFIX = "buildTransitive/runtimes/"


def verify(package, staged_root):
    # Source/receipt validation belongs to the pinned producer's staging verifier.
    # This boundary independently checks what NuGet actually emitted.
    with zipfile.ZipFile(package) as archive:
        members = archive.namelist()
        if len(members) != len(set(members)):
            raise ValueError("Duplicate package member")
        runtime = {name for name in members if name.startswith(PREFIX) and not name.endswith("/")}
        expected = {PREFIX + name for name in PAYLOADS}
        if runtime != expected:
            raise ValueError(f"Dawn runtime inventory differs: missing={sorted(expected - runtime)}, extra={sorted(runtime - expected)}")
        for name in PAYLOADS:
            source = Path(staged_root) / name
            if source.is_symlink() or not source.is_file():
                raise ValueError(f"Missing original staged payload: {name}")
            original = source.read_bytes()
            if not original or hashlib.sha256(original).digest() != hashlib.sha256(archive.read(PREFIX + name)).digest():
                raise ValueError(f"Packed Dawn payload differs from staged original: {name}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", required=True, type=Path)
    parser.add_argument("--staged-root", required=True, type=Path)
    args = parser.parse_args()
    verify(args.package, args.staged_root)
    print("Packed Dawn companion retains all six original staged files.")


if __name__ == "__main__":
    main()
