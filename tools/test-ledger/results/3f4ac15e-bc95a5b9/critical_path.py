#!/usr/bin/env python3
"""MIST-3042 analysis from committed inputs only: developer wait, critical path, wrapper residual.

  critical_path.py <rows.json.gz> <source-audit.json> <analysis.json> <tables.json.gz>

Reads nothing but the two named inputs. analysis.json holds every number the report quotes;
tables.json.gz holds the complete per-class, per-collection, concurrency and gap tables.
All spans are wall-clock seconds from TRX 100 ns stamps; "work" is summed TRX duration and is
never wall time.
"""
from collections import Counter, defaultdict
import gzip
import hashlib
import heapq
import json
from pathlib import Path
import random
import statistics
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
from profile_codec import ticks  # accepted codec, unchanged
from normalize import load, undeltas, unfold

T = 1e7
HISTORICAL = {"source": "2f66b1d1e3f758cd45e3281fde05699789ef8840", "task": "MIST-2459",
              "bundle": "tools/test-ledger/results/2f66b1d1-cea02fd4/",
              "median_seconds": {"build-inclusive": 112.371583, "test-only": 112.918118},
              "executions": 20982, "definitions": 20946}
TAIL_LEVELS = (1, 2, 4, 6, 9, 12)


def union_length(intervals):
    total, end = 0, None
    for begin, finish in sorted(intervals):
        if end is None or begin > end:
            total += finish - begin
            end = finish
        elif finish > end:
            total += finish - end
            end = finish
    return total


def sweep(intervals):
    """Piecewise-constant concurrency: [(from, to, active)] over closed-open tick ranges."""
    events = Counter()
    for begin, finish in intervals:
        if finish > begin:
            events[begin] += 1
            events[finish] -= 1
    pieces, active, previous = [], 0, None
    for tick in sorted(events):
        if previous is not None and tick > previous:
            pieces.append((previous, tick, active))
        active += events[tick]
        previous = tick
    return pieces


def makespan(works, limit):
    """Greedy list scheduling: each serial chain goes to the earliest free of `limit` workers."""
    free = [0] * limit
    heapq.heapify(free)
    end = 0
    for work in works:
        finish = heapq.heappop(free) + work
        end = max(end, finish)
        heapq.heappush(free, finish)
    return end


def schedule_model(parallel, limit, observed):
    """Replays class chains with their observed summed durations held fixed. A model, not a measurement:
    durations change with contention, so these are attribution aids and never speed predictions."""
    by_start = [c["work"] for c in sorted(parallel, key=lambda c: c["first_start"])]
    generator = random.Random(3042)
    shuffled = []
    for _ in range(500):
        order = by_start[:]
        generator.shuffle(order)
        shuffled.append(makespan(order, limit))
    shuffled.sort()
    replay = makespan(by_start, limit)
    return {"observed_parallel_phase_seconds": seconds(observed),
            "replay_in_observed_start_order_seconds": seconds(replay),
            "replay_minus_observed_seconds": seconds(replay - observed),
            "longest_first_order_seconds": seconds(makespan(sorted(by_start, reverse=True), limit)),
            "random_orders": 500, "random_seed": 3042,
            "random_order_seconds": {"min": seconds(shuffled[0]), "p10": seconds(shuffled[49]), "median": seconds(shuffled[249]),
                                     "p90": seconds(shuffled[449]), "max": seconds(shuffled[-1])}}


def seconds(value):
    return None if value is None else value / T


def stat(values):
    values = sorted(value for value in values if value is not None)
    return {"min": values[0], "median": statistics.median(values), "max": values[-1]} if values else {}


def decode(assembly, populations):
    definitions = unfold(populations[assembly["population"]]["definitions"])
    columns = assembly["columns"]
    count = assembly["results"]
    definition = undeltas(columns["definition"])
    start = [value + assembly["origin_ticks"] for value in undeltas(columns["start"])]
    outcome = columns["outcome"] if isinstance(columns["outcome"], list) else [columns["outcome"]] * count
    return [{"definition": definition[i], "id": definitions[definition[i]][0], "name": definitions[definition[i]][1],
             "class": definitions[definition[i]][2], "method": definitions[definition[i]][3],
             "outcome": assembly["outcomes"][outcome[i]], "duration": columns["duration"][i], "start": start[i],
             "end": start[i] + columns["duration"][i] + columns["end_residual"][i]} for i in range(count)]


def collection_map(audit_project):
    """Source-declared collections: full class name -> [collection argument, parallelisation disabled]."""
    disabled = {}
    for definition in audit_project["collection_definitions"]:
        constant = definition["arguments"].split(",")[0].strip()
        disabled[(definition["class"], constant)] = "DisableParallelization = true" in definition["arguments"]
    mapping = {}
    for usage in audit_project["collection_usages"]:
        owner, _, constant = usage["argument"].rpartition(".")
        flags = [flag for (cls, const), flag in disabled.items() if cls == owner or (not owner and const == constant)]
        mapping[usage["full_class"]] = [usage["argument"], bool(flags and flags[0])]
    return mapping


def analyze_assembly(assembly, populations, audit_project, limit):
    rows = decode(assembly, populations)
    name = populations[assembly["population"]]["storages"][0]
    times = {key: ticks(value)[0] for key, value in assembly["times"].items()}
    span = times["finish"] - times["start"]
    intervals = [(r["start"], r["end"]) for r in rows]
    first, last = min(a for a, _ in intervals), max(b for _, b in intervals)
    pieces = sweep(intervals)
    histogram = Counter()
    for begin, finish, active in pieces:
        histogram[active] += finish - begin
    idle = [(b, f) for b, f, active in pieces if active == 0]
    work = sum(r["duration"] for r in rows)
    interval_sum = sum(b - a for a, b in intervals)
    residuals = [r["end"] - r["start"] - r["duration"] for r in rows]

    explicit = collection_map(audit_project)
    by_class = defaultdict(list)
    for r in rows:
        by_class[r["class"]].append(r)
    classes = []
    for cls, members in by_class.items():
        spans = [(m["start"], m["end"]) for m in members]
        declared = explicit.get(cls)
        classes.append({"class": cls, "collection": declared[0] if declared else None,
                        "parallelisation_disabled": bool(declared and declared[1]),
                        "executions": len(members), "work": sum(m["duration"] for m in members),
                        "first_start": min(a for a, _ in spans) - times["start"],
                        "last_end": max(b for _, b in spans) - times["start"],
                        "interval_union": union_length(spans),
                        "max_internal_concurrency": max((active for _, _, active in sweep(spans)), default=0)})
    for c in classes:
        c["span"] = c["last_end"] - c["first_start"]
        c["gap_inside_span"] = c["span"] - c["interval_union"]

    collections = []
    for argument in sorted({c["collection"] for c in classes if c["collection"]}):
        members = [c for c in classes if c["collection"] == argument]
        names = {c["class"] for c in members}
        inside = [(r["start"], r["end"]) for r in rows if r["class"] in names]
        outside = [(r["start"], r["end"]) for r in rows if r["class"] not in names]
        begin, finish = min(a for a, _ in inside), max(b for _, b in inside)
        clipped = [(max(a, begin), min(b, finish)) for a, b in outside if b > begin and a < finish]
        collections.append({"collection": argument, "parallelisation_disabled": members[0]["parallelisation_disabled"],
                            "classes": sorted(names), "executions": sum(c["executions"] for c in members),
                            "work": sum(c["work"] for c in members), "first_start": begin - times["start"],
                            "last_end": finish - times["start"], "span": finish - begin,
                            "interval_union": union_length(inside),
                            "max_internal_concurrency": max((active for _, _, active in sweep(inside)), default=0),
                            "other_tests_running_inside_span": union_length(clipped)})
    unmatched = sorted(set(explicit) - set(by_class))

    parallel = [c for c in classes if not c["parallelisation_disabled"]]
    serial = [c for c in classes if c["parallelisation_disabled"]]
    parallel_end = max((c["last_end"] for c in parallel), default=0)
    serial_start = min((c["first_start"] for c in serial), default=None)
    serial_end = max((c["last_end"] for c in serial), default=None)
    parallel_work = sum(c["work"] for c in parallel)
    serial_work = sum(c["work"] for c in serial)
    longest = max(parallel, key=lambda c: c["work"])
    start_gap, end_gap = first - times["start"], times["finish"] - last
    floor_parallel = max(longest["work"], parallel_work / limit)
    tail = {}
    for level in TAIL_LEVELS + (limit,):
        reached = [finish for _, finish, active in pieces if active >= level]
        began = [begin for begin, _, active in pieces if active >= level]
        tail[str(level)] = {"first_reached_after_start": seconds(min(began) - times["start"]) if began else None,
                            "last_held_before_finish": seconds(times["finish"] - max(reached)) if reached else None}
    last_finishers = sorted(parallel, key=lambda c: -c["last_end"])[:10]

    def view(c):
        return {"class": c["class"], "collection": c["collection"], "executions": c["executions"],
                "work_seconds": seconds(c["work"]), "first_start_seconds": seconds(c["first_start"]),
                "last_end_seconds": seconds(c["last_end"]), "span_seconds": seconds(c["span"]),
                "gap_inside_span_seconds": seconds(c["gap_inside_span"]),
                "max_internal_concurrency": c["max_internal_concurrency"]}

    by_ordinal = sorted(rows, key=lambda r: r["end"])
    idle_rows = []
    for begin, finish in sorted(idle, key=lambda g: g[0] - g[1])[:20]:
        before = max((r for r in by_ordinal if r["end"] <= begin), key=lambda r: r["end"], default=None)
        after = min((r for r in rows if r["start"] >= finish), key=lambda r: r["start"], default=None)
        idle_rows.append({"offset_seconds": seconds(begin - times["start"]), "seconds": seconds(finish - begin),
                          "after_class": before["class"] if before else None, "before_class": after["class"] if after else None})
    summary = {
        "assembly": name, "trx": assembly["trx"], "definitions": len(populations[assembly["population"]]["definitions"]),
        "executions": len(rows), "outcomes": dict(sorted(Counter(r["outcome"] for r in rows).items())),
        "counters": assembly["counters"],
        "executions_per_definition": {str(k): v for k, v in sorted(Counter(Counter(r["id"] for r in rows).values()).items())},
        "run_start": assembly["times"]["start"], "run_finish": assembly["times"]["finish"],
        "start_ticks": times["start"], "finish_ticks": times["finish"],
        "creation_to_start_seconds": seconds(times["start"] - times["creation"]),
        "span_seconds": seconds(span), "work_seconds": seconds(work), "work_to_span_ratio": work / span,
        "interval_sum_seconds": seconds(interval_sum), "mean_concurrency_over_span": interval_sum / span,
        "interval_union_seconds": seconds(union_length(intervals)),
        "outside_intervals_seconds": seconds(span - union_length(intervals)),
        "start_gap_seconds": seconds(start_gap), "end_gap_seconds": seconds(end_gap),
        "idle_between_tests_seconds": seconds(sum(f - b for b, f in idle)), "idle_between_tests_count": len(idle),
        "largest_idle_gaps": idle_rows,
        "end_minus_start_minus_duration": {"sum_seconds": seconds(sum(residuals)), "min_seconds": seconds(min(residuals)),
                                           "max_seconds": seconds(max(residuals)), "nonzero_rows": sum(1 for v in residuals if v),
                                           "negative_rows": sum(1 for v in residuals if v < 0)},
        "configured_thread_limit": limit, "max_concurrency": max(histogram),
        "seconds_at_or_above_limit": seconds(sum(v for k, v in histogram.items() if k >= limit)),
        "seconds_above_limit": seconds(sum(v for k, v in histogram.items() if k > limit)),
        "seconds_at_or_below_half_limit": seconds(sum(v for k, v in histogram.items() if k <= limit // 2)),
        "seconds_at_one": seconds(histogram.get(1, 0)), "seconds_at_zero_between_tests": seconds(histogram.get(0, 0)),
        "concurrency_levels": tail,
        "classes": len(classes), "classes_with_internal_overlap": sum(1 for c in classes if c["max_internal_concurrency"] > 1),
        "declared_collections": [{k: (seconds(v) if k in ("work", "first_start", "last_end", "span", "interval_union", "other_tests_running_inside_span") else v)
                                  for k, v in c.items()} for c in collections],
        "declared_collection_classes_absent_from_trx": unmatched,
        "parallel_phase": {"classes": len(parallel), "work_seconds": seconds(parallel_work),
                           "ends_after_start_seconds": seconds(parallel_end),
                           "length_from_first_test_seconds": seconds(parallel_end - start_gap),
                           "work_over_limit_seconds": seconds(parallel_work / limit),
                           "longest_class_by_work": view(longest),
                           "longest_class_by_span": view(max(parallel, key=lambda c: c["span"])),
                           "last_finishing_classes": [view(c) for c in last_finishers]},
        "serial_phase": {"classes": len(serial), "work_seconds": seconds(serial_work),
                         "starts_after_start_seconds": seconds(serial_start), "ends_after_start_seconds": seconds(serial_end),
                         "length_seconds": seconds(serial_end - serial_start) if serial else 0.0,
                         "gap_after_parallel_phase_seconds": seconds(serial_start - parallel_end) if serial else None},
        "schedule_model": schedule_model(parallel, limit, parallel_end - start_gap),
        "lower_bound": {"parallel_floor_seconds": seconds(floor_parallel),
                        "parallel_floor_is": "longest class chain" if longest["work"] >= parallel_work / limit else "work over thread limit",
                        "serial_collections_seconds": seconds(serial_work),
                        "tests_only_seconds": seconds(floor_parallel + serial_work),
                        "with_observed_start_and_end_gaps_seconds": seconds(floor_parallel + serial_work + start_gap + end_gap),
                        "observed_span_seconds": seconds(span),
                        "observed_over_bound": span / (floor_parallel + serial_work + start_gap + end_gap)},
        "top_classes_by_work": [view(c) for c in sorted(classes, key=lambda c: -c["work"])[:25]],
        "top_classes_by_span": [view(c) for c in sorted(classes, key=lambda c: -c["span"])[:25]],
        "top_classes_by_gap_inside_span": [view(c) for c in sorted(classes, key=lambda c: -c["gap_inside_span"])[:15]],
        "sum_of_class_gaps_inside_spans_seconds": seconds(sum(c["gap_inside_span"] for c in classes)),
    }
    table = {"assembly": name,
             "class_columns": ["class", "collection", "executions", "work_ticks", "first_start_ticks_after_run_start",
                               "last_end_ticks_after_run_start", "interval_union_ticks", "max_internal_concurrency"],
             "classes": [[c["class"], c["collection"], c["executions"], c["work"], c["first_start"], c["last_end"],
                          c["interval_union"], c["max_internal_concurrency"]] for c in sorted(classes, key=lambda c: c["class"] or "")],
             "concurrency_ticks": {str(k): v for k, v in sorted(histogram.items())},
             "idle_gap_columns": ["begin_ticks_after_run_start", "length_ticks"],
             "idle_gaps": [[b - times["start"], f - b] for b, f in idle],
             "timeline_columns": ["second_after_run_start", "tests_started", "tests_finished", "mean_concurrency"],
             "timeline": timeline(rows, pieces, times["start"], times["finish"])}
    return summary, table


def timeline(rows, pieces, start, finish):
    buckets = int((finish - start) // T) + 1
    started, finished, area = [0] * buckets, [0] * buckets, [0] * buckets
    for r in rows:
        started[min(max(int((r["start"] - start) // T), 0), buckets - 1)] += 1
        finished[min(max(int((r["end"] - start) // T), 0), buckets - 1)] += 1
    for begin, end, active in pieces:
        position = begin
        while position < end:
            bucket = min(max(int((position - start) // T), 0), buckets - 1)
            edge = min(end, start + (bucket + 1) * int(T)) if bucket < buckets - 1 else end
            area[bucket] += (edge - position) * active
            position = edge
    return [[i, started[i], finished[i], round(area[i] / T, 3)] for i in range(buckets)]


def start_work_relation(tables):
    """Every class whose median summed duration is at least 10 s: start offset against work, per attempt."""
    series = defaultdict(list)
    for attempt in tables:
        for table in attempt["assemblies"]:
            for row in table["classes"]:
                series[(table["assembly"], row[0])].append((attempt["label"], row[4] / T, row[3] / T, row[2]))
    rows = []
    for (assembly, cls), points in series.items():
        works = [w for _, _, w, _ in points]
        if statistics.median(works) < 10 or len(points) < 3:
            continue
        starts = [s for _, s, _, _ in points]
        mean_s, mean_w = statistics.mean(starts), statistics.mean(works)
        covariance = sum((s - mean_s) * (w - mean_w) for s, w in zip(starts, works))
        spread = (sum((s - mean_s) ** 2 for s in starts) * sum((w - mean_w) ** 2 for w in works)) ** 0.5
        rows.append({"assembly": assembly, "class": cls, "executions": points[0][3],
                     "labels": [label for label, _, _, _ in points], "start_seconds": starts, "work_seconds": works,
                     "min_work_seconds": min(works), "max_work_seconds": max(works),
                     "max_over_min_work": max(works) / min(works),
                     "pearson_start_against_work": covariance / spread if spread else None})
    rows.sort(key=lambda r: -statistics.median(r["work_seconds"]))
    values = [r["pearson_start_against_work"] for r in rows if r["pearson_start_against_work"] is not None]
    return {"classes": rows, "class_count": len(rows),
            "median_pearson": statistics.median(values) if values else None,
            "classes_with_negative_pearson": sum(1 for v in values if v < 0),
            "summed_median_work_seconds": sum(statistics.median(r["work_seconds"]) for r in rows)}


def start_order_relation(tables):
    """Spearman rank correlation of class first-start order between the first attempt and each other."""
    rows = []
    names = sorted({table["assembly"] for attempt in tables for table in attempt["assemblies"]})
    for name in names:
        orders = []
        for attempt in tables:
            table = next(t for t in attempt["assemblies"] if t["assembly"] == name)
            ordered = sorted(table["classes"], key=lambda row: (row[4], row[0] or ""))
            orders.append((attempt["label"], {row[0]: rank for rank, row in enumerate(ordered)}))
        base_label, base = orders[0]
        n = len(base)
        for label, ranks in orders[1:]:
            squared = sum((base[c] - ranks[c]) ** 2 for c in base)
            rows.append({"assembly": name, "classes": n, "first": base_label, "other": label,
                         "spearman": 1 - 6 * squared / (n * (n * n - 1)) if n > 1 else None})
    return rows


def wrapper_split(attempt, assemblies):
    files = attempt["ledger_file_times"]

    def birth(name):
        return files[name]["birth_unix"] if name in files else None

    def modified(name):
        return files[name]["mtime_ns"] / 1e9 if name in files else None

    def unix(tick):
        return tick / T

    spans = [(a["start_ticks"], a["finish_ticks"]) for a in assemblies]
    union = union_length(spans) / T
    earliest, latest = unix(min(a for a, _ in spans)), unix(max(b for _, b in spans))
    creation = min(ticks(a["times"]["creation"])[0] for a in attempt["assemblies"]) / T
    built = "build.log" in files
    step_begin = birth("build.log") if built else birth("test.log")
    trx = [(a["trx"], ticks(a["times"]["finish"])[0] / T) for a in attempt["assemblies"]]
    reported = None
    if built and attempt.get("build_reported_elapsed"):
        h, m, s = attempt["build_reported_elapsed"][-1].strip().split(":")
        reported = int(h) * 3600 + int(m) * 60 + float(s)
    inside = modified("summary.txt") - birth(".")
    parts = {
        "outside_ledger_directory_lifetime": attempt["elapsed_seconds"] - inside,
        "ledger_setup_env_snapshot": step_begin - birth("."),
        "build_step": modified("build.log") - birth("build.log") if built else 0.0,
        "build_to_test_handoff": birth("test.log") - modified("build.log") if built else 0.0,
        "test_step_before_first_run_start": earliest - birth("test.log"),
        "assembly_span_union": union,
        "test_step_after_last_run_finish": modified("test.log") - latest,
        "reporting_after_test_log": modified("summary.txt") - modified("test.log"),
    }
    detail = {
        "build_reported_by_msbuild": reported,
        "build_step_outside_msbuild_reported": parts["build_step"] - reported if reported is not None else None,
        "test_log_birth_to_first_trx_creation": creation - birth("test.log"),
        "first_trx_creation_to_first_run_start": earliest - creation,
        "trx_finish_to_file_birth": {name: birth("trx/" + name) - finish for name, finish in trx},
        "trx_finish_to_file_mtime": {name: modified("trx/" + name) - finish for name, finish in trx},
        "last_trx_mtime_to_test_log_mtime": modified("test.log") - max(modified("trx/" + name) for name, _ in trx),
        "last_run_finish_to_last_trx_mtime": max(modified("trx/" + name) for name, _ in trx) - latest,
        "failures_txt_present": "failures.txt" in files,
        "summary_birth_to_mtime": modified("summary.txt") - birth("summary.txt"),
        "test_log_mtime_to_summary_birth": birth("summary.txt") - modified("test.log"),
    }
    residual = attempt["elapsed_seconds"] - union
    return {"wrapper_elapsed_seconds": attempt["elapsed_seconds"], "assembly_span_union_seconds": union,
            "sum_of_assembly_spans_seconds": sum(b - a for a, b in spans) / T,
            "residual_outside_assembly_span_union_seconds": residual,
            "components_seconds": parts, "components_sum_seconds": sum(parts.values()),
            "components_sum_minus_wrapper_seconds": sum(parts.values()) - attempt["elapsed_seconds"],
            "residual_components_sum_seconds": sum(v for k, v in parts.items() if k != "assembly_span_union"),
            "detail_seconds": detail}


def ordering(assemblies):
    base = min(a["start_ticks"] for a in assemblies)
    rows = sorted(assemblies, key=lambda a: a["start_ticks"])
    table = [{"assembly": a["assembly"], "start_offset_seconds": seconds(a["start_ticks"] - base),
              "finish_offset_seconds": seconds(a["finish_ticks"] - base), "span_seconds": a["span_seconds"]} for a in rows]
    overlaps = []
    for i, a in enumerate(rows):
        for b in rows[i + 1:]:
            overlaps.append({"pair": [a["assembly"], b["assembly"]],
                             "overlap_seconds": seconds(max(0, min(a["finish_ticks"], b["finish_ticks"]) - max(a["start_ticks"], b["start_ticks"])))})
    union = union_length([(a["start_ticks"], a["finish_ticks"]) for a in assemblies])
    last = max(assemblies, key=lambda a: a["finish_ticks"])
    others = max((a["finish_ticks"] for a in assemblies if a is not last), default=base)
    return {"assemblies": table, "pairwise_overlap": overlaps, "span_union_seconds": seconds(union),
            "sum_of_spans_seconds": sum(a["span_seconds"] for a in assemblies),
            "all_pairs_overlap": all(o["overlap_seconds"] > 0 for o in overlaps),
            "last_finishing_assembly": last["assembly"],
            "last_finisher_ends_after_every_other_by_seconds": seconds(last["finish_ticks"] - others),
            "union_minus_longest_span_seconds": seconds(union) - max(a["span_seconds"] for a in assemblies)}


def population_key(attempt, populations):
    rows = Counter()
    for assembly in attempt["assemblies"]:
        name = populations[assembly["population"]]["storages"][0]
        for r in decode(assembly, populations):
            rows[(name, r["id"], r["name"], r["class"], r["method"], r["outcome"])] += 1
    data = json.dumps(sorted([list(k) + [v] for k, v in rows.items()], key=json.dumps), separators=(",", ":")).encode()
    return hashlib.sha256(data).hexdigest(), rows


def main():
    package = load(sys.argv[1])
    audit = json.loads(Path(sys.argv[2]).read_text())
    audits = {p["assembly"]: p for p in audit["projects"]}
    populations = package["populations"]
    attempts, tables, keys = [], [], []
    for attempt in package["attempts"]:
        base = {k: attempt.get(k) for k in ("label", "stratum", "warmup", "instrumentation", "utc", "source", "dirty",
                                            "exit", "elapsed_seconds", "exclusion", "ledger", "build_reported_elapsed",
                                            "ledger_outcome", "missing_assemblies", "unexpected_assemblies",
                                            "console_assembly_lines", "console_nonpassing")}
        gate = attempt.get("quiet_gate") or {}
        base["quiet_gate"] = {"quiet": gate.get("quiet"), "waited_seconds": gate.get("waited_seconds"),
                              "idle_percent": [s["idle_percent"] for s in gate.get("samples", [])]}
        base["load_before"], base["load_after"] = attempt["before"]["load"], attempt.get("after", {}).get("load")
        base["preparation"] = {k: attempt["preparation"][k] for k in ("exit", "zero_warnings")}
        if attempt.get("assemblies"):
            limit = int(next(line.split(":")[1] for line in attempt["ledger_env_head"] if line.startswith("cpus:")))
            results = [analyze_assembly(a, populations, audits[populations[a["population"]]["storages"][0]], limit)
                       for a in attempt["assemblies"]]
            base["assemblies"] = [summary for summary, _ in results]
            base["ordering"] = ordering(base["assemblies"])
            base["wrapper"] = wrapper_split(attempt, base["assemblies"])
            base["executions"] = sum(a["executions"] for a in base["assemblies"])
            base["definitions"] = sum(a["definitions"] for a in base["assemblies"])
            base["outcomes"] = dict(sorted(sum((Counter(a["outcomes"]) for a in base["assemblies"]), Counter()).items()))
            base["nonpassing_rows"] = sum(len(a["nonpassing"]) for a in attempt["assemblies"])
            key, rows = population_key(attempt, populations)
            base["population_outcome_sha256"] = key
            keys.append((attempt["label"], key, rows))
            tables.append({"label": attempt["label"], "assemblies": [table for _, table in results]})
        base["valid_sample"] = bool(not attempt["warmup"] and not attempt.get("exclusion") and attempt.get("exit") == 0
                                    and gate.get("quiet") and not attempt.get("missing_assemblies"))
        attempts.append(base)

    reconciliation = [{"label": label, "population_outcome_sha256": key, "matches_first": rows == keys[0][2],
                       "added": len(rows - keys[0][2]), "removed": len(keys[0][2] - rows)} for label, key, rows in keys]
    strata = {}
    for stratum in ("build-inclusive", "test-only"):
        valid = [a for a in attempts if a["stratum"] == stratum and a["valid_sample"]]
        elapsed = [a["elapsed_seconds"] for a in valid]
        median = statistics.median(elapsed) if elapsed else None
        old = HISTORICAL["median_seconds"][stratum]
        residual = [a["wrapper"]["residual_outside_assembly_span_union_seconds"] for a in valid]
        components = defaultdict(list)
        for a in valid:
            for name, value in a["wrapper"]["components_seconds"].items():
                components[name].append(value)
            for name, value in a["wrapper"]["detail_seconds"].items():
                if isinstance(value, float):
                    components["detail:" + name].append(value)
        strata[stratum] = {
            "valid_samples": len(elapsed), "labels": [a["label"] for a in valid], "ordered_seconds": elapsed,
            "median_seconds": median, "min_seconds": min(elapsed) if elapsed else None,
            "max_seconds": max(elapsed) if elapsed else None, "range_seconds": max(elapsed) - min(elapsed) if elapsed else None,
            "historical_median_seconds": old,
            "cross_revision_difference_seconds": median - old if elapsed else None,
            "cross_revision_difference_percent": (median - old) / old * 100 if elapsed else None,
            "comparison_kind": "cross-revision description; different source, population and day; not a paired comparison",
            "residual_outside_assembly_span_union_seconds": {"ordered": residual, **stat(residual)},
            "wrapper_components_seconds": {name: {"ordered": values, **stat(values)} for name, values in components.items()}}

    valid = [a for a in attempts if a["valid_sample"]]
    per_assembly = {}
    for name in sorted({x["assembly"] for a in valid for x in a["assemblies"]}):
        rows = [next(x for x in a["assemblies"] if x["assembly"] == name) for a in valid]

        def gather(path):
            values = []
            for row in rows:
                value = row
                for part in path:
                    value = value[part]
                values.append(value)
            return {"ordered": values, **stat(values)}

        per_assembly[name] = {
            "definitions": sorted({r["definitions"] for r in rows}), "executions": sorted({r["executions"] for r in rows}),
            "span_seconds": gather(["span_seconds"]), "work_seconds": gather(["work_seconds"]),
            "work_to_span_ratio": gather(["work_to_span_ratio"]), "mean_concurrency_over_span": gather(["mean_concurrency_over_span"]),
            "max_concurrency": gather(["max_concurrency"]), "seconds_at_or_above_limit": gather(["seconds_at_or_above_limit"]),
            "seconds_at_or_below_half_limit": gather(["seconds_at_or_below_half_limit"]), "seconds_at_one": gather(["seconds_at_one"]),
            "start_gap_seconds": gather(["start_gap_seconds"]), "end_gap_seconds": gather(["end_gap_seconds"]),
            "idle_between_tests_seconds": gather(["idle_between_tests_seconds"]),
            "outside_intervals_seconds": gather(["outside_intervals_seconds"]),
            "parallel_phase_length_seconds": gather(["parallel_phase", "length_from_first_test_seconds"]),
            "parallel_work_over_limit_seconds": gather(["parallel_phase", "work_over_limit_seconds"]),
            "longest_class_work_seconds": gather(["parallel_phase", "longest_class_by_work", "work_seconds"]),
            "longest_class_by_work": Counter(r["parallel_phase"]["longest_class_by_work"]["class"] for r in rows).most_common(),
            "last_finishing_parallel_class": Counter(r["parallel_phase"]["last_finishing_classes"][0]["class"] for r in rows).most_common(),
            "serial_phase_length_seconds": gather(["serial_phase", "length_seconds"]),
            "serial_work_seconds": gather(["serial_phase", "work_seconds"]),
            "lower_bound_tests_only_seconds": gather(["lower_bound", "tests_only_seconds"]),
            "lower_bound_with_gaps_seconds": gather(["lower_bound", "with_observed_start_and_end_gaps_seconds"]),
            "observed_over_bound": gather(["lower_bound", "observed_over_bound"]),
            "tail_after_last_at_limit_seconds": gather(["concurrency_levels", str(rows[0]["configured_thread_limit"]), "last_held_before_finish"]),
            "tail_after_last_at_9_seconds": gather(["concurrency_levels", "9", "last_held_before_finish"]),
            "tail_after_last_at_2_seconds": gather(["concurrency_levels", "2", "last_held_before_finish"]),
            "classes_with_internal_overlap": gather(["classes_with_internal_overlap"]),
            "model_replay_minus_observed_seconds": gather(["schedule_model", "replay_minus_observed_seconds"]),
            "model_longest_first_seconds": gather(["schedule_model", "longest_first_order_seconds"]),
            "model_random_order_median_seconds": gather(["schedule_model", "random_order_seconds", "median"]),
            "model_random_order_p10_seconds": gather(["schedule_model", "random_order_seconds", "p10"]),
            "model_random_order_p90_seconds": gather(["schedule_model", "random_order_seconds", "p90"])}
    contention = start_work_relation(tables)
    for name, entry in per_assembly.items():
        fastest = defaultdict(list)
        for attempt in tables:
            if True:
                for table in attempt["assemblies"]:
                    if table["assembly"] == name:
                        for row in table["classes"]:
                            fastest[row[0]].append(row[3] / T)
        cls, work = max(((c, min(w)) for c, w in fastest.items()), key=lambda pair: pair[1])
        every = [next(x for x in a["assemblies"] if x["assembly"] == name) for a in attempts if a.get("assemblies")]
        floor = (work + min(x["start_gap_seconds"] for x in every) + min(x["end_gap_seconds"] for x in every)
                 + min(x["serial_phase"]["work_seconds"] for x in every))
        entry["fastest_observed_chain_floor"] = {
            "class": cls, "smallest_observed_chain_work_seconds": work,
            "plus_smallest_observed_start_gap_serial_phase_and_end_gap_seconds": floor,
            "meaning": "largest over classes of the smallest summed duration seen in any of the eight attempts; a serial "
                       "class cannot finish sooner than its own chain, whatever the order"}
    first = package["attempts"][0]
    multiples = []
    for assembly in first["assemblies"]:
        counts = Counter(r["id"] for r in decode(assembly, populations))
        names = {d[0]: d[1] for d in unfold(populations[assembly["population"]]["definitions"])}
        multiples += [{"assembly": populations[assembly["population"]]["storages"][0], "definition": names[i], "executions": n}
                      for i, n in sorted(counts.items(), key=lambda pair: names[pair[0]]) if n > 1]
    suite = {"span_union_seconds": stat([a["ordering"]["span_union_seconds"] for a in valid]),
             "union_minus_longest_span_seconds": stat([a["ordering"]["union_minus_longest_span_seconds"] for a in valid]),
             "all_pairs_overlap_in_every_valid_sample": all(a["ordering"]["all_pairs_overlap"] for a in valid),
             "last_finishing_assembly": Counter(a["ordering"]["last_finishing_assembly"] for a in valid).most_common()}
    totals = {"executions": sorted({a["executions"] for a in attempts if "executions" in a}),
              "definitions": sorted({a["definitions"] for a in attempts if "definitions" in a}),
              "outcomes": sorted({json.dumps(a["outcomes"]) for a in attempts if "outcomes" in a}),
              "historical": HISTORICAL}
    analysis = {"schema": "mist3042-analysis-1", "inputs": {name: hashlib.sha256(Path(path).read_bytes()).hexdigest()
                                                            for name, path in (("rows", sys.argv[1]), ("source_audit", sys.argv[2]))},
                "source_audit_head": audit["head"], "strata": strata, "population": totals,
                "population_reconciliation": reconciliation,
                "definitions_with_several_executions_in_first_attempt": multiples, "suite_ordering_over_valid_samples": suite,
                "per_assembly_over_valid_samples": per_assembly,
                "class_work_against_start_over_all_attempts": contention,
                "class_start_order_against_first_attempt": start_order_relation(tables), "attempts": attempts}
    text = (json.dumps(analysis, indent=1, sort_keys=True) + "\n").encode()
    Path(sys.argv[3]).write_bytes(gzip.compress(text, compresslevel=9, mtime=0) if sys.argv[3].endswith(".gz") else text)
    data = json.dumps({"schema": "mist3042-tables-1", "attempts": tables}, separators=(",", ":"), sort_keys=True).encode()
    Path(sys.argv[4]).write_bytes(gzip.compress(data, compresslevel=9, mtime=0))
    print(json.dumps({"strata": {k: {x: v[x] for x in ("valid_samples", "median_seconds", "min_seconds", "max_seconds")} for k, v in strata.items()},
                      "populations_match": all(r["matches_first"] for r in reconciliation), "attempts": len(attempts)}, indent=1))


if __name__ == "__main__":
    main()
