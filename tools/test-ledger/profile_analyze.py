#!/usr/bin/env python3
"""Recompute full-population developer-loop evidence using normalized inputs only."""
import argparse
from collections import Counter, defaultdict
import gzip
import hashlib
import json
from pathlib import Path
import statistics
import sys
sys.dont_write_bytecode = True

from profile_codec import ticks, duration_ticks, unpack, unpack_probes
from profile_extract import expand


def union(intervals):
    end = None
    total = 0
    for begin, finish in sorted(intervals):
        if end is None or begin > end:
            total += finish - begin
        elif finish > end:
            total += finish - end
        end = max(end, finish) if end is not None else finish
    return total


def concurrency(intervals):
    events = Counter()
    for begin, finish in intervals:
        events[begin] += 1
        events[finish] -= 1
    histogram = Counter()
    previous = None
    active = 0
    for tick, delta in sorted(events.items()):
        if previous is not None:
            histogram[active] += tick - previous
        active += delta
        previous = tick
    return {str(count): elapsed / 1e7 for count, elapsed in sorted(histogram.items())}


def identity(definition):
    method = next((c for c in definition[3] if c[0] == "TestMethod"), None)
    return (definition[1].get("name"), method[1].get("className") if method else None,
            method[1].get("name") if method else None)


def analyze(attempts):
    rows = []
    populations = []
    class_rows = []
    for attempt in attempts:
        population = Counter()
        outcomes = Counter()
        assemblies = []
        for assembly in attempt.get("assemblies", []):
            definitions = {d[1]["id"]: identity(d) for d in assembly["definitions"]}
            durations = []
            intervals = []
            classes = defaultdict(list)
            for result, _ in assembly["results"]:
                name, cls, method = definitions.get(result.get("testId"), (None, None, None))
                population[(assembly["assembly"], name, cls, method, result.get("testName"), result.get("outcome"))] += 1
                outcomes[result.get("outcome")] += 1
                duration = duration_ticks(result.get("duration", ""))
                begin, end = ticks(result.get("startTime", "")), ticks(result.get("endTime", ""))
                if duration is not None:
                    durations.append(duration)
                if begin and end:
                    intervals.append((begin[0], end[0]))
                classes[cls].append((duration, begin, end))
            for cls, executions in sorted(classes.items(), key=lambda pair: str(pair[0])):
                spans = [(begin[0], end[0]) for _, begin, end in executions if begin and end]
                class_rows.append({"attempt": attempt["label"], "assembly": assembly["assembly"], "class": cls,
                                   "executions": len(executions),
                                   "duration_work_seconds": sum(d for d, _, _ in executions if d is not None) / 1e7,
                                   "span_union_seconds": union(spans) / 1e7,
                                   "first_start": min((a for a, _ in spans), default=None),
                                   "last_finish": max((b for _, b in spans), default=None)})
            times = assembly["times"] or {}
            start, finish = ticks(times.get("start", "")), ticks(times.get("finish", ""))
            span = (finish[0] - start[0]) / 1e7 if start and finish else None
            ordered = sorted(durations)
            assemblies.append({"assembly": assembly["assembly"], "counters": assembly["counters"],
                               "definitions": len(assembly["definitions"]), "executions": len(assembly["results"]),
                               "span_seconds": span, "test_duration_work_seconds": sum(durations) / 1e7,
                               "test_interval_union_seconds": union(intervals) / 1e7,
                               "test_interval_concurrency_seconds": concurrency(intervals),
                               "outside_test_intervals_seconds": span - union(intervals) / 1e7 if span is not None else None,
                               "duration_quantiles_seconds": {str(q): ordered[min(int((len(ordered)-1)*q), len(ordered)-1)] / 1e7 for q in (.5, .9, .99, 1)} if ordered else {}})
        populations.append(population)
        canonical = sorted([list(key) + [count] for key, count in population.items()], key=lambda r: json.dumps(r))
        rows.append({k: attempt.get(k) for k in ("label", "stratum", "warmup", "instrumentation", "exit", "elapsed_seconds", "exclusion", "ledger", "build_reported_elapsed", "ledger_outcome", "missing_assemblies", "unexpected_assemblies", "component_timings")} | {
            "assemblies": assemblies, "outcomes": dict(outcomes), "executions": sum(outcomes.values()),
            "population_outcome_sha256": hashlib.sha256(json.dumps(canonical, separators=(",", ":")).encode()).hexdigest()})
    summaries = {}
    for stratum in ("build-inclusive", "test-only"):
        valid = [r["elapsed_seconds"] for r in rows if r["stratum"] == stratum and not r["warmup"] and not r["exclusion"] and r["instrumentation"] == "none"]
        summaries[stratum] = {"samples": len(valid), "ordered_seconds": valid,
                              "median_seconds": statistics.median(valid) if valid else None,
                              "min_seconds": min(valid) if valid else None, "max_seconds": max(valid) if valid else None,
                              "range_seconds": max(valid) - min(valid) if valid else None}
    reconciliation = [{"attempt": attempt["label"], "matches_first_population_and_outcomes": population == populations[0],
                       "added": [[list(k), v] for k, v in (population - populations[0]).items()],
                       "removed": [[list(k), v] for k, v in (populations[0] - population).items()]}
                      for attempt, population in zip(attempts, populations)]
    return {"schema": 1, "strata": summaries, "attempts": rows, "population_reconciliation": reconciliation,
            "all_class_spans": class_rows}


def attribution(probes):
    sites = defaultdict(lambda: {"count": 0, "inclusive_ticks": 0, "exclusive_ticks": 0, "global_allocation_delta_sum": 0})
    processes = []
    metrics = defaultdict(list)
    spawns = []
    for probe in probes:
        rows = [row for row in probe["rows"] if isinstance(row[0], int)]
        by_id = {row[0]: row for row in rows}
        child_intervals = defaultdict(list)
        for row in rows:
            if row[1] in by_id:
                parent = by_id[row[1]]
                child_intervals[row[1]].append((max(row[4], parent[4]), min(row[5], parent[5])))
        for row in rows:
            item = sites[(probe["assembly"], row[2])]
            item["count"] += 1
            item["inclusive_ticks"] += row[5] - row[4]
            item["exclusive_ticks"] += row[5] - row[4] - union([(a, b) for a, b in child_intervals[row[0]] if a < b])
            item["global_allocation_delta_sum"] += row[6]
        for row in probe["rows"]:
            if row[0] == "metric":
                metrics[row[2]].append({"assembly": probe["assembly"], "pid": probe["pid"], "scope": row[1], "values": row[3]})
            elif row[0] == "spawn":
                spawns.append({"assembly": probe["assembly"], "pid": probe["pid"], "row": row})
        processes.append({k: probe[k] for k in probe if k != "rows"} | {"spans": len(rows), "events": len(probe["rows"]),
                          "span_union_seconds": union([(r[4], r[5]) for r in rows]) / probe["frequency"],
                          "instrumented_lifetime_seconds": (probe["finish"] - probe["epoch"]) / probe["frequency"]})
    frequencies = {probe["frequency"] for probe in probes}
    assert len(frequencies) == 1
    frequency = next(iter(frequencies))
    site_rows = []
    for (assembly, site), item in sorted(sites.items()):
        site_rows.append({"assembly": assembly, "site": site, **item,
                          "inclusive_seconds": item["inclusive_ticks"] / frequency,
                          "exclusive_seconds_within_assembly": item["exclusive_ticks"] / frequency})
    distinct = {}
    for process in processes:
        if process["pid"] not in distinct or process["finish"] > distinct[process["pid"]]["finish"]:
            distinct[process["pid"]] = process
    totals = {"processes": len(distinct), "allocated_bytes": sum(p["allocated"] for p in distinct.values()),
              "gc_collections": [sum(p["gc"][generation] for p in distinct.values()) for generation in range(3)],
              "gc_pause_seconds": sum(p["pauseTicks"] for p in distinct.values()) / 1e7,
              "cpu_seconds": sum(p["cpuTicks"] for p in distinct.values()) / 1e7}
    return {"schema": 1, "frequency": frequency, "processes": processes,
            "distinct_process_snapshots": sorted(distinct.values(), key=lambda p: p["pid"]),
            "distinct_process_totals": totals, "all_sites": site_rows,
            "all_metrics": dict(metrics), "all_spawns": spawns,
            "limits": "Exclusive totals subtract recorded direct-child interval unions within each assembly only. Cross-assembly parentage is not linked. Global allocation deltas overlap concurrent scopes; only process totals are additive for distinct processes. TRX and source spans include GC/waits and cannot be summed as savings."}


def counter_attribution(group):
    frequency = group["frequency"]
    sites = []
    for assembly, site, count, inclusive, children, allocated in group["site_counters"]:
        sites.append({"assembly": assembly, "site": site, "count": count, "inclusive_ticks": inclusive,
                      "exclusive_ticks": inclusive - children, "global_allocation_delta_sum": allocated,
                      "inclusive_seconds": inclusive / frequency,
                      "exclusive_seconds_within_assembly": (inclusive - children) / frequency})
    processes = []
    for original in group["process_counters"]:
        process = dict(original)
        process["span_union_seconds"] = process.pop("span_union_ticks") / frequency
        process["instrumented_lifetime_seconds"] = (process["finish"] - process["epoch"]) / frequency
        processes.append(process)
    distinct = {}
    for process in processes:
        if process["pid"] not in distinct or process["finish"] > distinct[process["pid"]]["finish"]:
            distinct[process["pid"]] = process
    totals = {"processes": len(distinct), "allocated_bytes": sum(p["allocated"] for p in distinct.values()),
              "gc_collections": [sum(p["gc"][i] for p in distinct.values()) for i in range(3)],
              "gc_pause_seconds": sum(p["pauseTicks"] for p in distinct.values()) / 1e7,
              "cpu_seconds": sum(p["cpuTicks"] for p in distinct.values()) / 1e7}
    return {"schema": 1, "frequency": frequency, "processes": processes,
            "distinct_process_snapshots": sorted(distinct.values(), key=lambda p: p["pid"]),
            "distinct_process_totals": totals, "all_sites": sites, "all_metrics": group["metrics"],
            "all_spawns": group["spawns"],
            "limits": "Source counters retain all sites and aggregate timing contributions. Per-call source timelines remain raw diagnostics; complete test-case timelines remain retained. Counter child unions are within assembly; cross-assembly costs and concurrent allocations overlap. No per-call source distribution is claimed."}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("inputs", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--probes", type=Path)
    args = parser.parse_args()
    inputs = unpack(expand(json.loads(gzip.decompress(args.inputs.read_bytes()))))
    result = analyze(inputs)
    if args.probes:
        package = json.loads(gzip.decompress(args.probes.read_bytes()))
        if isinstance(package, dict) and package.get("counter_schema") == 1:
            result["attribution_by_attempt"] = {label: counter_attribution(values) for label, values in package["groups"].items()}
        else:
            probes = unpack_probes(package)
            groups = defaultdict(list)
            for probe in probes:
                groups[probe.get("attempt", "unspecified")].append(probe)
            result["attribution_by_attempt"] = {label: attribution(values) for label, values in groups.items()}
        result["attribution"] = result["attribution_by_attempt"].get("probe-active-v3", result["attribution_by_attempt"].get("probe-active-v2", next(iter(result["attribution_by_attempt"].values()))))
    args.output.write_text(json.dumps(result, indent=2) + "\n")
    print(json.dumps({"strata": result["strata"], "attempts": len(inputs),
                      "matching_populations": all(r["matches_first_population_and_outcomes"] for r in result["population_reconciliation"])}, indent=2))


if __name__ == "__main__":
    main()
