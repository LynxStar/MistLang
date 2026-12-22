#!/usr/bin/env python3
"""Recompute the bundle from Git blobs only, in an empty scratch directory.

  readback.py <checkpoint>

Every bundle file must be tracked and readable with git show at the checkpoint; every gzip must
decompress; analysis.json.gz, tables.json.gz and NUMBERS.md regenerated from the read-back
rows.json.gz and source-audit.json must equal the committed bytes.
"""
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile

BUNDLE = "tools/test-ledger/results/3f4ac15e-bc95a5b9"
SHARED = ["tools/test-ledger/profile_codec.py", "tools/test-ledger/profile_extract.py"]


def sha(data):
    return hashlib.sha256(data).hexdigest()


def main():
    checkpoint = sys.argv[1]
    repo = Path(subprocess.check_output(["git", "rev-parse", "--show-toplevel"], text=True).strip())
    paths = subprocess.check_output(["git", "ls-tree", "-r", "--name-only", checkpoint, BUNDLE], text=True, cwd=repo).splitlines() + SHARED
    files = []
    with tempfile.TemporaryDirectory(prefix="mist3042-readback-") as temporary:
        root = Path(temporary)
        for path in paths:
            subprocess.run(["git", "ls-files", "--error-unmatch", path], check=True, stdout=subprocess.DEVNULL, cwd=repo)
            data = subprocess.check_output(["git", "show", f"{checkpoint}:{path}"], cwd=repo)
            (root / path).parent.mkdir(parents=True, exist_ok=True)
            (root / path).write_bytes(data)
            files.append({"path": path, "bytes": len(data), "sha256": sha(data),
                          "gunzip_bytes": len(gzip.decompress(data)) if path.endswith(".gz") else None})
        bundle = root / BUNDLE
        scratch = root / "recomputed"
        scratch.mkdir()
        subprocess.run([sys.executable, str(bundle / "critical_path.py"), str(bundle / "rows.json.gz"), str(bundle / "source-audit.json"),
                        str(scratch / "analysis.json.gz"), str(scratch / "tables.json.gz")], check=True, stdout=subprocess.DEVNULL, cwd=root)
        subprocess.run([sys.executable, str(bundle / "render_numbers.py"), str(scratch / "analysis.json.gz"), str(scratch / "NUMBERS.md")],
                       check=True, cwd=root)
        same = {name: (scratch / name).read_bytes() == (bundle / name).read_bytes() for name in ("analysis.json.gz", "tables.json.gz", "NUMBERS.md")}
        rows_sha = sha((bundle / "rows.json.gz").read_bytes())
        validation = json.loads((bundle / "rows-validation.json").read_text())
        cross = json.loads((bundle / "cross-check.json").read_text())
        analysis = json.loads(gzip.decompress((scratch / "analysis.json.gz").read_bytes()))
        result = {"checkpoint": subprocess.check_output(["git", "rev-parse", checkpoint], text=True, cwd=repo).strip(),
                  "files": files, "total_bundle_bytes": sum(f["bytes"] for f in files if f["path"].startswith(BUNDLE)),
                  "recomputed_equals_committed": same,
                  "validation_names_these_rows": validation["rows_file"]["sha256"] == rows_sha and validation["validated_against_raw"],
                  "cross_check_names_these_rows": cross["this_projection"]["sha256"] == rows_sha and cross["all_equal"],
                  "analysis_names_these_inputs": analysis["inputs"] == {"rows": rows_sha, "source_audit": sha((bundle / "source-audit.json").read_bytes())},
                  "strata": {k: {x: v[x] for x in ("valid_samples", "median_seconds", "min_seconds", "max_seconds")} for k, v in analysis["strata"].items()},
                  "populations_match": all(r["matches_first"] for r in analysis["population_reconciliation"])}
        ok = all(same.values()) and result["validation_names_these_rows"] and result["cross_check_names_these_rows"] and result["analysis_names_these_inputs"]
        result["readback_passed"] = ok
        print(json.dumps(result, indent=1))
        raise SystemExit(0 if ok else 1)


if __name__ == "__main__":
    main()
