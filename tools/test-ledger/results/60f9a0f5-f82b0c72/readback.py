#!/usr/bin/env python3
"""Git readback for the MIST-3043 bundle. usage: readback.py [<checkpoint>]

For every tracked bundle file: `git ls-files --error-unmatch`, `git show <checkpoint>:<path>`, size and SHA-256,
gzip mtime 0 and decompression for *.gz. Then analyze.py is run with --git <checkpoint> and its output is compared
with the committed results.json.gz, and tables.py output with the committed TABLES.md.
"""
import gzip
import hashlib
import json
import pathlib
import subprocess
import sys
import tempfile

here = pathlib.Path(__file__).resolve().parent
repo = here.parents[3]
bundle = str(here.relative_to(repo))
checkpoint = sys.argv[1] if len(sys.argv) > 1 else "HEAD"
git = lambda *argv: subprocess.run(["git", *argv], cwd=repo, capture_output=True, check=True).stdout
commit = git("rev-parse", checkpoint).decode().strip()
files = []
for path in git("ls-tree", "-r", "--name-only", commit, bundle).decode().splitlines():
    git("ls-files", "--error-unmatch", path)
    data = git("show", f"{commit}:{path}")
    row = {"path": path, "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()}
    if path.endswith(".gz"):
        row["gzip_mtime_zero"] = data[4:8] == b"\0\0\0\0"
        row["uncompressed_bytes"] = len(gzip.decompress(data))
    files.append(row)
with tempfile.TemporaryDirectory() as scratch:
    out = pathlib.Path(scratch) / "results.json.gz"
    subprocess.run([sys.executable, str(here / "analyze.py"), "--git", commit, "--out", str(out)], cwd=repo, check=True)
    recomputed = json.loads(gzip.decompress(out.read_bytes()))
    committed = json.loads(gzip.decompress(git("show", f"{commit}:{bundle}/results.json.gz")))
    recomputed.pop("inputs_from")
    committed.pop("inputs_from")
    tables = subprocess.run([sys.executable, str(here / "tables.py"), str(out)], cwd=repo, capture_output=True, check=True).stdout
ignored = subprocess.run(["git", "ls-files", "--", "TestResults"], cwd=repo, capture_output=True, text=True).stdout.split()
report = {"checkpoint": commit, "files": len(files), "bytes": sum(f["bytes"] for f in files),
          "all_gzip_mtime_zero": all(f.get("gzip_mtime_zero", True) for f in files),
          "results_recomputed_from_git_equal_committed": recomputed == committed,
          "tables_regenerated_equal_committed": tables == git("show", f"{commit}:{bundle}/TABLES.md"),
          "tracked_files_under_TestResults": len(ignored),
          "scripts_match_working_tree": all(hashlib.sha256((repo / f["path"]).read_bytes()).hexdigest() == f["sha256"] for f in files if f["path"].endswith(".py")),
          "file_list": files}
print(json.dumps(report, indent=1))
ok = (report["all_gzip_mtime_zero"] and report["results_recomputed_from_git_equal_committed"] and report["tables_regenerated_equal_committed"]
      and not ignored and report["scripts_match_working_tree"])
raise SystemExit(0 if ok else 1)
