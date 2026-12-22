#!/usr/bin/env python3
"""Compare the mist3042-rows-1 projection with the accepted profile_extract.py projection, row for row.

  cross_check.py <rows.json.gz> <accepted-executions.json.gz> <cross-check.json>

The accepted output stays in ignored scratch (it is 7.5 MB for these eight attempts); this
records its size and hash and whether both extractors agree on every execution and definition.
"""
import gzip
import hashlib
import json
from pathlib import Path
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
from profile_codec import unpack
from profile_extract import expand
from normalize import decode_assembly, load, unfold


def main():
    mine = load(sys.argv[1])
    accepted_bytes = Path(sys.argv[2]).read_bytes()
    accepted = {a["label"]: a for a in unpack(expand(json.loads(gzip.decompress(accepted_bytes))))}
    report = []
    for attempt in mine["attempts"]:
        other = accepted[attempt["label"]]
        for assembly, theirs in zip(attempt["assemblies"], other["assemblies"]):
            rows = decode_assembly(assembly, mine["populations"])
            their_rows = [[r.get("testId"), r.get("testName"), r.get("outcome"), r.get("duration"), r.get("startTime"), r.get("endTime")]
                          for r, _ in theirs["results"]]
            definitions = unfold(mine["populations"][assembly["population"]]["definitions"])
            their_definitions = sorted(([d[1].get("id"), d[1].get("name")] + [next(([c[1].get("className"), c[1].get("name")] for c in d[3] if c[0] == "TestMethod"), [None, None])][0]
                                        for d in theirs["definitions"]), key=lambda row: json.dumps(row, ensure_ascii=True, separators=(",", ":"), sort_keys=True).encode())
            report.append({"label": attempt["label"], "trx": assembly["trx"], "rows": len(rows),
                           "rows_equal": rows == their_rows, "definitions_equal": definitions == their_definitions,
                           "counters_equal": assembly["counters"] == dict(sorted(theirs["counters"].items())),
                           "times_equal": assembly["times"] == dict(sorted(theirs["times"].items())),
                           "raw_sha256_equal": assembly["raw"]["sha256"] == theirs["raw"]["sha256"]})
    flags = ("rows_equal", "definitions_equal", "counters_equal", "times_equal", "raw_sha256_equal")
    result = {"schema": 1, "all_equal": all(row[flag] for row in report for flag in flags),
              "rows_compared": sum(row["rows"] for row in report), "assembly_attempts": len(report),
              "accepted_projection": {"script": "tools/test-ledger/profile_extract.py (unchanged)", "bytes": len(accepted_bytes),
                                      "sha256": hashlib.sha256(accepted_bytes).hexdigest(), "retained": False},
              "this_projection": {"bytes": Path(sys.argv[1]).stat().st_size,
                                  "sha256": hashlib.sha256(Path(sys.argv[1]).read_bytes()).hexdigest()},
              "comparisons": report}
    Path(sys.argv[3]).write_text(json.dumps(result, indent=1) + "\n")
    print(json.dumps({k: result[k] for k in ("all_equal", "rows_compared", "assembly_attempts")}))
    raise SystemExit(0 if result["all_equal"] else 1)


if __name__ == "__main__":
    main()
