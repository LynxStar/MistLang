#!/usr/bin/env python3
"""MIST-3042 normalised projection of ledger attempts (schema mist3042-rows-1).

  normalize.py write    <rows.json.gz> <attempt.json>...   project raw ledgers, then validate
  normalize.py validate <rows.json.gz> <attempt.json>...   re-read raw TRX and compare every row
  normalize.py load     <rows.json.gz>                     print a decoded summary

Every UnitTestResult of every TRX of every attempt is kept in TRX order with its definition
reference, testName, outcome, duration, startTime and endTime; the validator rebuilds those six
original strings for every row and compares them with the raw XML, together with definition
identities, entry counts, run times and counters. Definitions are stored once per distinct
population in canonical sorted order, because the adapter's TRX definition order differs
between otherwise identical runs. SCHEMA.md lists the XML that is not retained.
"""
from collections import Counter
import gzip
import hashlib
import json
import os
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from profile_codec import duration_text, duration_ticks, stamp, ticks  # accepted codec, unchanged

SCHEMA = "mist3042-rows-1"
NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
EXPECTED = ["mist.cli.tests.dll", "mist.tests.dll", "storm.consumerintegration.tests.dll",
            "storm.sourcegenerator.tests.dll"]
REPO = Path(__file__).resolve().parents[4]
ATTEMPT_KEYS = ("schema", "label", "stratum", "warmup", "instrumentation", "utc", "source", "dirty",
                "diff_sha256", "preparation", "before", "command", "environment", "ledger_pid", "exit",
                "elapsed_seconds", "after", "ledger", "raw", "summary", "failures",
                "build_reported_elapsed", "ledger_outcome", "exclusion")


def sha(data):
    return hashlib.sha256(data).hexdigest()


def canonical(obj):
    return json.dumps(obj, ensure_ascii=True, separators=(",", ":"), sort_keys=True).encode()


def deltas(values):
    previous, output = 0, []
    for value in values:
        output.append(value - previous)
        previous = value
    return output


def undeltas(values):
    total, output = 0, []
    for value in values:
        total += value
        output.append(total)
    return output


def definition_row(definition):
    method = definition.find("t:TestMethod", NS)
    return [definition.get("id"), definition.get("name"),
            method.get("className") if method is not None else None,
            method.get("name") if method is not None else None]


def fold(rows):
    """Drop a display name that is exactly className.method; unfold() restores it."""
    return [[r[0], None if r[1] == f"{r[2]}.{r[3]}" else r[1], r[2], r[3]] for r in rows]


def unfold(rows):
    return [[r[0], f"{r[2]}.{r[3]}" if r[1] is None else r[1], r[2], r[3]] for r in rows]


def raw_rows(root):
    """The six retained original strings of every result, in TRX order."""
    return [[r.get("testId"), r.get("testName"), r.get("outcome"), r.get("duration"),
             r.get("startTime"), r.get("endTime")] for r in root.findall("t:Results/t:UnitTestResult", NS)]


def output_node(element):
    if element is None:
        return None
    return [element.tag.split("}")[-1], dict(sorted(element.attrib.items())), element.text,
            [output_node(child) for child in element]]


def project_assembly(path, populations):
    raw = path.read_bytes()
    root = ET.fromstring(raw)
    definitions = root.findall("t:TestDefinitions/t:UnitTest", NS)
    storages = sorted({Path(d.get("storage")).name for d in definitions})
    rows = sorted((definition_row(d) for d in definitions), key=canonical)
    key = sha(canonical([storages, rows]))
    if key not in populations:
        populations[key] = {"sha256": key, "storages": storages, "definitions": fold(rows)}
        assert unfold(populations[key]["definitions"]) == rows
    index = {row[0]: i for i, row in enumerate(rows)}
    names = [row[1] for row in rows]
    results = root.findall("t:Results/t:UnitTestResult", NS)
    zones, outcomes = [], []
    columns = {name: [] for name in ("definition", "outcome", "zone", "duration", "start", "end_residual")}
    exceptions, verbatim, nonpassing = [], [], []
    for ordinal, result in enumerate(results):
        definition = index[result.get("testId")]
        begin, end = ticks(result.get("startTime", "")), ticks(result.get("endTime", ""))
        duration = duration_ticks(result.get("duration", ""))
        if begin is None or end is None or duration is None or begin[1] != end[1]:
            verbatim.append([ordinal, dict(sorted(result.attrib.items()))])
            begin, end, duration = begin or (0, "Z"), end or (0, "Z"), duration or 0
        if begin[1] not in zones:
            zones.append(begin[1])
        if result.get("outcome") not in outcomes:
            outcomes.append(result.get("outcome"))
        if result.get("testName") != names[definition]:
            exceptions.append([ordinal, result.get("testName")])
        columns["definition"].append(definition)
        columns["outcome"].append(outcomes.index(result.get("outcome")))
        columns["zone"].append(zones.index(begin[1]))
        columns["duration"].append(duration)
        columns["start"].append(begin[0])
        columns["end_residual"].append(end[0] - begin[0] - duration)
        if result.get("outcome") != "Passed" or result.find("t:Output/t:ErrorInfo", NS) is not None:
            nonpassing.append([ordinal, dict(sorted(result.attrib.items())), output_node(result.find("t:Output", NS))])
    origin = min(columns["start"], default=0)
    packed = {"definition": deltas(columns["definition"]), "duration": columns["duration"],
              "start": deltas([value - origin for value in columns["start"]]),
              "end_residual": columns["end_residual"]}
    for name in ("outcome", "zone"):
        packed[name] = columns[name][0] if len(set(columns[name])) == 1 else columns[name]
    counters = root.find("t:ResultSummary/t:Counters", NS)
    summary = root.find("t:ResultSummary", NS)
    times = root.find("t:Times", NS)
    stat = path.stat()
    return {"trx": path.name, "population": key, "root": dict(sorted(root.attrib.items())),
            "times": dict(sorted(times.attrib.items())) if times is not None else None,
            "counters": dict(sorted(counters.attrib.items())) if counters is not None else None,
            "summary_outcome": summary.get("outcome") if summary is not None else None,
            "entries": len(root.findall("t:TestEntries/t:TestEntry", NS)),
            "results": len(results), "zones": zones, "outcomes": outcomes, "origin_ticks": origin,
            "columns": packed, "test_name_exceptions": exceptions, "verbatim_rows": verbatim,
            "nonpassing": nonpassing,
            "raw": {"path": str(path.relative_to(REPO)), "bytes": len(raw), "sha256": sha(raw),
                    "birth_unix": stat.st_birthtime, "mtime_ns": stat.st_mtime_ns}}


def file_times(ledger):
    rows = {".": {"birth_unix": ledger.stat().st_birthtime, "mtime_ns": ledger.stat().st_mtime_ns}}
    for path in sorted(ledger.rglob("*")):
        if path.is_file():
            stat = path.stat()
            rows[str(path.relative_to(ledger))] = {"birth_unix": stat.st_birthtime, "mtime_ns": stat.st_mtime_ns,
                                                   "bytes": stat.st_size}
    return rows


def project(attempt_paths):
    populations, attempts = {}, []
    records = sorted((json.loads(path.read_text()) for path in attempt_paths), key=lambda record: record["utc"])
    for record in records:
        attempt = {key: record[key] for key in ATTEMPT_KEYS if key in record}
        attempt["unretained_attempt_keys"] = sorted(set(record) - set(ATTEMPT_KEYS))
        gate = REPO / "TestResults/profile/attempts" / (record["label"] + ".gate.json")
        attempt["quiet_gate"] = json.loads(gate.read_text()) if gate.exists() else None
        if "ledger" in record:
            ledger = REPO / record["ledger"]
            attempt["assemblies"] = [project_assembly(path, populations) for path in sorted((ledger / "trx").glob("*.trx"))]
            present = sorted(storage for a in attempt["assemblies"] for storage in populations[a["population"]]["storages"])
            attempt["missing_assemblies"] = sorted(set(EXPECTED) - set(present))
            attempt["unexpected_assemblies"] = sorted(set(present) - set(EXPECTED))
            attempt["ledger_file_times"] = file_times(ledger)
            env = (ledger / "env.txt").read_text()
            attempt["ledger_env_head"] = env.split("\n--- git status --short")[0].splitlines()
            attempt["ledger_env_tail"] = [line for line in env.splitlines() if re.match(r"(build |outcome:)", line)]
            log = (ledger / "test.log").read_text(errors="replace")
            attempt["console_assembly_lines"] = re.findall(r"^(?:Passed|Failed|Skipped)!.*$", log, re.M)
            attempt["console_nonpassing"] = re.findall(r"^.*(?:\[FAIL\]|\[SKIP\]|Error Message|seed|Seed|Replay).*$", log, re.M)
        attempts.append(attempt)
    return {"schema": SCHEMA, "populations": populations, "attempts": attempts}


def decode_assembly(assembly, populations):
    """Rebuild [testId, testName, outcome, duration, startTime, endTime] strings for every row."""
    definitions = unfold(populations[assembly["population"]]["definitions"])
    columns = assembly["columns"]
    count = assembly["results"]
    definition = undeltas(columns["definition"])
    start = [value + assembly["origin_ticks"] for value in undeltas(columns["start"])]
    outcome = columns["outcome"] if isinstance(columns["outcome"], list) else [columns["outcome"]] * count
    zone = columns["zone"] if isinstance(columns["zone"], list) else [columns["zone"]] * count
    exceptions = dict(assembly["test_name_exceptions"])
    verbatim = dict(assembly["verbatim_rows"])
    rows = []
    for i in range(count):
        if i in verbatim:
            a = verbatim[i]
            rows.append([a.get("testId"), a.get("testName"), a.get("outcome"), a.get("duration"),
                         a.get("startTime"), a.get("endTime")])
            continue
        d = definitions[definition[i]]
        z = assembly["zones"][zone[i]]
        end = start[i] + columns["duration"][i] + columns["end_residual"][i]
        rows.append([d[0], exceptions.get(i, d[1]), assembly["outcomes"][outcome[i]],
                     duration_text(columns["duration"][i]), stamp(start[i], z), stamp(end, z)])
    return rows


def load(path):
    package = json.loads(gzip.decompress(Path(path).read_bytes()))
    assert package["schema"] == SCHEMA
    return package


def validate(package, attempt_paths):
    labels = {json.loads(path.read_text())["label"] for path in attempt_paths}
    report = []
    for attempt in package["attempts"]:
        if attempt["label"] not in labels or "ledger" not in attempt:
            continue
        ledger = REPO / attempt["ledger"]
        paths = sorted((ledger / "trx").glob("*.trx"))
        checks = {"label": attempt["label"], "trx_files_match": [p.name for p in paths] == [a["trx"] for a in attempt["assemblies"]],
                  "assemblies": []}
        for path, assembly in zip(paths, attempt["assemblies"]):
            raw = path.read_bytes()
            root = ET.fromstring(raw)
            original = raw_rows(root)
            decoded = decode_assembly(assembly, package["populations"])
            definitions = sorted((definition_row(d) for d in root.findall("t:TestDefinitions/t:UnitTest", NS)), key=canonical)
            counters = root.find("t:ResultSummary/t:Counters", NS)
            outcomes = Counter(row[2] for row in original)
            counter_ok = counters is not None and int(counters.get("total")) == len(original) == int(counters.get("executed")) + outcomes["NotExecuted"]
            for outcome, key in (("Passed", "passed"), ("Failed", "failed")):
                counter_ok = counter_ok and int(counters.get(key, "0")) == outcomes[outcome]
            multiplicity = Counter(Counter(row[0] for row in original).values())
            spans = [(ticks(row[4]), ticks(row[5])) for row in original]
            times = root.find("t:Times", NS)
            checks["assemblies"].append({
                "trx": path.name, "raw_sha256_matches": sha(raw) == assembly["raw"]["sha256"],
                "rows": len(original), "exact_rows": decoded == original,
                "first_mismatch": next((i for i, (a, b) in enumerate(zip(decoded, original)) if a != b), None),
                "definitions": len(definitions),
                "exact_definitions": definitions == unfold(package["populations"][assembly["population"]]["definitions"]),
                "all_definitions_executed": {d[0] for d in definitions} == {row[0] for row in original},
                "entries_match": len(root.findall("t:TestEntries/t:TestEntry", NS)) == assembly["entries"],
                "outcomes": dict(sorted(outcomes.items())), "counters_match_rows": bool(counter_ok),
                "counters_exact": dict(sorted(counters.attrib.items())) == assembly["counters"],
                "times_exact": dict(sorted(times.attrib.items())) == assembly["times"],
                "executions_per_definition": {str(k): v for k, v in sorted(multiplicity.items())},
                "duration_ticks_sum": sum(duration_ticks(row[3]) for row in original),
                "first_start": min(original, key=lambda row: ticks(row[4])[0])[4],
                "last_end": max(original, key=lambda row: ticks(row[5])[0])[5],
                "all_stamps_parse": all(a and b for a, b in spans)})
        report.append(checks)
    flags = ("raw_sha256_matches", "exact_rows", "exact_definitions", "entries_match", "counters_match_rows",
             "counters_exact", "times_exact", "all_stamps_parse")
    ok = all(check["trx_files_match"] and all(a[flag] for a in check["assemblies"] for flag in flags) for check in report)
    return {"schema": SCHEMA, "validated_against_raw": ok, "attempts": report,
            "script_sha256": sha(Path(__file__).read_bytes()),
            "codec_sha256": sha((Path(__file__).resolve().parents[2] / "profile_codec.py").read_bytes())}


def main():
    mode, target = sys.argv[1], Path(sys.argv[2])
    attempt_paths = [Path(p) for p in sys.argv[3:]]
    if mode == "write":
        data = canonical(project(attempt_paths))
        target.write_bytes(gzip.compress(data, compresslevel=9, mtime=0))
        assert canonical(load(target)) == data
        mode = "validate"
    package = load(target)
    if mode == "validate":
        result = validate(package, attempt_paths)
        result["rows_file"] = {"bytes": target.stat().st_size, "sha256": sha(target.read_bytes())}
        out = target.with_name(target.name.replace(".json.gz", "") + "-validation.json")
        if os.environ.get("NORMALIZE_VALIDATION_OUT"):
            out = Path(os.environ["NORMALIZE_VALIDATION_OUT"])
        out.write_text(json.dumps(result, indent=1) + "\n")
        print(json.dumps({"validated_against_raw": result["validated_against_raw"], "attempts": len(result["attempts"]),
                          "rows": sum(a["rows"] for c in result["attempts"] for a in c["assemblies"]),
                          "bytes": result["rows_file"]["bytes"], "report": str(out)}))
        raise SystemExit(0 if result["validated_against_raw"] else 1)
    print(json.dumps([{"label": a["label"], "rows": sum(x["results"] for x in a.get("assemblies", []))}
                      for a in package["attempts"]]))


if __name__ == "__main__":
    main()
