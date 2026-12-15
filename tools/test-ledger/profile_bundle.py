#!/usr/bin/env python3
"""Retain complete attribution inputs and provenance after all timing has ended."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import sys
sys.dont_write_bytecode = True

from profile_codec import pack_probes, unpack_probes
from profile_extract import write_gzip

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("bundle", type=Path)
args = parser.parse_args()
repo = Path(__file__).resolve().parents[2]
scratch = repo / "TestResults/profile"
args.bundle.mkdir(parents=True, exist_ok=True)


def provenance(path):
    return {"path": str(path.relative_to(repo)), "bytes": path.stat().st_size,
            "sha256": hashlib.sha256(path.read_bytes()).hexdigest()}


groups = {}
invalid = []
for label, folder in (("probe-active", "probe-active"), ("probe-active-v2", "probe-active-v2"), ("probe-active-v3", "probe-active-v3"), ("smoke", "probe-smoke")):
    for path in sorted((scratch / folder).glob("*.json")):
        try:
            value = json.loads(path.read_text())
        except json.JSONDecodeError as error:
            invalid.append({"attempt": label, "raw": provenance(path), "error": str(error)})
            continue
        key = (label, value["pid"], value["assembly"])
        snapshot = {k: v for k, v in value.items() if k != "rows"}
        if key not in groups:
            groups[key] = {**snapshot, "attempt": label, "raw": [], "snapshots": [], "rows": []}
        merged = groups[key]
        if value["finish"] >= merged["finish"]:
            merged.update(snapshot)
        merged["raw"].append(provenance(path))
        merged["snapshots"].append(snapshot)
        merged["rows"].extend(value["rows"])
probes = list(groups.values())
packed = pack_probes(probes)
assert unpack_probes(packed) == probes
event_path = scratch / "normalized-attribution-events.json.gz"
inventory = [write_gzip(event_path, packed)]
assert unpack_probes(json.loads(gzip.decompress(event_path.read_bytes()))) == probes
validation = {"schema": 1, "exact_probe_roundtrip": True, "invalid_probe_files": invalid,
              "probes": [{"attempt": p["attempt"], "assembly": p["assembly"], "pid": p["pid"],
                           "observations": len(p["rows"]), "raw": p["raw"],
                           "recorded_matches": p.get("recorded") == len(p["rows"]) if "recorded" in p else None,
                           "scope_completion_matches": p.get("startedScopes") == sum(isinstance(row[0], int) for row in p["rows"]) if "startedScopes" in p else None,
                           "pending": p.get("pending"), "parts": [snapshot.get("part") for snapshot in p["snapshots"]]} for p in probes]}
inventory.append(write_gzip(args.bundle / "attribution-validation.json.gz", validation))
instrumentation = scratch / "instrumentation"
for source, target in (("sites.json", "sites.json.gz"), ("patch.json", "instrumentation-patch.json.gz")):
    inventory.append(write_gzip(args.bundle / target, json.loads((instrumentation / source).read_text())))

baseline = json.loads((scratch / "setup/manifest.json").read_text())
original = {row["path"]: row for row in baseline["binary_and_runtime_inputs"]}
snapshots = {}
for name in ("manifest.json", "manifest-v2.json", "manifest-v3.json"):
    path = instrumentation / name
    if path.exists():
        capture = json.loads(path.read_text())
        snapshots[name] = {"raw": provenance(path), "helpers": capture["helpers"],
                           "changes_from_baseline": [row for row in capture["inputs"] if row["sha256"] != original[row["path"]]["sha256"]],
                           "unchanged_files": sum(row["sha256"] == original[row["path"]]["sha256"] for row in capture["inputs"])}
manifest = {"schema": 1, "baseline": baseline, "probe_binary_snapshots": snapshots,
            "baseline_binary_recheck": json.loads((scratch / "setup/baseline-input-recheck.json").read_text())}
restored = scratch / "restored-input-recheck.json"
if restored.exists():
    manifest["restored_binary_recheck"] = json.loads(restored.read_text())
inventory.append(write_gzip(args.bundle / "manifest.json.gz", manifest))

builds = []
for path in sorted(scratch.glob("instrumentation*/build*.log")):
    builds.append({"raw": provenance(path), "text": path.read_text()})
smoke = json.loads((scratch / "cli-smoke-transcript.json").read_text())
smoke["inputs"] = {str(path.relative_to(repo)): path.read_text() for path in sorted((scratch / "cli-smoke").glob("*")) if path.is_file()}
old_helper = scratch / "instrumentation-failed-v5/M2459_Mist.cs"
setup = {"schema": 1, "builds": builds, "smoke": smoke,
         "failed_logger_source": old_helper.read_text() if old_helper.exists() else None,
         "source_process_sites": (scratch / "setup/process-audit.txt").read_text(),
         "property_settings": (scratch / "setup/property-settings.txt").read_text()}
inventory.append(write_gzip(args.bundle / "probe-setup.json.gz", setup))
checks = []
for name in ("restored-build.log", "format.log"):
    path = scratch / name
    if path.exists():
        checks.append({"raw": provenance(path), "text": path.read_text()})
inventory.append(write_gzip(args.bundle / "verification.json.gz", {"schema": 1, "checks": checks}))
print(json.dumps({"files": inventory, "probe_files": len(probes), "observations": sum(len(p["rows"]) for p in probes)}, indent=2))
