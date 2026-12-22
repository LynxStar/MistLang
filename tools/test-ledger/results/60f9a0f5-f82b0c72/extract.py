#!/usr/bin/env python3
"""MIST-3043 extractor (execution schema 2): normalise wrapper attempts, TRX rows, recorder and owner files.

usage: extract.py <scratch-dir> [<bundle-dir>]

Reads only ignored scratch (TestResults/...) and writes deterministic gzip JSON into the bundle.
Every retained TRX field is rebuilt from the written file and compared with a fresh raw parse.
"""
import gzip
import hashlib
import json
import pathlib
import re
import sys
import xml.etree.ElementTree as ET

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
STAMP = re.compile(r"^(\d{4})-(\d\d)-(\d\d)T(\d\d):(\d\d):(\d\d)\.(\d{7})([+-]\d\d:\d\d)$")
SPAN = re.compile(r"^(\d\d):(\d\d):(\d\d)\.(\d{7})$")
TRIALS = re.compile(r"^Ok, passed (\d+) tests\.$")
repo = pathlib.Path(__file__).resolve().parents[4]


def sha(data):
    return hashlib.sha256(data).hexdigest()


def days(year, month, day):
    import datetime
    return datetime.date(year, month, day).toordinal()


def stamp_ticks(text):
    m = STAMP.match(text)
    if not m:
        raise ValueError(text)
    y, mo, d, h, mi, s, f, zone = m.groups()
    return ((days(int(y), int(mo), int(d)) * 86400 + int(h) * 3600 + int(mi) * 60 + int(s)) * 10_000_000 + int(f)), zone


def stamp_text(ticks, zone):
    import datetime
    seconds, fraction = divmod(ticks, 10_000_000)
    day, rest = divmod(seconds, 86400)
    date = datetime.date.fromordinal(day)
    return f"{date.year:04d}-{date.month:02d}-{date.day:02d}T{rest // 3600:02d}:{rest % 3600 // 60:02d}:{rest % 60:02d}.{fraction:07d}{zone}"


def span_ticks(text):
    m = SPAN.match(text)
    if not m:
        raise ValueError(text)
    h, mi, s, f = m.groups()
    return (int(h) * 3600 + int(mi) * 60 + int(s)) * 10_000_000 + int(f)


def span_text(ticks):
    seconds, fraction = divmod(ticks, 10_000_000)
    return f"{seconds // 3600:02d}:{seconds % 3600 // 60:02d}:{seconds % 60:02d}.{fraction:07d}"


def clean(text):
    return text.replace(str(repo), "<repo>").replace(str(repo).lower(), "<repo>").replace(str(pathlib.Path.home()), "<home>")


def raw_rows(path):
    """The fields this schema retains, straight from one TRX file, as a canonically ordered multiset."""
    root = ET.fromstring(path.read_bytes())
    definitions = {}
    storage = None
    for unit in root.findall("t:TestDefinitions/t:UnitTest", NS):
        method = unit.find("t:TestMethod", NS)
        storage = pathlib.PurePosixPath(unit.get("storage")).name
        definitions[unit.get("id")] = (storage, method.get("className"), method.get("name"), unit.get("name"))
    rows = []
    for result in root.findall("t:Results/t:UnitTestResult", NS):
        out = result.find("t:Output/t:StdOut", NS)
        error = result.find("t:Output/t:ErrorInfo", NS)
        rows.append({"definition": definitions[result.get("testId")], "testName": result.get("testName"), "outcome": result.get("outcome"),
                     "duration": result.get("duration"), "startTime": result.get("startTime"), "endTime": result.get("endTime"),
                     "stdout": out.text if out is not None else None,
                     "error": None if error is None else ["".join(error.find("t:" + tag, NS).itertext()) if error.find("t:" + tag, NS) is not None else None
                                                          for tag in ("Message", "StackTrace")]})
    rows.sort(key=canonical)
    counters = root.find("t:ResultSummary/t:Counters", NS)
    summary = root.find("t:ResultSummary", NS)
    times = root.find("t:Times", NS)
    multiplicity = {}
    for key in definitions.values():
        multiplicity[key] = multiplicity.get(key, 0) + 1
    return {"assembly": storage, "definitions": len(definitions), "rows": rows,
            "definition_multiplicity": sorted([list(k), v] for k, v in multiplicity.items() if v > 1),
            "test_id_digest": sha("\n".join(sorted(definitions)).encode()),
            "counters": dict(counters.attrib) if counters is not None else None,
            "summary_outcome": summary.get("outcome") if summary is not None else None,
            "times": dict(times.attrib) if times is not None else None}


def canonical(row):
    return (row["definition"], row["startTime"], row["endTime"], row["duration"], row["outcome"], row["stdout"] or "")


def pack_trx(raw, lookup, definitions):
    rows = raw["rows"]
    columns = {"definition_delta": [], "duration": [], "start_us": [], "elapsed_us_minus_duration_us": []}
    sparse = {"outcome": {}, "trials": {}, "stdout": {}, "error": {}, "name_differs": {}}
    zone = None
    origin = None
    previous = 0
    for index, row in enumerate(rows):
        key = row["definition"]
        if key not in lookup:
            lookup[key] = len(definitions)
            definitions.append(list(key))
        columns["definition_delta"].append(lookup[key] - previous)
        previous = lookup[key]
        duration = span_ticks(row["duration"])
        start, start_zone = stamp_ticks(row["startTime"])
        end, end_zone = stamp_ticks(row["endTime"])
        zone = zone or start_zone
        if start_zone != zone or end_zone != zone:
            raise SystemExit("mixed time zones are not representable in schema 2")
        if origin is None:
            origin = min(stamp_ticks(r["startTime"])[0] for r in rows)
        if start % 10 or end % 10 or origin % 10:
            raise SystemExit("a TRX timestamp is finer than a microsecond; schema 2 cannot hold it")
        columns["duration"].append(duration)
        columns["start_us"].append((start - origin) // 10)
        columns["elapsed_us_minus_duration_us"].append((end - start) // 10 - duration // 10)
        if row["outcome"] != "Passed":
            sparse["outcome"][str(index)] = row["outcome"]
        if row["testName"] != key[3]:
            sparse["name_differs"][str(index)] = row["testName"]
        if row["stdout"] is not None:
            m = TRIALS.match(row["stdout"])
            if m and row["stdout"] == f"Ok, passed {m.group(1)} tests.":
                sparse["trials"][str(index)] = int(m.group(1))
            else:
                sparse["stdout"][str(index)] = row["stdout"]
        if row["error"] is not None:
            sparse["error"][str(index)] = row["error"]
    return {"assembly": raw["assembly"], "definition_count": raw["definitions"], "definition_multiplicity": raw["definition_multiplicity"],
            "test_id_digest": raw["test_id_digest"], "zone": zone, "origin": origin, "columns": columns,
            "sparse": sparse, "counters": raw["counters"], "summary_outcome": raw["summary_outcome"], "times": raw["times"]}


def unpack_trx(packed, definitions):
    rows = []
    sparse = packed["sparse"]
    columns = packed["columns"]
    definition = 0
    for index, delta in enumerate(columns["definition_delta"]):
        definition += delta
        key = tuple(definitions[definition])
        start = packed["origin"] + 10 * columns["start_us"][index]
        duration = columns["duration"][index]
        at = str(index)
        stdout = sparse["stdout"].get(at)
        if at in sparse["trials"]:
            stdout = f"Ok, passed {sparse['trials'][at]} tests."
        rows.append({"definition": key, "testName": sparse["name_differs"].get(at, key[3]), "outcome": sparse["outcome"].get(at, "Passed"),
                     "duration": span_text(duration), "startTime": stamp_text(start, packed["zone"]),
                     "endTime": stamp_text(start + 10 * (columns["elapsed_us_minus_duration_us"][index] + duration // 10), packed["zone"]),
                     "stdout": stdout, "error": sparse["error"].get(at)})
    return {"assembly": packed["assembly"], "definitions": packed["definition_count"], "rows": rows,
            "definition_multiplicity": [[list(k), v] for k, v in packed["definition_multiplicity"]], "test_id_digest": packed["test_id_digest"],
            "counters": packed["counters"], "summary_outcome": packed["summary_outcome"], "times": packed["times"]}


def squeeze(definitions):
    """Definitions as [assembly, class, method, name-suffix]; the suffix is what follows class.method in the display name."""
    out = []
    for assembly, klass, method, name in definitions:
        prefix = klass + "." + method
        out.append([assembly, klass, method, name[len(prefix):] if name.startswith(prefix) else "\u0000" + name])
    return out


def unsqueeze(definitions):
    return [[a, k, m, s[1:] if s.startswith("\u0000") else k + "." + m + s] for a, k, m, s in definitions]


def plain(data):
    return json.loads(json.dumps(data))


def write_gzip(path, obj):
    data = json.dumps(obj, ensure_ascii=True, separators=(",", ":"), sort_keys=True).encode()
    path.write_bytes(gzip.compress(data, compresslevel=9, mtime=0))
    return {"path": path.name, "bytes": path.stat().st_size, "sha256": sha(path.read_bytes()), "uncompressed_bytes": len(data)}


def read_gzip(path):
    return json.loads(gzip.decompress(path.read_bytes()))


def recorder(directory):
    processes = []
    starts = sorted(p.name[len("start-"):-4] for p in directory.glob("start-*.txt"))
    for path in sorted(directory.glob("gc-*.txt")):
        record = {"stem": path.name[3:-4], "loaded": [], "gcconfig": {}, "appcontext": {}, "env": {}}
        for line in path.read_text().splitlines():
            key, _, value = line.partition("=")
            if key == "loaded":
                record["loaded"].append(value)
            elif key == "command_line":
                parts = value.split("\u001f")
                record["command"] = [clean(part)[-120:] for part in parts[:6]]
                record["command_arguments"] = len(parts)
            elif key.split(".")[0] in ("gcconfig", "appcontext", "env"):
                group, _, name = key.partition(".")
                record[group][name] = clean(value)
            else:
                record[key] = clean(value)
        timeline = directory / ("timeline-" + record["stem"] + ".csv")
        if timeline.exists():
            lines = timeline.read_text().splitlines()
            record["timeline_header"] = lines[0]
            record["timeline"] = [[int(v) for v in line.split(",")] for line in lines[1:] if line.count(",") == 5]
        processes.append(record)
    finished = {p["stem"] for p in processes}
    return {"started": len(starts), "finished": len(processes), "started_without_exit_record": [s for s in starts if s not in finished],
            "processes": processes}


def owner(directory):
    files = []
    for path in sorted(directory.glob("owner-*.csv")):
        lines = path.read_text().splitlines()
        header = dict(part.split("=", 1) for part in lines[0].lstrip("#").split(";"))
        files.append({"header": header, "columns": lines[1], "complete": lines[-1] == "#complete",
                      "rows": [[int(v) for v in line.split(",")] for line in lines[2:] if line and line[0] != "#"]})
    return files


def command(*argv):
    import subprocess
    return subprocess.run(argv, cwd=repo, capture_output=True, text=True).stdout.strip()


def environment(scratch):
    import platform
    info = command("/Users/lynxstar/.dotnet/dotnet", "--info")
    pick = lambda pattern: (re.search(pattern, info, re.M) or [None, None])[1]
    hosts = {}
    for directory in ("Test/Mist.Tests", "Test/Mist.CLI.Tests", "Test/Mist.StormIntegration.Tests",
                      "Source/Storm.SourceGenerator/Test/Storm.SourceGenerator.Tests"):
        project = next((repo / directory).glob("*.csproj"))
        text = project.read_text()
        configs = {p.name: json.loads(p.read_text()) for p in sorted((repo / directory / "bin/Debug/net10.0").glob("*.Tests.runtimeconfig.json"))}
        hosts[directory] = {"project": project.name, "runtimeconfig": configs,
                            "packages": dict(re.findall(r'PackageReference Include="([^"]+)" Version="([^"]+)"', text)),
                            "gc_or_tiering_msbuild_properties": re.findall(r"<(ServerGarbageCollection|ConcurrentGarbageCollection|RetainVMGarbageCollection|TieredCompilation|TieredPGO|TieredCompilationQuickJit\w*)>([^<]*)<", text),
                            "xunit_runner_json": (repo / directory / "xunit.runner.json").exists()}
    before = json.loads((scratch / "binaries-before.json").read_text())
    after = json.loads((scratch / "binaries-after.json").read_text())
    digest = lambda rows: sha(json.dumps(rows, sort_keys=True).encode())
    return {"schema": 1, "source_sha": command("git", "rev-parse", "HEAD"), "origin_main_sha": command("git", "rev-parse", "origin/main"),
            "storm_gitlink": command("git", "-C", "Source/Storm.SourceGenerator", "rev-parse", "HEAD"),
            "source_test_status_at_extraction": command("git", "status", "--porcelain", "--", "Source", "Test", "samples", "Mist.slnx"),
            "storm_status_at_extraction": command("git", "-C", "Source/Storm.SourceGenerator", "status", "--porcelain"),
            "sdk": pick(r"^ Version:\s+(\S+)"), "msbuild": pick(r"MSBuild version:\s+(\S+)"), "host_runtime": pick(r"^Host:\s*\n\s+Version:\s+(\S+)"),
            "dotnet_path": "/Users/lynxstar/.dotnet/dotnet", "global_json": (repo / "global.json").exists(),
            "os": command("sw_vers", "-productVersion") + " (" + command("sw_vers", "-buildVersion") + ")",
            "cpu": command("sysctl", "-n", "machdep.cpu.brand_string"), "logical_cpus": int(command("sysctl", "-n", "hw.ncpu")),
            "memory_bytes": int(command("sysctl", "-n", "hw.memsize")), "architecture": platform.machine(), "python": platform.python_version(),
            "test_hosts": hosts,
            "tracked_configuration_search": {"pattern": "CollectionBehavior|MaxParallelThreads|ServerGarbageCollection|ConcurrentGarbageCollection|TieredCompilation|TieredPGO|RetainVMGarbageCollection|gcServer|System\\.GC\\.",
                                             "hits_outside_tools_book_specs": 0, "tracked_xunit_runner_json_or_runsettings": 0},
            "cache_policy": "shared compiler server, OS and NuGet caches left as found; nothing purged; a fresh testhost is not a cold OS cache",
            "environment_set_by_wrapper": {"DOTNET_USE_POLLING_FILE_WATCHER": "1", "MSBUILDDISABLENODEREUSE": "1", "LEDGER_NO_BUILD": "1"},
            "recorder_sha256": sha((scratch / "recorder" / "GcRecorder.dll").read_bytes()),
            "capture_py_sha256_during_timed_series": (scratch / "capture-sha-timed-series.txt").read_text().strip(),
            "restoration": {"binary_files_before": before["count"], "binary_files_after": after["count"],
                            "binary_manifest_sha256_before": digest(before["files"]), "binary_manifest_sha256_after": digest(after["files"]),
                            "identical": before["files"] == after["files"],
                            "status_before": [before["git_status_source_test"], before["git_status_storm"]],
                            "status_after": [after["git_status_source_test"], after["git_status_storm"]]}}


def main():
    scratch = (repo / sys.argv[1]).resolve()
    bundle = pathlib.Path(sys.argv[2]).resolve() if len(sys.argv) > 2 else pathlib.Path(__file__).resolve().parent
    attempts = sorted((json.loads(p.read_text()) for p in (scratch / "attempts").glob("*.json")), key=lambda a: (a.get("before", {}).get("utc", ""), a["label"]))
    definitions, lookup = [], {}
    executions, validations, recorders, owners = {}, [], {}, {}
    for attempt in attempts:
        label = attempt["label"]
        attempt["environment"] = {k: (clean(v) if isinstance(v, str) else v) for k, v in attempt.get("environment", {}).items()}
        if "ledger" not in attempt:
            continue
        ledger = repo / attempt["ledger"]
        packed_files = []
        for path in sorted((ledger / "trx").glob("*.trx")):
            raw = raw_rows(path)
            packed = pack_trx(raw, lookup, definitions)
            packed["raw"] = {"path": str(path.relative_to(repo)), "bytes": path.stat().st_size, "sha256": sha(path.read_bytes())}
            packed_files.append(packed)
        executions[label] = packed_files
        if "recorder" in attempt:
            recorders[label] = recorder(repo / attempt["recorder"]["directory"])
        if "owner_directory" in attempt:
            owners[label] = owner(repo / attempt["owner_directory"])
    order = sorted(range(len(definitions)), key=lambda i: definitions[i])
    rank = {old: new for new, old in enumerate(order)}
    sorted_definitions = [definitions[i] for i in order]
    for label, files in list(executions.items()):
        executions[label] = [dict(repacked, raw=packed["raw"]) for packed in files
                             for repacked in [pack_trx(unpack_trx(packed, definitions), {tuple(d): i for i, d in enumerate(sorted_definitions)}, None)]]
    outputs = [write_gzip(bundle / "attempts.json.gz", {"schema": 1, "attempts": attempts}),
               write_gzip(bundle / "executions.json.gz", {"schema": 2, "definition_columns": ["assembly", "className", "methodName", "nameSuffix"],
                                                          "definitions": squeeze(sorted_definitions), "attempts": executions}),
               write_gzip(bundle / "recorder.json.gz", {"schema": 1, "attempts": recorders}),
               write_gzip(bundle / "owner.json.gz", {"schema": 1, "attempts": owners})]
    sites = json.loads((scratch / "owner-apply" / "sites.json").read_text())
    columns = ["Project", "Id", "Kind", "Path", "Line", "Type", "Member", "Instrumented"]
    outputs.append(write_gzip(bundle / "sites.json.gz", {"schema": 1, "columns": columns, "rows": [[site[c] for c in columns] for site in sites],
                                                         "rewriter_sha256": {name: sha((bundle / "owner-probe" / name).read_bytes()) for name in ("Program.cs", "OwnerTemplate.cs")}}))
    outputs.append(write_gzip(bundle / "owner-patch.json.gz", {
        "schema": 1, "apply": "git apply --unidiff-zero (main at the repo root, storm inside Source/Storm.SourceGenerator), then add the generated helper each csproj names",
        "main": clean((scratch / "owner-main.patch").read_text()), "storm": clean((scratch / "owner-storm.patch").read_text()),
        "helpers": {p.name: clean(p.read_text()) for p in sorted((scratch / "owner-apply").glob("M3043_*.cs"))}}))
    (bundle / "environment.json").write_text(json.dumps(environment(scratch), indent=1, sort_keys=True) + "\n")
    reread = read_gzip(bundle / "executions.json.gz")
    for attempt in attempts:
        if "ledger" not in attempt:
            continue
        for packed, path in zip(reread["attempts"][attempt["label"]], sorted((repo / attempt["ledger"] / "trx").glob("*.trx"))):
            raw = raw_rows(path)
            rebuilt = unpack_trx(packed, unsqueeze(reread["definitions"]))
            outcomes = {}
            for row in raw["rows"]:
                outcomes[row["outcome"]] = outcomes.get(row["outcome"], 0) + 1
            counters = raw["counters"] or {}
            validations.append({"label": attempt["label"], "assembly": raw["assembly"], "rows": len(raw["rows"]), "definitions": raw["definitions"],
                                "outcomes": outcomes, "exact_roundtrip_of_every_retained_field": plain(rebuilt) == plain(raw),
                                "counter_total_matches": int(counters.get("total", -1)) == len(raw["rows"]),
                                "counter_passed_matches": int(counters.get("passed", -1)) == outcomes.get("Passed", 0),
                                "counter_failed_matches": int(counters.get("failed", -1)) == outcomes.get("Failed", 0),
                                "raw_sha256": packed["raw"]["sha256"]})
    report = {"schema": 1, "extractor_sha256": sha(pathlib.Path(__file__).read_bytes()), "outputs": outputs, "validations": validations,
              "all_valid": all(v[k] for v in validations for k in v if k.endswith("matches") or k.startswith("exact"))}
    (bundle / "extraction-validation.json").write_text(json.dumps(report, indent=1, sort_keys=True) + "\n")
    print(json.dumps({"outputs": outputs, "all_valid": report["all_valid"], "trx_files": len(validations)}, indent=1))
    raise SystemExit(0 if report["all_valid"] else 1)


if __name__ == "__main__":
    main()
