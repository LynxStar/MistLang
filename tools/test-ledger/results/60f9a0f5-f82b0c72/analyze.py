#!/usr/bin/env python3
"""MIST-3043 analysis: recompute every reported number from committed inputs only.

usage: analyze.py [--git <rev>] [--out <results.json>]

Without --git the inputs are read from the working tree; with it each input is read through
`git show <rev>:<path>`, which is the readback the brief asks for. No TestResults file is read.
"""
import argparse
import collections
import datetime
import gzip
import json
import pathlib
import statistics
import subprocess
import sys

sys.dont_write_bytecode = True
HERE = pathlib.Path(__file__).resolve().parent
REPO = HERE.parents[3]
BUNDLE = str(HERE.relative_to(REPO))
ACCEPTED = "tools/test-ledger/results/2f66b1d1-cea02fd4"
MAIN = "mist.tests.dll"
HISTORY_ATTEMPT = "probe-active-v3"
LONGEST = ("Mist.Tests.Integration.SamplesCompileAndMatchBaselineTest", "AllFeaturesV2_CompilesRunsAndMatchesBaseline")


def reader(rev):
    def read(path):
        if rev:
            return subprocess.run(["git", "show", f"{rev}:{path}"], cwd=REPO, capture_output=True, check=True).stdout
        return (REPO / path).read_bytes()
    return read


def gz(read, path):
    return json.loads(gzip.decompress(read(path)))


def stats(values):
    values = sorted(values)
    return {"n": len(values), "min": values[0], "median": statistics.median(values), "max": values[-1], "values": values}


def trx_ticks(text):
    date, clock = text[:-6].split("T")
    y, m, d = (int(v) for v in date.split("-"))
    h, mi, rest = clock.split(":")
    s, f = rest.split(".")
    return (datetime.date(y, m, d).toordinal() * 86400 + int(h) * 3600 + int(mi) * 60 + int(s)) * 10_000_000 + int(f)


def zone_ticks(zone):
    sign = -1 if zone[0] == "-" else 1
    return sign * (int(zone[1:3]) * 3600 + int(zone[4:6]) * 60) * 10_000_000


def rows_of(packed, definitions):
    """Yield (definition tuple, start ticks, end ticks, duration ticks, row index) in canonical order."""
    definition = 0
    columns = packed["columns"]
    for index, delta in enumerate(columns["definition_delta"]):
        definition += delta
        start = packed["origin"] + 10 * columns["start_us"][index]
        duration = columns["duration"][index]
        yield definitions[definition], start, start + 10 * (columns["elapsed_us_minus_duration_us"][index] + duration // 10), duration, index


def union(intervals):
    total, last = 0, None
    for start, end in sorted(intervals):
        if last is None or start > last:
            total += end - start
            last = end
        elif end > last:
            total += end - last
            last = end
    return total


def longest(rows):
    """Where the named class sits in the assembly span, and for how long nothing outside that class is running."""
    mine = [r for r in rows if r[0][1] == LONGEST[0]]
    if not mine:
        return None
    first = min(r[1] for r in rows)
    begin, end = min(r[1] for r in mine), max(r[2] for r in mine)
    covered = union((max(r[1], begin), min(r[2], end)) for r in rows if r[0][1] != LONGEST[0] and r[2] > begin and r[1] < end)
    named = [r for r in mine if r[0][2] == LONGEST[1]]
    return {"class_tests": len(mine), "class_start_offset_s": (begin - first) / 1e7, "class_end_offset_s": (end - first) / 1e7,
            "class_span_s": (end - begin) / 1e7, "class_duration_sum_s": sum(r[3] for r in mine) / 1e7,
            "class_alone_s": (end - begin - covered) / 1e7,
            "named_test_start_offset_s": (named[0][1] - first) / 1e7, "named_test_elapsed_s": (named[0][2] - named[0][1]) / 1e7}


def executions(read):
    data = gz(read, BUNDLE + "/executions.json.gz")
    definitions = [(a, k, m, s[1:] if s.startswith("\u0000") else k + "." + m + s) for a, k, m, s in data["definitions"]]
    out = {}
    for label, files in data["attempts"].items():
        attempt = {}
        for packed in files:
            rows = list(rows_of(packed, definitions))
            outcomes = collections.Counter(packed["sparse"]["outcome"].values())
            outcomes["Passed"] = len(rows) - sum(outcomes.values())
            population = collections.Counter(row[0] for row in rows)
            per_class = collections.Counter()
            for row in rows:
                per_class[row[0][1]] += row[3]
            trials = {index: count for index, count in ((int(k), v) for k, v in packed["sparse"]["trials"].items())}
            attempt[packed["assembly"]] = {
                "rows": len(rows), "definitions": packed["definition_count"], "outcomes": dict(outcomes),
                "counters": packed["counters"], "population": population, "per_class_ticks": per_class,
                "times_span_s": (trx_ticks(packed["times"]["finish"]) - trx_ticks(packed["times"]["start"])) / 1e7,
                "times_start_utc_ticks": trx_ticks(packed["times"]["start"]) - zone_ticks(packed["zone"]),
                "rows_span_s": (max(r[2] for r in rows) - min(r[1] for r in rows)) / 1e7,
                "interval_union_s": union((r[1], r[2]) for r in rows) / 1e7,
                "duration_sum_s": sum(r[3] for r in rows) / 1e7,
                "intervals_utc": [(r[1] - zone_ticks(packed["zone"]), r[2] - zone_ticks(packed["zone"])) for r in rows],
                "longest": longest(rows), "trials": {rows[i][0]: n for i, n in trials.items()}, "trial_rows": len(trials), "trial_sum": sum(trials.values()),
                "other_stdout_rows": len(packed["sparse"]["stdout"]), "raw": packed["raw"]}
        out[label] = attempt
    return out


def host_role(process):
    tests = [name for name in process["loaded"] if name.endswith(".Tests")]
    if process.get("entry_assembly") == "testhost":
        return "testhost:" + (tests[0] if tests else "nested:" + process.get("base_directory", "").rstrip("/").split("/")[-4])
    return process.get("entry_assembly") or "unknown"


def host_row(process):
    seconds = lambda key, scale: int(process[key]) / scale
    row = {"role": host_role(process), "allocated_bytes": int(process["allocated_bytes"]),
           "gen": [int(process["gen0"]), int(process["gen1"]), int(process["gen2"])],
           "pause_s": seconds("pause_ticks", 1e7), "elapsed_s": int(process["elapsed_ticks"]) / int(process["stopwatch_frequency"]),
           "cpu_s": seconds("cpu_ticks", 1e7), "jit_s": seconds("jit_ticks", 1e7), "jit_methods": int(process["jit_methods"]),
           "pause_time_percentage_last_gc": float(process["pause_time_percentage"]), "heap_size_bytes": int(process["heap_size_bytes"]),
           "server_gc": process["server_gc"], "latency_mode": process["latency_mode"], "processor_count": int(process["processor_count"]),
           "framework": process["framework"], "gcconfig": process["gcconfig"], "appcontext": process["appcontext"], "env": process["env"],
           "tiering_events": process["tiering_settings"]}
    row["pause_share_of_process_elapsed"] = row["pause_s"] / row["elapsed_s"]
    collections_total = sum(row["gen"])
    row["bytes_per_gen0"] = row["allocated_bytes"] / row["gen"][0] if row["gen"][0] else None
    row["pause_ms_per_collection"] = 1000 * row["pause_s"] / collections_total if collections_total else None
    return row


def timeline(process, intervals):
    """Per-sample deltas of the recorder timeline, aligned to TRX test intervals through the hook's UTC start."""
    samples = process["timeline"]
    frequency = int(process["stopwatch_frequency"])
    # .NET ticks count from 0001-01-01; the extractor's count from proleptic ordinal day zero, one day earlier.
    origin = int(process["started_utc_ticks"]) + 864_000_000_000
    events = sorted([(s, 1) for s, _ in intervals] + [(e, -1) for _, e in intervals])
    out = []
    cursor, running, previous = 0, 0, [0, 0, 0, 0, 0, 0]
    for sample in samples:
        begin = origin + previous[0] * 10_000_000 // frequency
        end = origin + sample[0] * 10_000_000 // frequency
        weighted, at = 0, begin
        while cursor < len(events) and events[cursor][0] <= end:
            stamp = max(events[cursor][0], begin)
            weighted += running * (stamp - at)
            at = stamp
            running += events[cursor][1]
            cursor += 1
        weighted += running * (end - at)
        wall = (sample[0] - previous[0]) / frequency
        if wall > 0:
            out.append({"t": sample[0] / frequency, "wall_s": wall, "allocated": sample[1] - previous[1], "gen0": sample[2] - previous[2],
                        "gen1": sample[3] - previous[3], "gen2": sample[4] - previous[4], "pause_s": (sample[5] - previous[5]) / 1e7,
                        "mean_running_tests": weighted / (end - begin) if end > begin else 0})
        previous = sample
    return out


def timeline_summary(rows):
    total_wall = sum(r["wall_s"] for r in rows)
    total_pause = sum(r["pause_s"] for r in rows)
    shares = sorted(r["pause_s"] / r["wall_s"] for r in rows)
    quantile = lambda q: shares[min(len(shares) - 1, int(q * len(shares)))]
    deciles = []
    for index in range(10):
        low, high = total_wall * index / 10, total_wall * (index + 1) / 10
        part = [r for r in rows if low <= r["t"] - r["wall_s"] / 2 < high]
        wall = sum(r["wall_s"] for r in part)
        deciles.append({"decile": index + 1, "wall_s": wall, "pause_s": sum(r["pause_s"] for r in part),
                        "pause_share": sum(r["pause_s"] for r in part) / wall if wall else None,
                        "allocated_gb": sum(r["allocated"] for r in part) / 1e9, "gen0": sum(r["gen0"] for r in part),
                        "mean_running_tests": sum(r["mean_running_tests"] * r["wall_s"] for r in part) / wall if wall else None})
    bands = []
    for name, low, high in (("0", -1, 0.5), ("1-4", 0.5, 4.5), ("5-12", 4.5, 12.5), ("13+", 12.5, 1e9)):
        part = [r for r in rows if low <= r["mean_running_tests"] < high]
        wall = sum(r["wall_s"] for r in part)
        bands.append({"mean_running_tests": name, "samples": len(part), "wall_s": wall, "pause_s": sum(r["pause_s"] for r in part),
                      "pause_share": sum(r["pause_s"] for r in part) / wall if wall else None})
    return {"samples": len(rows), "wall_s": total_wall, "pause_s": total_pause, "pause_share": total_pause / total_wall,
            "sample_pause_share_quantiles": {q: quantile(v) for q, v in (("p10", 0.1), ("p25", 0.25), ("p50", 0.5), ("p75", 0.75), ("p90", 0.9))},
            "sample_pause_share_max": shares[-1], "samples_with_pause_share_over_half": sum(1 for s in shares if s > 0.5),
            "deciles": deciles, "concurrency_bands": bands}


def category(kind, member):
    if kind == "ConstructorDeclaration":
        return "static-constructor" if member == ".cctor" else "constructor"
    if kind in ("FieldInitializer", "PropertyInitializer"):
        return "static-initializer" if member.startswith("static-init:") else "instance-initializer"
    return {"Control": "control", "PropertyBody": "property-body", "TestBody": "test-body", "TestBodyTaskSyncPart": "test-body-task-sync-part",
            "PropertyBodyTaskSyncPart": "property-body-task-sync-part", "TestBodyAsyncCountOnly": "async-body-count-only",
            "PropertyBodyAsyncCountOnly": "async-body-count-only", "ImplicitConstructor": "implicit-constructor"}[kind]


SETUP = ("constructor", "static-constructor", "instance-initializer", "static-initializer")
BODIES = ("test-body", "property-body", "test-body-task-sync-part", "property-body-task-sync-part")
ASSEMBLY = {"Mist.Tests": "Mist.Tests", "Mist.CLI.Tests": "Mist.CLI.Tests", "Mist.StormIntegration.Tests": "Storm.ConsumerIntegration.Tests",
            "Storm.SourceGenerator.Tests": "Storm.SourceGenerator.Tests"}


def owner_attempt(files, sites, host_allocated):
    out = {}
    for file in files:
        project = file["header"]["assembly"]
        rows = {row[0]: row[1:] for row in file["rows"]}
        totals = collections.defaultdict(lambda: {"sites_observed": 0, "invocations": 0, "inclusive_bytes": 0, "outermost_bytes": 0,
                                                  "outermost_inside_test_body_bytes": 0, "sites_with_two_or_more": 0,
                                                  "sites_min_equals_max": 0, "invocations_in_min_equals_max_sites": 0})
        per_site = []
        for site, (count, inclusive, outermost, in_body, low, high) in rows.items():
            info = sites[(project, site)]
            name = category(info["Kind"], info["Member"])
            total = totals[name]
            total["sites_observed"] += 1
            total["invocations"] += count
            total["inclusive_bytes"] += inclusive
            total["outermost_bytes"] += outermost
            total["outermost_inside_test_body_bytes"] += in_body
            if count >= 2:
                total["sites_with_two_or_more"] += 1
                if low == high:
                    total["sites_min_equals_max"] += 1
                    total["invocations_in_min_equals_max_sites"] += count
            per_site.append({"category": name, "label": info["label"], "count": count, "inclusive": inclusive, "outermost": outermost,
                             "in_body": in_body, "min": low, "max": high})
        setup_outer = sum(totals[c]["outermost_bytes"] for c in SETUP)
        setup_in_body = sum(totals[c]["outermost_inside_test_body_bytes"] for c in SETUP)
        bodies = sum(totals[c]["outermost_bytes"] for c in BODIES)
        allocated = host_allocated[ASSEMBLY[project]]
        fixtures = [s for s in per_site if s["category"] in SETUP and s["count"] <= 20 and s["outermost"] >= 50_000_000]
        fixture_bytes = sum(s["outermost"] for s in fixtures)
        out[project] = {
            "header": file["header"], "complete": file["complete"], "host_allocated_bytes_recorder": allocated,
            "controls": {sites[(project, i)]["Member"]: rows.get(i) for i in range(5)},
            "categories": {k: dict(v) for k, v in sorted(totals.items())},
            "setup_outermost_bytes": setup_outer, "setup_share_of_host": setup_outer / allocated,
            "setup_outermost_inside_test_body_bytes": setup_in_body,
            "large_once_per_class_setup_sites": sorted(([s["label"], s["count"], s["outermost"]] for s in fixtures), key=lambda r: -r[2]),
            "large_once_per_class_setup_bytes": fixture_bytes,
            "setup_excluding_large_once_per_class_bytes": setup_outer - fixture_bytes,
            "setup_excluding_large_once_per_class_share": (setup_outer - fixture_bytes) / allocated,
            "bodies_outermost_bytes": bodies, "bodies_share_of_host": bodies / allocated,
            "union_setup_and_bodies_bytes": bodies + setup_outer - setup_in_body,
            "union_share_of_host": (bodies + setup_outer - setup_in_body) / allocated,
            "remainder_bytes": allocated - (bodies + setup_outer - setup_in_body),
            "remainder_share_of_host": 1 - (bodies + setup_outer - setup_in_body) / allocated,
            "top_setup_sites": sorted((s for s in per_site if s["category"] in SETUP), key=lambda s: -s["outermost"])[:30],
            "top_setup_sites_by_invocations": sorted((s for s in per_site if s["category"] in SETUP), key=lambda s: -s["count"])[:20],
            "top_body_sites": sorted((s for s in per_site if s["category"] in BODIES), key=lambda s: -s["outermost"])[:25],
            "per_site": {s["label"]: s for s in per_site}}
    return out


def body_files(per_site, allocated):
    """Owner-thread bytes inside test bodies grouped by test source file, largest first, with the cumulative share of the host total."""
    totals = collections.defaultdict(lambda: [0, 0])
    for label, site in per_site.items():
        if site["category"] in BODIES:
            entry = totals[label.split(":")[0]]
            entry[0] += site["outermost"]
            entry[1] += site["count"]
    ordered = sorted(totals.items(), key=lambda item: -item[1][0])
    running, rows = 0, []
    for path, (bytes_, count) in ordered:
        running += bytes_
        rows.append({"file": path, "bytes": bytes_, "body_invocations": count, "bytes_per_invocation": bytes_ / count if count else None,
                     "cumulative_share_of_host": running / allocated})
    marks = {str(n): rows[n - 1]["cumulative_share_of_host"] for n in (5, 10, 25, 50, 100) if len(rows) >= n}
    return {"files_with_bodies": len(rows), "cumulative_share_after_top_n_files": marks, "top": rows[:30]}


def site_map(read, current):
    accepted = gz(read, ACCEPTED + "/sites.json.gz")["sites"]
    counters = {row[1]: row for row in gz(read, ACCEPTED + "/attribution.json.gz")["groups"][HISTORY_ATTEMPT]["site_counters"]}
    kinds = {"ConstructorDeclaration": "constructor", "FieldInitializer": "initializer", "PropertyInitializer": "initializer", "ClassDeclaration": "implicit-constructor"}
    old = collections.defaultdict(list)
    for site in accepted:
        if site["kind"] in kinds:
            path, line, rest = site["label"].split(":", 2)
            old[kinds[site["kind"]]].append((path, int(line), rest, counters.get(site["label"], [None, None, 0])[2]))
    new = collections.defaultdict(list)
    for site in current.values():
        kind = {"ConstructorDeclaration": "constructor", "FieldInitializer": "initializer", "PropertyInitializer": "initializer",
                "ImplicitConstructor": "implicit-constructor"}.get(site["Kind"])
        if kind:
            member = ".ctor" if site["Member"] == ".cctor" else site["Member"]
            new[kind].append((site["Path"], site["Line"], site["Type"] + "." + member))
    out = {}
    for kind in ("constructor", "initializer", "implicit-constructor"):
        result = collections.Counter()
        invocations = collections.Counter()
        examples = collections.defaultdict(list)
        if kind == "implicit-constructor":
            pool = collections.Counter(path for path, _, _ in new[kind])
            names = collections.Counter(path.rsplit("/", 1)[-1] for path, _, _ in new[kind])
            for path, _, _, count in old[kind]:
                if pool[path] > 0:
                    pool[path] -= 1
                    state = "same file"
                elif names[path.rsplit("/", 1)[-1]] > 0:
                    state = "file moved"
                else:
                    state = "vanished"
                    examples[state].append(path)
                names[path.rsplit("/", 1)[-1]] -= 1 if state != "vanished" else 0
                result[state] += 1
                invocations[state] += count
            result["new"] = len(new[kind]) - result["same file"] - result["file moved"]
        else:
            exact = collections.Counter((p, r) for p, _, r in new[kind])
            lines = collections.Counter((p, l, r) for p, l, r in new[kind])
            loose = collections.Counter((p.rsplit("/", 1)[-1], r) for p, _, r in new[kind])
            matched = 0
            for path, line, rest, count in old[kind]:
                if not path.startswith(("Test/", "Source/Storm.SourceGenerator/Test/")):
                    state = "production source, outside this probe"
                elif exact[(path, rest)] > 0:
                    exact[(path, rest)] -= 1
                    loose[(path.rsplit("/", 1)[-1], rest)] -= 1
                    state = "same file and line" if lines[(path, line, rest)] > 0 else "same file, line moved"
                    matched += 1
                elif loose[(path.rsplit("/", 1)[-1], rest)] > 0:
                    loose[(path.rsplit("/", 1)[-1], rest)] -= 1
                    state = "file moved"
                    matched += 1
                else:
                    state = "vanished"
                if state in ("vanished", "production source, outside this probe") and len(examples[state]) < 400:
                    examples[state].append(f"{path}:{line}:{rest}")
                result[state] += 1
                invocations[state] += count
            result["new"] = len(new[kind]) - matched
        out[kind] = {"accepted_sites": len(old[kind]), "accepted_invocations": sum(r[3] for r in old[kind]), "current_sites": len(new[kind]),
                     "dispositions": dict(result), "accepted_invocations_by_disposition": dict(invocations),
                     "examples": {k: sorted(v) for k, v in examples.items()}}
    return out


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--git")
    parser.add_argument("--out")
    args = parser.parse_args()
    read = reader(args.git)
    attempts = gz(read, BUNDLE + "/attempts.json.gz")["attempts"]
    runs = executions(read)
    recorder = gz(read, BUNDLE + "/recorder.json.gz")["attempts"]
    owner = gz(read, BUNDLE + "/owner.json.gz")["attempts"]
    site_table = gz(read, BUNDLE + "/sites.json.gz")
    all_sites = [dict(zip(site_table["columns"], row)) for row in site_table["rows"]]
    for site in all_sites:
        site["label"] = f"{site['Path']}:{site['Line']}:{site['Type']}.{site['Member']}" if site["Path"] else "control:" + site["Member"]
    sites = {(s["Project"], s["Id"]): s for s in all_sites if s["Instrumented"]}
    environment = json.loads(read(BUNDLE + "/environment.json"))
    result = {"schema": 1, "source_sha": environment["source_sha"], "inputs_from": args.git or "working tree"}

    full = [a for a in attempts if a["command"][1] == "Mist.slnx"]
    table = []
    for attempt in attempts:
        label = attempt["label"]
        run = runs[label]
        slow = run[MAIN]["longest"]
        table.append({"label": label, "variant": attempt["variant"], "warmup": attempt["warmup"], "utc": attempt["before"]["utc"],
                      "command": attempt["command"], "wrapper_s": attempt["elapsed_seconds"], "exit": attempt["exit"], "exclusion": attempt["exclusion"],
                      "ledger": attempt["ledger"], "preparation_zero_warnings": attempt["preparation"]["zero_warnings"],
                      "rows": {a: r["rows"] for a, r in run.items()}, "non_passed": sum(v for r in run.values() for k, v in r["outcomes"].items() if k != "Passed"),
                      "main_times_span_s": run[MAIN]["times_span_s"], "main_rows_span_s": run[MAIN]["rows_span_s"],
                      "main_interval_union_s": run[MAIN]["interval_union_s"], "main_duration_sum_s": run[MAIN]["duration_sum_s"],
                      "longest_test": slow, "loadavg_before": attempt["before"]["loadavg"],
                      "other_dotnet_processes_before": [p["name"] for p in attempt["before"]["dotnet_processes"]]})
    result["attempts"] = table

    valid = lambda variant: [r for r in table if r["variant"] == variant and not r["warmup"] and r["exit"] == 0 and r["command"][1] == "Mist.slnx"]
    plain, end, timed = valid("plain"), valid("end"), valid("timeline")
    pairs = [{"index": i + 1, "plain_s": p["wrapper_s"], "end_s": e["wrapper_s"], "delta_s": e["wrapper_s"] - p["wrapper_s"],
              "order": "plain first" if p["utc"] < e["utc"] else "end first"} for i, (p, e) in enumerate(zip(plain, end))]
    alone = lambda row: row["longest_test"]["class_alone_s"]
    clean = [pair for pair, p, e in zip(pairs, plain, end) if alone(p) < 2 and alone(e) < 2]
    result["overhead_control_tail_view"] = {
        "note": "descriptive only: the same samples with the seconds the samples class ran alone subtracted, and the pairs where neither run had such a tail",
        "plain_wrapper_minus_alone_s": stats([r["wrapper_s"] - alone(r) for r in plain]),
        "end_wrapper_minus_alone_s": stats([r["wrapper_s"] - alone(r) for r in end]),
        "pairs_without_alone_tail": [pair["index"] for pair in clean],
        "paired_delta_without_alone_tail_s": stats([pair["delta_s"] for pair in clean])}
    result["overhead_control"] = {
        "plain_wrapper_s": stats([r["wrapper_s"] for r in plain]), "end_wrapper_s": stats([r["wrapper_s"] for r in end]),
        "timeline_wrapper_s": stats([r["wrapper_s"] for r in timed]), "pairs": pairs,
        "paired_delta_s": stats([p["delta_s"] for p in pairs]),
        "median_difference_s": statistics.median(r["wrapper_s"] for r in end) - statistics.median(r["wrapper_s"] for r in plain),
        "median_difference_percent": 100 * (statistics.median(r["wrapper_s"] for r in end) / statistics.median(r["wrapper_s"] for r in plain) - 1),
        "plain_range_s": max(r["wrapper_s"] for r in plain) - min(r["wrapper_s"] for r in plain),
        "plain_main_span_s": stats([r["main_times_span_s"] for r in plain]), "end_main_span_s": stats([r["main_times_span_s"] for r in end])}

    reference = runs[plain[0]["label"]]
    same = {r["label"]: all(runs[r["label"]][a]["population"] == reference[a]["population"] for a in reference) for r in table if r["command"][1] == "Mist.slnx"}
    result["population"] = {
        "assemblies": {a: {"executions": r["rows"], "definitions": r["definitions"], "distinct_identity_tuples": len(r["population"]),
                           "outcomes": r["outcomes"], "property_rows_with_trial_count": r["trial_rows"], "property_trials": r["trial_sum"],
                           "trial_count_histogram": dict(sorted(collections.Counter(r["trials"].values()).items())),
                           "other_stdout_rows": r["other_stdout_rows"]} for a, r in reference.items()},
        "total_executions": sum(r["rows"] for r in reference.values()), "total_definitions": sum(r["definitions"] for r in reference.values()),
        "full_suite_attempts": len(same), "attempts_with_identical_population_multiset": sum(same.values()),
        "attempts_all_passed": sum(1 for r in table if r["non_passed"] == 0), "attempts": len(table),
        "property_trials_equal_across_full_attempts": len({tuple(sorted((a, r["trial_sum"]) for a, r in runs[l].items())) for l in same}) == 1}

    hosts = {}
    for label, record in recorder.items():
        processes = [host_row(p) for p in record["processes"]]
        hosts[label] = {"started": record["started"], "finished": record["finished"], "started_without_exit_record": len(record["started_without_exit_record"]),
                        "roles": dict(collections.Counter(p["role"].split(":")[0] if not p["role"].startswith("testhost") else p["role"] for p in processes)),
                        "testhosts": {p["role"][9:]: p for p in processes if p["role"].startswith("testhost:")},
                        "all_processes_allocated_bytes": sum(p["allocated_bytes"] for p in processes),
                        "all_processes_pause_s": sum(p["pause_s"] for p in processes)}
    result["hosts"] = hosts
    main_of = lambda label: hosts[label]["testhosts"]["Mist.Tests"]
    end_labels = [r["label"] for r in end]
    summary = {key: stats([main_of(l)[key] for l in end_labels]) for key in
               ("allocated_bytes", "pause_s", "elapsed_s", "cpu_s", "jit_s", "jit_methods", "pause_share_of_process_elapsed", "bytes_per_gen0", "pause_ms_per_collection")}
    for index, name in enumerate(("gen0", "gen1", "gen2")):
        summary[name] = stats([main_of(l)["gen"][index] for l in end_labels])
    summary["pause_over_trx_times_span"] = stats([main_of(l)["pause_s"] / runs[l][MAIN]["times_span_s"] for l in end_labels])
    summary["pause_over_wrapper"] = stats([main_of(r["label"])["pause_s"] / r["wrapper_s"] for r in end])
    summary["all_recorded_labels"] = {l: {"allocated_bytes": main_of(l)["allocated_bytes"], "gen": main_of(l)["gen"], "pause_s": main_of(l)["pause_s"],
                                          "elapsed_s": main_of(l)["elapsed_s"], "trx_times_span_s": runs[l][MAIN]["times_span_s"]} for l in hosts if "Mist.Tests" in hosts[l]["testhosts"]}
    result["main_host_low_overhead"] = summary

    history = next(p for p in gz(read, ACCEPTED + "/attribution.json.gz")["groups"][HISTORY_ATTEMPT]["process_counters"] if p["assembly"] == "Mist.Tests")
    old = {"allocated_bytes": history["allocated"], "gen": history["gc"], "pause_s": history["pauseTicks"] / 1e7, "cpu_s": history["cpuTicks"] / 1e7,
           "process_span_s": (history["finish"] - history["epoch"]) / history["frequency"], "source": "2f66b1d1e3f758cd45e3281fde05699789ef8840",
           "attempt": HISTORY_ATTEMPT, "path": ACCEPTED + "/attribution.json.gz"}
    old["bytes_per_gen0"] = old["allocated_bytes"] / old["gen"][0]
    old["pause_ms_per_collection"] = 1000 * old["pause_s"] / sum(old["gen"])
    old["pause_share_of_process_span"] = old["pause_s"] / old["process_span_s"]
    result["history_comparison"] = {"accepted_instrumented": old, "current_over_accepted": {
        "allocated_bytes": summary["allocated_bytes"]["median"] / old["allocated_bytes"], "pause_s": summary["pause_s"]["median"] / old["pause_s"],
        "gen0": summary["gen0"]["median"] / old["gen"][0], "gen1": summary["gen1"]["median"] / old["gen"][1], "gen2": summary["gen2"]["median"] / old["gen"][2]}}

    config = {}
    for label in [r["label"] for r in table if r["label"] in hosts]:
        for role, host in hosts[label]["testhosts"].items():
            key = json.dumps({"server_gc": host["server_gc"], "latency_mode": host["latency_mode"], "gcconfig": host["gcconfig"],
                              "appcontext": host["appcontext"], "env": host["env"], "processor_count": host["processor_count"],
                              "framework": host["framework"]}, sort_keys=True)
            entry = config.setdefault(role, {"distinct_configurations": {}, "tiering_events_by_timeline_attempt": {}, "jit": {}})
            entry["distinct_configurations"].setdefault(key, []).append(label)
            entry["jit"][label] = {"methods": host["jit_methods"], "jit_s": host["jit_s"]}
            if host["tiering_events"] != "not requested":
                entry["tiering_events_by_timeline_attempt"][label] = host["tiering_events"]
    result["configuration"] = {role: {"configurations": [{"attempts": labels, **json.loads(key)} for key, labels in entry["distinct_configurations"].items()],
                                      "tiering_events_by_timeline_attempt": entry["tiering_events_by_timeline_attempt"], "jit": entry["jit"]}
                               for role, entry in config.items()}
    result["configuration_sources"] = {"runtimeconfig": {d: h["runtimeconfig"] for d, h in environment["test_hosts"].items()},
                                       "msbuild_properties": {d: h["gc_or_tiering_msbuild_properties"] for d, h in environment["test_hosts"].items()},
                                       "xunit_runner_json": {d: h["xunit_runner_json"] for d, h in environment["test_hosts"].items()},
                                       "tracked_search": environment["tracked_configuration_search"]}

    timelines = {}
    for label in [r["label"] for r in table if r["variant"] == "timeline"]:
        process = next(p for p in recorder[label]["processes"] if host_role(p) == "testhost:Mist.Tests")
        timelines[label] = timeline_summary(timeline(process, runs[label][MAIN]["intervals_utc"]))
    result["timeline"] = timelines

    result["owner"] = {}
    for label, files in owner.items():
        allocated = {role: host["allocated_bytes"] for role, host in hosts[label]["testhosts"].items()}
        result["owner"][label] = owner_attempt(files, sites, allocated)
    first, second = result["owner"]["owner-1"]["Mist.Tests"]["per_site"], result["owner"]["owner-2"]["Mist.Tests"]["per_site"]
    setup_labels = [l for l, s in first.items() if s["category"] in SETUP and l in second]
    result["owner_reproducibility"] = {
        "setup_sites_in_both_full_runs": len(setup_labels),
        "setup_sites_only_in_one": len([l for l in set(first) ^ set(second) if (first.get(l) or second.get(l))["category"] in SETUP]),
        "same_count": sum(1 for l in setup_labels if first[l]["count"] == second[l]["count"]),
        "same_count_and_inclusive_bytes": sum(1 for l in setup_labels if (first[l]["count"], first[l]["inclusive"]) == (second[l]["count"], second[l]["inclusive"])),
        "setup_outermost_delta_bytes": result["owner"]["owner-2"]["Mist.Tests"]["setup_outermost_bytes"] - result["owner"]["owner-1"]["Mist.Tests"]["setup_outermost_bytes"],
        "body_outermost_delta_bytes": result["owner"]["owner-2"]["Mist.Tests"]["bodies_outermost_bytes"] - result["owner"]["owner-1"]["Mist.Tests"]["bodies_outermost_bytes"]}
    fixed1, fixed2 = result["owner"]["fixed-1"]["Mist.Tests"]["per_site"], result["owner"]["fixed-2"]["Mist.Tests"]["per_site"]
    fixed_setup = [l for l, s in fixed1.items() if s["category"] in SETUP]
    rows = []
    for l in sorted(fixed_setup, key=lambda l: -fixed1[l]["inclusive"]):
        a, b, f = fixed1[l], fixed2.get(l), first.get(l)
        rows.append({"label": l, "category": a["category"], "fixed1": [a["count"], a["inclusive"], a["min"], a["max"]],
                     "fixed2": [b["count"], b["inclusive"], b["min"], b["max"]] if b else None,
                     "full_owner1": [f["count"], f["inclusive"], f["min"], f["max"]] if f else None})
    comparable = [r for r in rows if r["fixed2"]]
    multi = [r for r in comparable if r["fixed1"][0] >= 2]
    result["owner_fixed_inputs"] = {
        "filter": next(a["command"] for a in attempts if a["label"] == "fixed-1"), "executions": runs["fixed-1"][MAIN]["rows"],
        "setup_sites": len(rows), "same_count_both_runs": sum(1 for r in comparable if r["fixed1"][0] == r["fixed2"][0]),
        "identical_count_and_bytes_both_runs": sum(1 for r in comparable if r["fixed1"][:2] == r["fixed2"][:2]),
        "sites_with_two_or_more_invocations": len(multi),
        "of_those_identical_min_and_max_both_runs": sum(1 for r in multi if r["fixed1"][2:] == r["fixed2"][2:]),
        "of_those_min_equals_max_in_fixed1": sum(1 for r in multi if r["fixed1"][2] == r["fixed1"][3]),
        "largest_relative_total_difference": max((abs(r["fixed1"][1] - r["fixed2"][1]) / r["fixed1"][1] for r in comparable if r["fixed1"][1] and r["fixed1"][0] == r["fixed2"][0]), default=0),
        "setup_outermost_bytes": [result["owner"][l]["Mist.Tests"]["setup_outermost_bytes"] for l in ("fixed-1", "fixed-2")],
        "bodies_outermost_bytes": [result["owner"][l]["Mist.Tests"]["bodies_outermost_bytes"] for l in ("fixed-1", "fixed-2")],
        "host_allocated_bytes": [result["owner"][l]["Mist.Tests"]["host_allocated_bytes_recorder"] for l in ("fixed-1", "fixed-2")],
        "rows": rows[:40]}

    trial_join = {"property_tests": 0, "matched_to_one_site": 0, "body_count_equals_trials": 0, "body_count_is_one": 0, "other": []}
    by_name = collections.defaultdict(list)
    for (project, _), site in sites.items():
        if site["Kind"].startswith("PropertyBody"):
            by_name[(ASSEMBLY[project].lower() + ".dll", site["Type"], site["Member"].split("/")[0])].append(site["label"])
    all_first = {l: s for files in result["owner"]["owner-1"].values() for l, s in files["per_site"].items()}
    per_method = collections.defaultdict(lambda: [0, 0])
    for assembly, run in runs["owner-1"].items():
        for definition, count in run["trials"].items():
            entry = per_method[(assembly, definition[1], definition[2])]
            entry[0] += 1
            entry[1] += count
    for (assembly, klass, method), (executions_, trials) in sorted(per_method.items()):
        trial_join["property_tests"] += 1
        simple = klass.rsplit(".", 1)[-1].replace("+", ".")
        labels = by_name.get((assembly, simple, method), [])
        if len(labels) != 1 or labels[0] not in all_first:
            continue
        trial_join["matched_to_one_site"] += 1
        count = all_first[labels[0]]["count"]
        if count == trials:
            trial_join["body_count_equals_trials"] += 1
        elif count == executions_:
            trial_join["body_count_is_one"] += 1
        elif len(trial_join["other"]) < 40:
            trial_join["other"].append([labels[0], executions_, trials, count])
    result["property_trials"] = {"by_assembly": {a: {"rows": r["trial_rows"], "trials": r["trial_sum"]} for a, r in runs["owner-1"].items()},
                                 "body_site_join_owner1": trial_join}
    result["body_file_concentration_owner1"] = body_files(result["owner"]["owner-1"]["Mist.Tests"]["per_site"],
                                                           result["owner"]["owner-1"]["Mist.Tests"]["host_allocated_bytes_recorder"])
    for label in result["owner"]:
        for project in result["owner"][label]:
            del result["owner"][label][project]["per_site"]

    result["site_map"] = site_map(read, {i: s for i, s in enumerate(all_sites)})
    result["site_index"] = {"sites": len(all_sites), "instrumented": len(sites),
                            "by_project_and_category": {f"{p}|{c}": n for (p, c), n in sorted(collections.Counter(
                                (s["Project"], category(s["Kind"], s["Member"])) for s in all_sites).items())}}

    tail = [{"label": r["label"], "variant": r["variant"], "wrapper_s": r["wrapper_s"], "main_times_span_s": r["main_times_span_s"], **r["longest_test"]}
            for r in table if r["command"][1] == "Mist.slnx"]
    early = [r for r in tail if r["class_alone_s"] < 2]
    late = [r for r in tail if r["class_alone_s"] >= 2]
    group = lambda rows: {"n": len(rows), "labels": [r["label"] for r in rows], "wrapper_s": stats([r["wrapper_s"] for r in rows]),
                          "main_span_s": stats([r["main_times_span_s"] for r in rows]),
                          "class_start_offset_s": stats([r["class_start_offset_s"] for r in rows]),
                          "class_alone_s": stats([r["class_alone_s"] for r in rows])} if rows else None
    result["secondary_tail_schedule"] = {"class": LONGEST[0], "named_test": LONGEST[1], "alone_threshold_s": 2, "attempts": tail,
                                         "overlapped": group(early), "ran_alone": group(late)}
    if early and late:
        result["secondary_tail_schedule"]["median_wrapper_difference_s"] = (
            statistics.median(r["wrapper_s"] for r in late) - statistics.median(r["wrapper_s"] for r in early))
        result["secondary_tail_schedule"]["median_main_span_difference_s"] = (
            statistics.median(r["main_times_span_s"] for r in late) - statistics.median(r["main_times_span_s"] for r in early))

    text = json.dumps(result, indent=1, sort_keys=True) + "\n"
    if args.out and args.out.endswith(".gz"):
        pathlib.Path(args.out).write_bytes(gzip.compress(text.encode(), compresslevel=9, mtime=0))
    elif args.out:
        pathlib.Path(args.out).write_text(text)
    else:
        sys.stdout.write(text)


if __name__ == "__main__":
    main()
