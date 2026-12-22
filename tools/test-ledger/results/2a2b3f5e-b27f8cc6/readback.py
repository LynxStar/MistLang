#!/usr/bin/env python3
"""Git readback for the MIST-3044 bundle. usage: readback.py [<checkpoint>]

For every tracked bundle file: `git ls-files --error-unmatch`, `git show <checkpoint>:<path>`, size and SHA-256, gzip mtime 0 and
decompression for *.gz. Then analyze.py runs with --git <checkpoint> into a temporary directory and its results.json and TABLES.md
are compared byte for byte with the committed ones. Also reports the Source and Test tree identities against the starting commit.
"""
import gzip
import hashlib
import json
import pathlib
import subprocess
import sys
import tempfile

sys.dont_write_bytecode = True
here = pathlib.Path(__file__).resolve().parent
repo = here.parents[3]
bundle = str(here.relative_to(repo))
START = "2a2b3f5ed8f06f2bf7184ba25d47defcfc34194f"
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
    subprocess.run([sys.executable, str(here / "analyze.py"), "--git", commit, "--out", scratch], cwd=repo, check=True, capture_output=True)
    recomputed = json.loads((pathlib.Path(scratch) / "results.json").read_text())
    tables = (pathlib.Path(scratch) / "TABLES.md").read_bytes()
committed = json.loads(git("show", f"{commit}:{bundle}/results.json"))
recomputed.pop("inputs_from")
committed.pop("inputs_from")
trees = {name: [git("rev-parse", f"{START}:{name}").decode().strip(), git("rev-parse", f"{commit}:{name}").decode().strip()] for name in ("Source", "Test", "samples", "Mist.slnx")}
tracked_raw = git("ls-files", "--", "TestResults").decode().split()
report = {"checkpoint": commit, "files": len(files), "bytes": sum(f["bytes"] for f in files),
          "all_gzip_mtime_zero": all(f.get("gzip_mtime_zero", True) for f in files),
          "results_recomputed_from_git_equal_committed": recomputed == committed,
          "tables_regenerated_equal_committed": tables == git("show", f"{commit}:{bundle}/TABLES.md"),
          "tracked_files_under_TestResults": len(tracked_raw),
          "source_test_trees_equal_start": {name: pair[0] == pair[1] for name, pair in trees.items()}, "tree_ids": trees,
          "working_tree_status": git("status", "--porcelain").decode().splitlines(),
          "scripts_match_working_tree": all(hashlib.sha256((repo / f["path"]).read_bytes()).hexdigest() == f["sha256"] for f in files if f["path"].endswith(".py")),
          "file_list": files}
print(json.dumps(report, indent=1))
ok = (report["all_gzip_mtime_zero"] and report["results_recomputed_from_git_equal_committed"] and report["tables_regenerated_equal_committed"]
      and not tracked_raw and report["scripts_match_working_tree"] and all(report["source_test_trees_equal_start"].values()))
raise SystemExit(0 if ok else 1)
