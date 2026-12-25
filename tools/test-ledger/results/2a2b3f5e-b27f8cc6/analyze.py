#!/usr/bin/env python3
"""MIST-3044 analysis: every reported number, from committed inputs only.

usage: analyze.py [--git <commit>] [--inputs <dir>] [--out <dir>]

Reads attempts.json.gz, executions.json.gz, builds.json.gz and sites.json beside this file (or from `git show <commit>:<path>`),
plus two delivered bundles by path for the accepted comparison figures. Writes results.json and TABLES.md into --out (default: here). --inputs reads another
extraction (a reviewer's own capture) instead; it needs an attempt labelled probe-1 and uses sites.json from this bundle.
"""
import argparse
import collections
import gzip
import json
import pathlib
import re
import statistics
import subprocess
import sys

sys.dont_write_bytecode = True

here = pathlib.Path(__file__).resolve().parent
repo = here.parents[3]
bundle = str(here.relative_to(repo))
sys.path.insert(0, str(repo / "tools/test-ledger/results/60f9a0f5-f82b0c72"))
import extract as trx  # noqa: E402

PRODUCTION = {"Mist.Core", "mist"}
PHASES = ["setup", "declare units", "ambient provider", "usings and newtype clones", "aliases and domains", "member signatures",
          "extensions, conformances, synthesis", "body binding"]
GROUPS = {"declaration": [0, 1], "ambient provider": [2], "signature, import and base population": [3, 4, 5, 6], "body binding": [7]}
# Accepted partition of the 2,809 builds at source 2f66b1d1: tools/test-ledger/results/9c9f8dee-f3717105/REPORT.md line 36.
ACCEPTED = {(0, 0, 0): 2, (0, 1, 0): 2442, (0, 2, 0): 24, (1, 0, 0): 2, (1, 38, 38): 1, (1, 39, 38): 332, (1, 40, 38): 3, (1, 41, 38): 1,
            (1, 42, 38): 1, (1, 218, 38): 1}
FULL = ("probe-1", "plain-1", "plain-2", "probe-2")
PROBED = ("probe-1", "probe-2")
HARNESS = ("harness-2", "harness-3", "harness-4")


def load(name, commit, inputs=None):
    data = subprocess.run(["git", "show", f"{commit}:{bundle}/{name}"], cwd=repo, capture_output=True, check=True).stdout if commit \
        else ((inputs or here) / name).read_bytes()
    return json.loads(gzip.decompress(data) if name.endswith(".gz") else data)


def outer(type_name):
    return type_name.split("+")[0]


def method_name(type_name, method):
    machine = re.search(r"\+<([^>]+)>d__", type_name)
    if method == "MoveNext" and machine:
        return machine.group(1)
    inner = re.match(r"<([^>]+)>", method)
    return inner.group(1) if inner else method


def short(type_name):
    return outer(type_name).rsplit(".", 1)[-1]


class Build:
    def __init__(self, row, data, process, attempt):
        self.attempt = attempt
        self.process = process["headers"]["entry"]
        self.command = process["headers"]["command"]
        get = dict(zip(data["row_columns"], row))
        self.units, self.stdlib, self.referenced = get["units"], get["stdlib_units"], get["referenced_units"]
        self.astless, self.chars, self.projects = get["astless_units"], get["chars"], get["projects"]
        self.has_std = get["has_standard_library"]
        self.project_name = data["strings"][get["project_name"]]
        self.ambient = data["strings"][get["ambient"]]
        self.marks, self.depth = get["marks"], get["depth"]
        self.bytes, self.ticks = get["phase_bytes"], get["phase_ticks"]
        self.self_ticks = get["begin_cost_ticks"]
        self.sequence = get["sequence"]
        self.frames = [data["frames"][i] for i in data["stacks"][get["stack"]]]
        production = []
        tests = []
        for frame in self.frames[:-1] if self.frames and self.frames[-1][0] not in PRODUCTION and not self.frames[-1][0].startswith(("Mist", "Storm")) else self.frames:
            (production if frame[0] in PRODUCTION else tests).append(frame)
        self.entry = "none"
        for frame in self.frames:
            if frame[0] not in PRODUCTION:
                break
            self.entry = short(frame[1]) + "." + method_name(frame[1], frame[2])
        self.helper = (short(tests[0][1]) + "." + method_name(tests[0][1], tests[0][2])) if tests else "(child process) " + self.entry
        self.helper_type = outer(tests[0][1]) if tests else None
        self.owner = (outer(tests[-1][1]), method_name(tests[-1][1], tests[-1][2])) if tests else None
        self.owner_assembly = tests[-1][0] if tests else None
        self.standard_helper = any(f[1] == "Mist.Tests.Helpers.StandardModelProbe" and f[2] == "Build" for f in self.frames)
        self.after_helper = None
        if self.standard_helper:
            index = next(i for i, f in enumerate(self.frames) if f[1] == "Mist.Tests.Helpers.StandardModelProbe")
            self.after_helper = outer(self.frames[index + 1][1])

    @property
    def shape(self):
        return (self.has_std, self.units, self.stdlib)

    @property
    def klass(self):
        if self.units == 0:
            return "zero-unit"
        if self.stdlib == 0:
            return "no stdlib, 1 unit" if self.units == 1 else "no stdlib, 2 units (1 referenced project)"
        if self.standard_helper:
            return "stdlib, Standard helper"
        ambient = self.ambient.rsplit(".", 1)[-1]
        if ambient == "AmbientTypeProviderV2":
            return "stdlib, driver, real CLR provider"
        if ambient == "StandardInteropAmbient":
            return "stdlib only, TypeInspector"
        return "stdlib, driver, stub or fixture provider"


def number(value):
    return f"{value:,}"


def table(out, title, header, rows, note=None):
    out.append(f"## {title}\n")
    if note:
        out.append(note + "\n")
    out.append("| " + " | ".join(header) + " |")
    out.append("|" + "|".join("---" if i == 0 or not all(re.fullmatch(r"[-+0-9.,%x ]*", str(r[i])) for r in rows) else "---:" for i in range(len(header))) + "|")
    for row in rows:
        out.append("| " + " | ".join(str(c) for c in row) + " |")
    out.append("")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--git")
    parser.add_argument("--out", default=str(here))
    parser.add_argument("--inputs")
    args = parser.parse_args()
    inputs = pathlib.Path(args.inputs).resolve() if args.inputs else None
    attempts = {a["label"]: a for a in load("attempts.json.gz", args.git, inputs)["attempts"]}
    executions = load("executions.json.gz", args.git, inputs)
    data = load("builds.json.gz", args.git, inputs)
    global FULL, PROBED, HARNESS
    FULL = tuple(label for label in FULL if label in executions["attempts"])
    PROBED = tuple(label for label in PROBED if label in data["attempts"])
    HARNESS = tuple(label for label in HARNESS if label in data["attempts"])
    sites = load("sites.json", args.git)
    definitions = trx.unsqueeze(executions["definitions"])
    results = {"schema": 1, "inputs_from": args.git or "working tree"}
    out = ["# MIST-3044 tables\n", "Generated by `analyze.py` from the committed inputs. Do not edit.\n"]

    # 1 attempts
    rows = []
    results["attempts"] = []
    for label, a in attempts.items():
        hot = [f"{p['name']} {p['pcpu']}%" for p in a.get("before", {}).get("dotnet_processes", []) if float(p["pcpu"]) >= 5]
        record = {"label": label, "variant": a["variant"], "exit": a.get("exit"), "elapsed_seconds": a.get("elapsed_seconds"),
                  "load_before": a.get("before", {}).get("loadavg"), "load_after": a.get("after", {}).get("loadavg"),
                  "busy_dotnet_before": hot, "exclusion": a.get("exclusion"), "ledger": a.get("ledger"),
                  "command": a.get("command"), "mist_core_sha256": a.get("mist_core_sha256"), "utc": a.get("before", {}).get("utc")}
        results["attempts"].append(record)
        load_text = lambda v: "" if not v else "/".join(f"{x:.1f}" for x in v)
        rows.append([label, a["variant"], record["utc"] or "", record["exit"], "" if record["elapsed_seconds"] is None else f"{record['elapsed_seconds']:.3f}",
                     load_text(record["load_before"]), load_text(record["load_after"]), "; ".join(hot) or "none", (record["mist_core_sha256"] or "")[:12],
                     record["exclusion"] or ""])
    table(out, "1. Attempts in order", ["Attempt", "Variant", "Start UTC", "Exit", "Wrapper s", "Load before 1/5/15 min", "Load after", "dotnet processes at 5% CPU or more before", "Mist.Core.dll SHA-256", "Exclusion"], rows,
          "Wrapper seconds cover the whole ledger subprocess (or the harness process). The host is shared; these times support no elapsed claim.")

    # 2 population
    populations = {}
    rows = []
    for label in FULL:
        multiset = collections.Counter()
        per = {}
        for packed in executions["attempts"][label]:
            raw = trx.unpack_trx(packed, definitions)
            outcomes = collections.Counter(r["outcome"] for r in raw["rows"])
            per[raw["assembly"]] = {"executions": len(raw["rows"]), "definitions": raw["definitions"], "outcomes": dict(outcomes)}
            for r in raw["rows"]:
                multiset[(tuple(r["definition"]), r["outcome"])] += 1
        populations[label] = multiset
        total = sum(v["executions"] for v in per.values())
        rows.append([label, number(total), number(sum(v["definitions"] for v in per.values()))] + [number(per[a]["executions"]) for a in sorted(per)]
                    + [number(sum(v["outcomes"].get("Passed", 0) for v in per.values())), number(total - sum(v["outcomes"].get("Passed", 0) for v in per.values()))])
        results.setdefault("population", {})[label] = per
    same = all(populations[label] == populations[FULL[0]] for label in FULL)
    results["population_multiset_identical_across_full_attempts"] = same
    assemblies = sorted(results["population"][FULL[0]])
    table(out, "2. Test population per full-suite attempt", ["Attempt", "Executions", "Definitions"] + assemblies + ["Passed", "Not passed"], rows,
          f"The (assembly, class, method, display name, outcome) multiset is {'identical' if same else 'NOT identical'} across the four attempts.")

    builds = {label: [Build(row, data, process, label) for process in data["attempts"][label] for row in process["rows"]] for label in data["attempts"]}

    # 3 counts
    rows = []
    results["build_counts"] = {}
    for label in PROBED:
        host = sum(1 for b in builds[label] if b.process == "testhost")
        child = len(builds[label]) - host
        processes = len(data["attempts"][label])
        incomplete = sum(1 for b in builds[label] if b.marks != 8)
        nested = sum(1 for b in builds[label] if b.depth != 1)
        results["build_counts"][label] = {"total": len(builds[label]), "test_host": host, "child_cli": child, "processes": processes,
                                          "incomplete": incomplete, "nested": nested}
        rows.append([label, number(len(builds[label])), number(host), child, processes, incomplete, nested])
    key = lambda b: (b.klass, b.shape, b.referenced, b.projects, b.ambient, b.helper, b.owner, b.process, b.chars)
    identical = all(collections.Counter(map(key, builds[label])) == collections.Counter(map(key, builds["probe-1"])) for label in PROBED)
    results["probed_attempts_identical_build_multiset"] = identical
    table(out, "3. Model builds per probed attempt", ["Attempt", "Builds", "In the Mist.Tests host", "In child mist CLI processes", "Processes that built", "Builds that did not reach the last mark", "Nested builds"], rows,
          f"The multiset of (class, shape, provider, helper, owner frame, process kind, source characters) is {'identical' if identical else 'NOT identical'} in the {len(PROBED)} probed attempts. Every later table uses probe-1 unless it says otherwise.")

    main_builds = builds["probe-1"]

    # 4 class partition
    classes = collections.Counter(b.klass for b in main_builds)
    order = ["zero-unit", "no stdlib, 1 unit", "no stdlib, 2 units (1 referenced project)", "stdlib, Standard helper", "stdlib, driver, stub or fixture provider",
             "stdlib, driver, real CLR provider", "stdlib only, TypeInspector"]
    results["classes"] = {name: classes.get(name, 0) for name in order}
    table(out, "4. Input classes", ["Class", "Builds", "Share"],
          [[name, number(classes.get(name, 0)), f"{100 * classes.get(name, 0) / len(main_builds):.2f}%"] for name in order] + [["**Total**", number(len(main_builds)), "100.00%"]])

    detail = collections.Counter((b.has_std, b.units, b.stdlib, b.referenced, b.projects, b.ambient, b.entry, b.process) for b in main_builds)
    results["class_detail"] = [list(k) + [v] for k, v in sorted(detail.items())]
    table(out, "5. Full input partition", ["HasStandardLibrary", "Units", "Stdlib units", "Referenced-project units", "Projects", "Ambient provider", "Production entry", "Process", "Builds"],
          [[k[0], k[1], k[2], k[3], k[4], "`" + k[5].replace("Mist.Tests.", "").replace("Mist.Backends.CSharpTranspiler.AmbientProvider.", "") + "`", "`" + k[6] + "`", k[7], number(v)]
           for k, v in sorted(detail.items(), key=lambda kv: (-kv[1], kv[0]))])

    # 6 accepted comparison
    current = collections.Counter(b.shape for b in main_builds)
    rows = []
    results["accepted_comparison"] = []
    for shape in sorted(set(ACCEPTED) | set(current)):
        rows.append([bool(shape[0]), shape[1], shape[2], number(ACCEPTED.get(shape, 0)), number(current.get(shape, 0)), f"{current.get(shape, 0) - ACCEPTED.get(shape, 0):+,}"])
        results["accepted_comparison"].append([list(shape), ACCEPTED.get(shape, 0), current.get(shape, 0)])
    rows.append(["**Total**", "", "", number(sum(ACCEPTED.values())), number(len(main_builds)), f"{len(main_builds) - sum(ACCEPTED.values()):+,}"])
    table(out, "6. Change from the accepted population", ["HasStandardLibrary", "Units", "Stdlib units", "Accepted at 2f66b1d1", "Now at 2a2b3f5e", "Change"], rows)

    # 7 callers
    helpers = collections.Counter((b.klass, b.helper) for b in main_builds)
    results["helpers"] = [[k[0], k[1], v] for k, v in sorted(helpers.items(), key=lambda kv: (-kv[1], kv[0]))]
    table(out, "7. Calling helper (the test-assembly frame nearest the build)", ["Class", "Helper frame", "Builds"],
          [[k[0], "`" + k[1] + "`", number(v)] for k, v in sorted(helpers.items(), key=lambda kv: (-kv[1], kv[0]))])

    # 8 reconciliation
    defs = collections.defaultdict(int)
    for packed in executions["attempts"]["probe-1"]:
        for r in trx.unpack_trx(packed, definitions)["rows"]:
            defs[(r["definition"][1], r["definition"][2])] += 1
    by_method = collections.defaultdict(set)
    test_classes = set()
    for klass, method in defs:
        by_method[method].add(klass)
        test_classes.add(klass)
    kinds = collections.Counter()
    owners = collections.Counter()
    for b in main_builds:
        if b.owner is None:
            b.owner_kind, b.owner_class = "child process", "(child mist CLI process)"
        elif b.owner in defs:
            b.owner_kind, b.owner_class = "test method", b.owner[0]
        elif b.owner[1] == ".ctor" and b.owner[0] in test_classes:
            b.owner_kind, b.owner_class = "test class constructor", b.owner[0]
        elif b.owner[1] == ".ctor":
            b.owner_kind, b.owner_class = "fixture constructor", b.owner[0]
        elif b.owner[1] == ".cctor":
            b.owner_kind, b.owner_class = "static initializer", b.owner[0]
        elif b.owner[1] in by_method:
            b.owner_kind, b.owner_class = "test method declared on a base class", b.owner[0]
        else:
            b.owner_kind, b.owner_class = "unmatched", b.owner[0]
        kinds[b.owner_kind] += 1
        owners[(b.owner_class, b.owner_kind)] += 1
    results["owner_kinds"] = dict(kinds)
    table(out, "8. Reconciliation with the test population (owner = outermost test-assembly frame)", ["Owner kind", "Builds"],
          [[k, number(v)] for k, v in sorted(kinds.items(), key=lambda kv: -kv[1])] + [["**Total**", number(sum(kinds.values()))]],
          "An owner is a test method when its (class, method) is a TRX definition of the same attempt.")
    methods_with = collections.Counter(b.owner for b in main_builds if b.owner_kind == "test method")
    executions_with = sum(defs[o] for o in methods_with)
    per_exec = sorted(methods_with[o] / defs[o] for o in methods_with)
    total_exec = sum(defs.values())
    results["reconciliation"] = {"test_methods_with_builds": len(methods_with), "test_methods_total": len(defs), "executions_of_those_methods": executions_with,
                                 "executions_total": total_exec, "builds_owned_by_test_methods": sum(methods_with.values()),
                                 "max_builds_per_execution": per_exec[-1], "median_builds_per_execution": statistics.median(per_exec),
                                 "methods_with_fewer_builds_than_executions": sum(1 for o in methods_with if methods_with[o] < defs[o]),
                                 "methods_with_more_builds_than_executions": sum(1 for o in methods_with if methods_with[o] > defs[o]),
                                 "methods_with_builds_equal_executions": sum(1 for o in methods_with if methods_with[o] == defs[o])}
    r = results["reconciliation"]
    table(out, "9. Test methods that own builds", ["Quantity", "Value"],
          [["Distinct (class, method) pairs in the population", number(r["test_methods_total"])], ["Executions in the population", number(r["executions_total"])],
           ["Pairs owning at least one build", number(r["test_methods_with_builds"])], ["Executions of those pairs", number(r["executions_of_those_methods"])],
           ["Builds owned by test methods", number(r["builds_owned_by_test_methods"])],
           ["Pairs with builds equal to executions", number(r["methods_with_builds_equal_executions"])],
           ["Pairs with more builds than executions", number(r["methods_with_more_builds_than_executions"])],
           ["Pairs with fewer builds than executions (shared or conditional builds)", number(r["methods_with_fewer_builds_than_executions"])],
           ["Median builds per execution over owning pairs", f"{r['median_builds_per_execution']:.3f}"], ["Maximum builds per execution", f"{r['max_builds_per_execution']:.3f}"]])
    class_rows = collections.defaultdict(lambda: collections.Counter())
    for b in main_builds:
        class_rows[(b.owner_class, b.owner_kind)][b.klass] += 1
    results["owner_classes"] = [[k[0], k[1], dict(v)] for k, v in sorted(class_rows.items())]
    table(out, "10. Builds by owning class", ["Owning class", "Owner kind", "Builds", "By input class"],
          [["`" + k[0].replace("Mist.Tests.", "") + "`", k[1], number(sum(v.values())), "; ".join(f"{name}: {count}" for name, count in sorted(v.items()))]
           for k, v in sorted(class_rows.items(), key=lambda kv: (-sum(kv[1].values()), kv[0]))],
          f"{len(class_rows)} owners. The complete list; nothing is truncated.")

    # 11 standard helper overlap
    helper_builds = [b for b in main_builds if b.standard_helper]
    stdlib_builds = [b for b in main_builds if b.stdlib > 0]
    historical = json.loads(gzip.decompress((repo / "tools/test-ledger/results/44314c04-d5dead48/derived.json.gz").read_bytes()))
    then = collections.Counter(outer(c["stack"][0]["type"]) for c in historical["calls"] if c["attempt"] == "attribution")
    now = collections.Counter(b.after_helper for b in helper_builds)
    results["standard_helper"] = {"builds": len(helper_builds), "stdlib_loading_builds": len(stdlib_builds), "outside_helper": len(stdlib_builds) - len(helper_builds),
                                  "accepted_builds_at_44314c04": sum(then.values()),
                                  "by_calling_type": [[name, then.get(name, 0), now.get(name, 0)] for name in sorted(set(then) | set(now))]}
    table(out, "11. Overlap with the Standard helper population", ["Calling type (frame after `StandardModelProbe.Build`)", "MIST-2496 at 44314c04", "Now", "Change"],
          [["`" + name.replace("Mist.Tests.", "") + "`", then.get(name, 0), now.get(name, 0), f"{now.get(name, 0) - then.get(name, 0):+d}"] for name in sorted(set(then) | set(now), key=lambda n: (now.get(n, 0) - then.get(n, 0), n))]
          + [["**Total**", sum(then.values()), sum(now.values()), f"{sum(now.values()) - sum(then.values()):+d}"]],
          f"{len(stdlib_builds)} builds load stdlib units; {len(helper_builds)} of them pass through `StandardModelProbe.Build` and are excluded from tables 15 to 17; {len(stdlib_builds) - len(helper_builds)} do not.")

    # 12 phase totals in the suite
    def phase_totals(items):
        totals_b, totals_t = [0] * 8, [0] * 8
        for b in items:
            for i in range(b.marks):
                totals_b[i] += b.bytes[i]
                totals_t[i] += b.ticks[i]
        return totals_b, totals_t

    results["suite_phase_totals"] = {}
    for label in PROBED:
        grand_b = sum(sum(b.bytes) for b in builds[label])
        grand_t = sum(sum(b.ticks) for b in builds[label])
        rows = []
        per_class = {}
        for name in order:
            items = [b for b in builds[label] if b.klass == name]
            if not items:
                continue
            tb, tt = phase_totals(items)
            grouped_b = {g: sum(tb[i] for i in idx) for g, idx in GROUPS.items()}
            grouped_t = {g: sum(tt[i] for i in idx) for g, idx in GROUPS.items()}
            per_class[name] = {"builds": len(items), "phase_bytes": tb, "phase_ticks": tt, "group_bytes": grouped_b, "group_ticks": grouped_t}
            rows.append([name, number(len(items)), number(sum(tb)), f"{100 * sum(tb) / grand_b:.2f}%", number(sum(tb) // len(items))]
                        + [number(grouped_b[g]) for g in GROUPS] + [f"{sum(tt) / 1e9:.3f}", f"{100 * sum(tt) / grand_t:.2f}%"])
        rows.append(["**Total**", number(len(builds[label])), number(grand_b), "100.00%", number(grand_b // len(builds[label]))]
                    + [number(sum(v["group_bytes"][g] for v in per_class.values())) for g in GROUPS] + [f"{grand_t / 1e9:.3f}", "100.00%"])
        results["suite_phase_totals"][label] = {"classes": per_class, "bytes": grand_b, "ticks": grand_t}
        table(out, f"12{'ab'[PROBED.index(label)]}. Owner-thread allocated bytes and inclusive time by class in the suite, {label}",
              ["Class", "Builds", "Allocated bytes", "Share of bytes", "Bytes per build"] + [g + " bytes" for g in GROUPS] + ["Inclusive thread s", "Share of time"], rows,
              "Bytes are allocated by the building thread between marks. Seconds are that thread's elapsed Stopwatch time inside the build, which includes time it spent suspended for garbage collections triggered by any thread, on a host with competing load; they are summed over parallel threads and are not wall time.")

    # 13 phases per class per build (suite)
    rows = []
    results["suite_phase_distribution"] = {}
    for name in order:
        items = [b for b in main_builds if b.klass == name and b.marks == 8]
        if not items:
            continue
        results["suite_phase_distribution"][name] = {}
        for i, phase in enumerate(PHASES):
            values = sorted(b.bytes[i] for b in items)
            times = sorted(b.ticks[i] for b in items)
            results["suite_phase_distribution"][name][phase] = {"bytes_min": values[0], "bytes_median": statistics.median(values), "bytes_max": values[-1],
                                                                 "bytes_sum": sum(values), "ticks_median": statistics.median(times)}
            rows.append([name, phase, len(items), number(values[0]), number(int(statistics.median(values))), number(values[-1]), number(sum(values)),
                         f"{statistics.median(times) / 1e3:.1f}"])
    table(out, "13. Per-build phase distribution by class in the suite (probe-1)", ["Class", "Phase", "Builds", "Min bytes", "Median bytes", "Max bytes", "Sum bytes", "Median microseconds"], rows)

    # 14 harness
    rows, control_rows = [], []
    results["harness"] = {}
    for label in HARNESS:
        warmups = attempts[label]["warmups"]
        process = data["attempts"][label][0]
        control_rows.append([label, "harness", process["control"][0], process["control"][1], process["control"][2], f"{process['control'][3] / process['control'][0]:.1f}",
                             process["control"][4], process["control"][5], process["control"][6], process["trailer"][0], f"{process['trailer'][1] / 1e6:.3f}"])
        by_input = collections.defaultdict(list)
        for b in sorted(builds[label], key=lambda b: b.sequence):
            by_input[b.project_name].append(b)
        results["harness"][label] = {"control": process["control"], "inputs": {}}
        for name, items in by_input.items():
            measured = items[warmups:]
            entry = {"builds": len(items), "measured": len(measured), "units": items[0].units, "stdlib_units": items[0].stdlib, "chars": items[0].chars,
                     "ambient": items[0].ambient, "phases": []}
            for i, phase in enumerate(PHASES):
                values = sorted(b.bytes[i] for b in measured)
                times = sorted(b.ticks[i] for b in measured)
                entry["phases"].append({"phase": phase, "bytes_min": values[0], "bytes_median": statistics.median(values), "bytes_max": values[-1],
                                        "ns_min": times[0], "ns_median": statistics.median(times), "ns_max": times[-1]})
            totals = sorted(sum(b.bytes) for b in measured)
            total_times = sorted(sum(b.ticks) for b in measured)
            entry["total"] = {"bytes_min": totals[0], "bytes_median": statistics.median(totals), "bytes_max": totals[-1],
                              "ns_min": total_times[0], "ns_median": statistics.median(total_times), "ns_max": total_times[-1],
                              "first_build_bytes": sum(items[0].bytes), "first_build_ns": sum(items[0].ticks)}
            results["harness"][label]["inputs"][name] = entry
    names = list(results["harness"][HARNESS[0]]["inputs"]) if HARNESS else []
    for name in names:
        first = results["harness"][HARNESS[0]]["inputs"][name]
        for i, phase in enumerate(PHASES + ["**whole build**"]):
            cells = []
            for label in HARNESS:
                e = results["harness"][label]["inputs"][name]
                p = e["phases"][i] if i < 8 else e["total"]
                spread = "" if p["bytes_min"] == p["bytes_max"] else f" ({number(p['bytes_min'])}-{number(p['bytes_max'])})"
                cells += [number(int(p["bytes_median"])) + spread, f"{p['ns_median'] / 1e3:.1f}"]
            rows.append([name if i == 0 else "", phase] + cells)
    table(out, "14. Fixed owned inputs: phase cost per build", ["Input", "Phase"] + [c for label in HARNESS for c in (f"{label} median bytes (min-max if they differ)", f"{label} median microseconds")], rows,
          "Each harness process builds every input 5 warm-up times and then 30 measured times on its main thread. Bytes are owner-thread allocated bytes; where no range is shown, all 30 measured builds allocated exactly the same number of bytes.")
    if HARNESS:
      table(out, "14b. Fixed inputs: identity", ["Input", "Units", "Stdlib units", "Non-stdlib source characters", "Ambient provider", "First build bytes (cold)", "First build ms (cold)"],
            [[name, e["units"], e["stdlib_units"], number(e["chars"]), "`" + e["ambient"] + "`", number(e["total"]["first_build_bytes"]), f"{e['total']['first_build_ns'] / 1e6:.1f}"]
             for name, e in results["harness"][HARNESS[0]]["inputs"].items()])

    # 15 controls
    suite_controls = []
    results["controls"] = {}
    for label in PROBED + tuple(l for l in ("smoke-1",) if l in data["attempts"]):
        for process in data["attempts"][label]:
            c = process["control"]
            suite_controls.append([label, process["headers"]["entry"], c[0], c[1], c[2], f"{c[3] / c[0]:.1f}", c[4], c[5], c[6], process["trailer"][0] if process["trailer"] else "absent",
                                   f"{process['trailer'][1] / 1e6:.3f}" if process["trailer"] else ""])
    all_controls = [process["control"] for label in data["attempts"] for process in data["attempts"][label]]
    results["controls"] = {"processes": len(all_controls), "empty_bracket_bytes_all_zero": all(c[1] == 0 and c[2] == 0 for c in all_controls),
                           "known_128_bytes_all_exact": all(c[5] == 128 and c[6] == 128 for c in all_controls),
                           "trailers_present": sum(1 for label in data["attempts"] for p in data["attempts"][label] if p["trailer"]),
                           "trailer_counts_equal_rows": all(p["trailer"] and p["trailer"][0] == len(p["rows"]) for label in data["attempts"] for p in data["attempts"][label])}
    table(out, "15. Probe controls per process", ["Attempt", "Process", "Brackets", "Empty bracket bytes (sum)", "Empty bracket bytes (max)", "Empty bracket mean ns", "Empty bracket max ns", "`new byte[100]` min bytes", "max bytes", "Trailer build count", "Probe self ms (thread-summed)"],
          suite_controls + control_rows)

    # 16 overhead
    rows = []
    results["overhead"] = {}
    for label in PROBED:
        host = [p for p in data["attempts"][label] if p["headers"]["entry"] == "testhost"][0]
        begin = sum(b.self_ticks for b in builds[label] if b.process == "testhost")
        results["overhead"][label] = {"host_builds": len(host["rows"]), "self_ns": host["trailer"][1], "begin_ns": begin,
                                      "self_ns_per_build": host["trailer"][1] / len(host["rows"]),
                                      "build_inclusive_ns": sum(sum(b.ticks) for b in builds[label] if b.process == "testhost")}
        o = results["overhead"][label]
        rows.append([label, number(o["host_builds"]), f"{o['self_ns'] / 1e9:.3f}", f"{o['begin_ns'] / 1e9:.3f}", f"{o['self_ns_per_build'] / 1e3:.0f}", f"{o['build_inclusive_ns'] / 1e9:.3f}"])
    plain = sorted(attempts[l]["elapsed_seconds"] for l in ("plain-1", "plain-2") if l in attempts) or [float("nan")] * 2
    probe = sorted(attempts[l]["elapsed_seconds"] for l in PROBED) * (2 if len(PROBED) == 1 else 1)
    results["overhead"]["wrapper"] = {"plain": plain, "probe": probe}
    table(out, "16. Probe overhead control", ["Attempt", "Host builds", "Probe self s (thread-summed)", "of which stack capture and record setup s", "Self microseconds per build", "Build inclusive thread s"], rows,
          f"Probe self time is measured by the probe around its own entry (stack capture, record formatting) and exit (locked write and flush), outside the phase readings. It is summed over parallel threads and includes any GC suspension that landed inside it. Wrapper times: unprobed {plain[0]:.3f} and {plain[1]:.3f} s, probed {probe[0]:.3f} and {probe[1]:.3f} s; the two ranges overlap, so the wrapper cannot resolve an effect of this size on this host.")

    # 17 site map
    site_rows = []
    outside = [b for b in main_builds if b.stdlib > 0 and not b.standard_helper]
    matched = collections.defaultdict(list)
    unmatched = []
    for b in outside:
        hits = []
        for site in sites["sites"]:
            m = site["match"]
            if "command_contains" in m:
                ok = b.owner is None and any(m["command_contains"] in part for part in b.command)
            else:
                ok = b.owner is not None and b.owner[0] == m["owner_class"] and (m.get("owner_methods") is None or b.owner[1] in m["owner_methods"])
            if ok:
                hits.append(site["id"])
        if len(hits) == 1:
            matched[hits[0]].append(b)
        else:
            unmatched.append((b.owner, b.command, hits))
    results["site_map"] = {"builds_outside_helper": len(outside), "unmatched_or_ambiguous": [list(map(str, u)) for u in unmatched], "sites": []}
    judgement = collections.Counter()
    judgement_bytes = collections.Counter()
    judgement_ticks = collections.Counter()
    for site in sites["sites"]:
        items = matched.get(site["id"], [])
        total = sum(sum(b.bytes) for b in items)
        ticks = sum(sum(b.ticks) for b in items)
        judgement_ticks[site["judgement"]] += ticks
        results["site_map"]["sites"].append({"id": site["id"], "builds": len(items), "expected_builds": site["builds"], "bytes": total, "ns": ticks, "judgement": site["judgement"],
                                             "units": sorted(b.units for b in items)})
        judgement[site["judgement"]] += len(items)
        judgement_bytes[site["judgement"]] += total
        site_rows.append([site["id"], "`" + site["site"] + "`", site["tier"], len(items), site["builds"], ",".join(str(b.units) for b in sorted(items, key=lambda b: b.units)),
                          items[0].ambient.rsplit(".", 1)[-1].replace("CompilerDriverExternalAssemblyTests+", "") if items else "", number(total), f"{ticks / 1e9:.3f}", site["judgement"]])
    results["site_map"]["by_judgement"] = {k: {"builds": judgement[k], "bytes": judgement_bytes[k], "ns": judgement_ticks[k]} for k in judgement}
    results["site_map"]["all_counts_match_map"] = all(s["builds"] == s["expected_builds"] for s in results["site_map"]["sites"]) and not unmatched
    table(out, "17. Stdlib-loading builds outside the Standard helper, by site", ["Site", "Calling site", "Tier", "Observed builds", "Builds the map expects", "Units", "Ambient provider", "Model-build bytes", "Inclusive thread s", "Judgement"], site_rows,
          f"{len(outside)} builds; {len(unmatched)} unmatched or ambiguous. `SITES.md` holds what each site's assertions read.")
    table(out, "17b. Outside-helper builds by judgement", ["Judgement", "Builds", "Model-build bytes", "Inclusive thread s"],
          [[k, judgement[k], number(judgement_bytes[k]), f"{judgement_ticks[k] / 1e9:.3f}"] for k in sorted(judgement)]
          + [["**Total**", sum(judgement.values()), number(sum(judgement_bytes.values())), f"{sum(judgement_ticks.values()) / 1e9:.3f}"]])

    # 18 suite against isolation
    pairs = {"no stdlib, 1 unit": ["shell-small", "shell-median", "shell-large"], "no stdlib, 2 units (1 referenced project)": ["shell-referenced"],
             "stdlib, driver, stub or fixture provider": ["standard-stub"], "stdlib, Standard helper": ["standard-stub"],
             "stdlib, driver, real CLR provider": ["standard-clr"]}
    rows = []
    results["suite_against_isolation"] = []
    for name, fixed_inputs in pairs.items() if HARNESS else []:
        for label in PROBED:
            items = [b for b in builds[label] if b.klass == name and b.process == "testhost"]
            suite_ns = statistics.median(sum(b.ticks) for b in items)
            suite_bytes = statistics.median(sum(b.bytes) for b in items)
            for fixed in fixed_inputs:
                isolated = [results["harness"][h]["inputs"][fixed]["total"] for h in HARNESS]
                low, high = min(i["ns_median"] for i in isolated), max(i["ns_median"] for i in isolated)
                results["suite_against_isolation"].append({"class": name, "attempt": label, "host_builds": len(items), "suite_median_ns": suite_ns,
                                                           "suite_median_bytes": suite_bytes, "input": fixed, "isolated_median_ns": [low, high],
                                                           "isolated_bytes": isolated[0]["bytes_median"], "ratio": [suite_ns / high, suite_ns / low]})
                rows.append([name, label, number(len(items)), number(int(suite_bytes)), f"{suite_ns / 1e6:.3f}", fixed, number(int(isolated[0]["bytes_median"])),
                             f"{low / 1e6:.3f}-{high / 1e6:.3f}", f"{suite_ns / high:.1f}x-{suite_ns / low:.1f}x"])
    table(out, "18. Whole-build time in the suite against the same class in isolation (Mist.Tests host builds only)",
          ["Class", "Attempt", "Host builds", "Suite median bytes", "Suite median ms", "Fixed input", "Isolated bytes", "Isolated median ms (three processes)", "Suite time / isolated time"], rows,
          "The suite figure is the building thread's elapsed time while about 18 test threads run and collect; the isolated figure is one thread in a process that does nothing else. Both ran on a host with competing load. The Standard helper class is compared with the stub-provider input because the two differ only in the provider's exception shell.")

    # 19 share of host allocation
    reference = {"median": 122_683_392_640, "min": 122_502_894_232, "max": 123_008_925_760,
                 "source": "tools/test-ledger/results/60f9a0f5-f82b0c72/REPORT.md, main Mist.Tests host at 60f9a0f5 (five recorder-only samples for the median, twelve attempts for the range)"}
    rows = []
    results["host_share"] = {"reference": reference, "attempts": {}}
    for label in PROBED:
        host = [b for b in builds[label] if b.process == "testhost"]
        total = sum(sum(b.bytes) for b in host)
        entry = {"host_build_bytes": total, "share_of_reference_median": total / reference["median"], "classes": {}}
        for name in order:
            items = [b for b in host if b.klass == name]
            if items:
                part = sum(sum(b.bytes) for b in items)
                binding = sum(b.bytes[7] for b in items)
                entry["classes"][name] = {"builds": len(items), "bytes": part, "body_binding_bytes": binding}
                rows.append([label, name, number(len(items)), number(part), f"{100 * part / reference['median']:.2f}%", number(binding), f"{100 * binding / reference['median']:.2f}%"])
        rows.append([label, "**All host builds**", number(len(host)), number(total), f"{100 * total / reference['median']:.2f}%",
                     number(sum(b.bytes[7] for b in host)), f"{100 * sum(b.bytes[7] for b in host) / reference['median']:.2f}%"])
        results["host_share"]["attempts"][label] = entry
    table(out, "19. Model-build bytes in the Mist.Tests host against that host's total allocation", ["Attempt", "Class", "Host builds", "Build bytes", "Share of reference host total", "of which body binding", "Body binding share"], rows,
          f"Reference host total: {number(reference['median'])} bytes ({number(reference['min'])}-{number(reference['max'])}), measured by MIST-3043 at 60f9a0f5, not at this revision: {reference['source']}. Eight Source and Test files differ between the two revisions and the host ran 25,465 executions then against 25,469 now, so the shares are indicative.")

    # 20 stdlib floor
    rows = []
    results["stdlib_floor"] = {}
    for label in PROBED:
        items = [b for b in builds[label] if b.stdlib > 0]
        binding = sorted(b.bytes[7] for b in items)
        signatures = sorted(b.bytes[5] for b in items)
        floor = binding[0] * len(items)
        results["stdlib_floor"][label] = {"builds": len(items), "body_binding_min": binding[0], "body_binding_median": statistics.median(binding), "body_binding_max": binding[-1],
                                          "member_signatures_min": signatures[0], "floor_bytes": floor, "body_binding_sum": sum(binding),
                                          "all_build_bytes": sum(sum(b.bytes) for b in builds[label])}
        rows.append([label, len(items), number(binding[0]), number(int(statistics.median(binding))), number(binding[-1]), number(signatures[0]), number(floor),
                     f"{100 * floor / sum(sum(b.bytes) for b in builds[label]):.2f}%"])
    fixed = results["harness"][HARNESS[0]]["inputs"] if HARNESS else None
    table(out, "20. Body binding in stdlib-loading builds", ["Attempt", "Stdlib-loading builds", "Min body-binding bytes", "Median", "Max", "Min member-signature bytes", "Min body-binding bytes x builds", "Share of all counted build bytes"], rows,
          None if not fixed else f"The fixed input `standard-stub`, whose own unit is {number(fixed['standard-stub']['chars'])} characters, binds bodies in {number(int(fixed['standard-stub']['phases'][7]['bytes_median']))} bytes; the fixed input `shell-small` ({number(fixed['shell-small']['chars'])} characters, no stdlib units) binds bodies in {number(int(fixed['shell-small']['phases'][7]['bytes_median']))} bytes.")

    target = pathlib.Path(args.out)
    (target / "results.json").write_text(json.dumps(results, indent=1, sort_keys=True) + "\n")
    (target / "TABLES.md").write_text("\n".join(out).rstrip("\n") + "\n")
    print(json.dumps({"builds": results["build_counts"], "classes": results["classes"], "owner_kinds": results["owner_kinds"],
                      "identical": identical, "population_same": same, "site_map_ok": results["site_map"]["all_counts_match_map"],
                      "unmatched": results["site_map"]["unmatched_or_ambiguous"][:5]}, indent=1))


if __name__ == "__main__":
    main()
