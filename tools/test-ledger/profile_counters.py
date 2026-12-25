#!/usr/bin/env python3
"""Normalize every site's measured counters and every metric/snapshot; omit raw call timelines."""
import argparse
import copy
import gzip
import hashlib
import json
from pathlib import Path
import sys
sys.dont_write_bytecode = True
from profile_codec import un_numbers
from profile_extract import write_gzip

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("events", type=Path)
parser.add_argument("analysis", type=Path)
parser.add_argument("output", type=Path)
args = parser.parse_args()
events = json.loads(gzip.decompress(args.events.read_bytes()))
analysis = json.loads(args.analysis.read_text())
owner_times = {}
for process in events["processes"]:
    wanted = {row[1] for row in process["other_rows"] if row[0] == "metric"}
    if not wanted:
        continue
    ids = un_numbers(process["scope_columns"][0])
    elapsed = un_numbers(process["scope_columns"][5])
    for identifier, duration in zip(ids, elapsed):
        if identifier in wanted:
            owner_times[(process["attempt"], process["pid"], process["assembly"], identifier)] = duration

groups = {}
for label, original in analysis["attribution_by_attempt"].items():
    metrics = copy.deepcopy(original["all_metrics"])
    for rows in metrics.values():
        for row in rows:
            key = (label, row["pid"], row["assembly"], row["scope"])
            if key in owner_times:
                row["owner_elapsed_ticks"] = owner_times[key]
    processes = copy.deepcopy(original["processes"])
    frequency = original["frequency"]
    for process in processes:
        process["span_union_ticks"] = round(process.pop("span_union_seconds") * frequency)
        del process["instrumented_lifetime_seconds"]
    counters = [[row["assembly"], row["site"], row["count"], row["inclusive_ticks"],
                 row["inclusive_ticks"] - row["exclusive_ticks"], row["global_allocation_delta_sum"]]
                for row in original["all_sites"]]
    assert sum(row[2] for row in counters) == sum(process["spans"] for process in processes)
    groups[label] = {"frequency": frequency, "site_counters": counters, "process_counters": processes,
                     "metrics": metrics, "spawns": original["all_spawns"]}
    for counter, expected in zip(counters, original["all_sites"]):
        assert counter[2] == expected["count"]
        assert counter[3] == expected["inclusive_ticks"]
        assert counter[3] - counter[4] == expected["exclusive_ticks"]
        assert counter[5] == expected["global_allocation_delta_sum"]

result = {"counter_schema": 1, "groups": groups,
          "validation": {"all_sites_all_counter_fields_exact": True, "all_metrics_retained": True,
                         "all_spawns_retained": True, "all_gc_process_snapshots_retained": True,
                         "counter_count_equals_observed_scope_count": True,
                         "scope_event_input_sha256": hashlib.sha256(args.events.read_bytes()).hexdigest(),
                         "full_analysis_sha256": hashlib.sha256(args.analysis.read_bytes()).hexdigest(),
                         "extractor_sha256": hashlib.sha256(Path(__file__).read_bytes()).hexdigest()},
          "limits": "Per-call source timelines, parent IDs and per-call duration distributions are raw diagnostics, not durable inputs. Every site's full count/inclusive/child-union/allocation counters, every metric (with owner elapsed when available), spawn and process/GC snapshot are retained. Case execution timelines are retained separately in full. No per-call source distribution or individual-call-tree claim is made."}
print(json.dumps(write_gzip(args.output, result), indent=2))
