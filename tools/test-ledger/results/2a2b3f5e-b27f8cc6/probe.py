#!/usr/bin/env python3
"""Apply, restore or check the MIST-3044 temporary probe. usage: probe.py apply|restore|status

The probe is probe.patch.gz beside this file (gzip of a unified diff; its identity is the SHA-256 of the decompressed text): one new file, Source/Mist/ProgramModel/Construction/M3044Probe.cs, and
marks in ProgramModelBuilder.cs. status prints "applied" or "absent" and fails on anything else.
"""
import gzip
import hashlib
import pathlib
import subprocess
import sys

here = pathlib.Path(__file__).resolve().parent
repo = here.parents[3]
PATCH = gzip.decompress((here / "probe.patch.gz").read_bytes())
FILES = ["Source/Mist/ProgramModel/Construction/M3044Probe.cs", "Source/Mist/ProgramModel/Construction/ProgramModelBuilder.cs"]


def git(*argv, check=True, data=None):
    if data is not None:
        return subprocess.run(["git", *argv], cwd=repo, capture_output=True, input=data, check=check)
    return subprocess.run(["git", *argv], cwd=repo, capture_output=True, text=True, check=check)


def state():
    dirty = [line[3:] for line in git("status", "--porcelain", "--", "Source", "Test", "samples", "Mist.slnx").stdout.splitlines()]
    storm = git("-C", "Source/Storm.SourceGenerator", "status", "--porcelain").stdout
    if not dirty and not storm:
        return "absent"
    if sorted(dirty) == sorted(FILES) and not storm and git("apply", "-R", "--check", "-", check=False, data=PATCH).returncode == 0:
        return "applied"
    raise SystemExit(f"unexpected tree state: {dirty!r} {storm!r}")


def main():
    action = sys.argv[1]
    if action == "apply":
        if state() != "absent":
            raise SystemExit("probe already applied")
        git("apply", "-", data=PATCH)
    elif action == "restore":
        if state() == "applied":
            git("apply", "-R", "-", data=PATCH)
        if state() != "absent":
            raise SystemExit("restore failed")
    print(state(), "patch sha256", hashlib.sha256(PATCH).hexdigest())


if __name__ == "__main__":
    main()
