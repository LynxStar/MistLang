#!/usr/bin/env python3
"""MIST-3044 extractor: normalise wrapper attempts, TRX rows and every probe build record.

usage: extract.py <scratch-dir> [<output-dir>]

Reads only ignored scratch (TestResults/...) and writes deterministic gzip JSON beside this file, or into <output-dir>
so that a reviewer's own capture leaves the committed bundle untouched. TRX rows use execution schema 2
of the delivered MIST-3043 extractor (tools/test-ledger/results/60f9a0f5-f82b0c72/extract.py), imported unchanged. Every retained
TRX field and every probe record is rebuilt from the written file and compared with a fresh raw read.
"""
import gzip
import hashlib
import json
import pathlib
import platform
import re
import subprocess
import sys

sys.dont_write_bytecode = True

here = pathlib.Path(__file__).resolve().parent
repo = here.parents[3]
TRX = repo / "tools/test-ledger/results/60f9a0f5-f82b0c72"
sys.path.insert(0, str(TRX))
import extract as trx  # noqa: E402

ROW = ["sequence", "thread", "depth", "utc_ticks", "units", "stdlib_units", "referenced_units", "astless_units", "chars", "stdlib_chars",
       "projects", "has_standard_library", "output_type", "project_name", "ambient", "stack", "marks", "begin_cost_ticks",
       "previous_write_ticks", "phase_bytes", "phase_ticks"]
TEXT = {12, 13, 14}
LISTS = {15, 19, 20}
TMP = re.compile(r"/(?:private/)?var/folders/[^/]+/[^/]+/T/")


def sha(data):
    return hashlib.sha256(data).hexdigest()


def clean(text):
    return TMP.sub("<tmp>/", trx.clean(text))


def raw_process(path):
    """One probe file as written: headers, control, frames by local id, build rows in file order, trailer."""
    headers, frames, rows, control, trailer = {}, {}, [], None, None
    for line in path.read_text().split("\n"):
        if not line:
            continue
        parts = line.split("\t")
        if parts[0] == "H":
            headers[parts[1]] = parts[2]
        elif parts[0] == "Z":
            control = [int(v) for v in parts[1:]]
        elif parts[0] == "F":
            frames[int(parts[1])] = [parts[2], parts[3], parts[4], int(parts[5])]
        elif parts[0] == "T":
            trailer = [int(v) for v in parts[1:]]
        elif parts[0] == "B":
            if len(parts) != len(ROW) + 1:
                raise SystemExit(f"{path}: malformed build row")
            row = []
            for index, value in enumerate(parts[1:]):
                if index in TEXT:
                    row.append(value)
                elif index in LISTS:
                    row.append([int(v) for v in value.split(",")] if value else [])
                else:
                    row.append(int(value))
            rows.append(row)
        else:
            raise SystemExit(f"{path}: unknown record {parts[0]}")
    return {"file": path.name, "headers": headers, "control": control, "frames": frames, "rows": rows, "trailer": trailer}


def pack_builds(directory, frames, frame_ids, stacks, stack_ids, strings, string_ids):
    def intern(table, ids, key, value):
        if key not in ids:
            ids[key] = len(table)
            table.append(value)
        return ids[key]

    processes = []
    for path in sorted(directory.glob("builds-*.tsv")):
        raw = raw_process(path)
        local = {number: intern(frames, frame_ids, tuple(frame), frame) for number, frame in raw["frames"].items()}
        rows = []
        for row in raw["rows"]:
            packed = list(row)
            stack = [local[number] for number in row[15]]
            packed[15] = intern(stacks, stack_ids, tuple(stack), stack)
            for index in TEXT:
                packed[index] = intern(strings, string_ids, row[index], row[index])
            rows.append(packed)
        headers = dict(raw["headers"])
        headers["base"] = clean(headers["base"])
        headers["command"] = [clean(part) for part in headers["command"].split("\u001f")]
        processes.append({"file": path.name, "headers": headers, "control": raw["control"], "trailer": raw["trailer"], "rows": rows,
                          "raw": {"path": str(path.relative_to(repo)), "bytes": path.stat().st_size, "sha256": sha(path.read_bytes())}})
    return processes


def unpack_rows(process, bundle):
    rows = []
    for packed in process["rows"]:
        row = list(packed)
        row[15] = [tuple(bundle["frames"][frame]) for frame in bundle["stacks"][packed[15]]]
        for index in TEXT:
            row[index] = bundle["strings"][packed[index]]
        rows.append(row)
    return rows


def command(*argv):
    return subprocess.run(argv, cwd=repo, capture_output=True, text=True).stdout.strip()


def environment(attempts):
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
    cores = {a["label"]: a.get("mist_core_sha256") for a in attempts}
    return {"schema": 1, "source_sha": command("git", "rev-parse", "HEAD"), "origin_main_sha_fetched_at_session_start": "2a2b3f5ed8f06f2bf7184ba25d47defcfc34194f",
            "origin_main_tracking_ref_at_extraction": command("git", "rev-parse", "origin/main"),
            "storm_gitlink": command("git", "-C", "Source/Storm.SourceGenerator", "rev-parse", "HEAD"),
            "source_test_status_at_extraction": command("git", "status", "--porcelain", "--", "Source", "Test", "samples", "Mist.slnx"),
            "storm_status_at_extraction": command("git", "-C", "Source/Storm.SourceGenerator", "status", "--porcelain"),
            "source_tree_sha": command("git", "rev-parse", "HEAD:Source"), "test_tree_sha": command("git", "rev-parse", "HEAD:Test"),
            "test_files_named_Test_or_Tests": len([p for p in command("git", "ls-files", "Test").splitlines() if re.search(r"Tests?\.cs$", p)]),
            "sdk": pick(r"^ Version:\s+(\S+)"), "msbuild": pick(r"MSBuild version:\s+(\S+)"), "host_runtime": pick(r"^Host:\s*\n\s+Version:\s+(\S+)"),
            "dotnet_path": "/Users/lynxstar/.dotnet/dotnet", "global_json": (repo / "global.json").exists(),
            "os": command("sw_vers", "-productVersion") + " (" + command("sw_vers", "-buildVersion") + ")",
            "cpu": command("sysctl", "-n", "machdep.cpu.brand_string"), "logical_cpus": int(command("sysctl", "-n", "hw.ncpu")),
            "memory_bytes": int(command("sysctl", "-n", "hw.memsize")), "architecture": platform.machine(), "python": platform.python_version(),
            "test_hosts": hosts,
            "gc_and_tiering": "runtime defaults (workstation concurrent GC, tiered compilation on): no runtimeconfig knob, MSBuild property, environment variable, xunit.runner.json or runsettings sets them; see test_hosts and each attempt's environment",
            "cache_policy": "shared compiler server, OS and NuGet caches left as found; nothing purged",
            "environment_set_by_wrapper": {"DOTNET_USE_POLLING_FILE_WATCHER": "1", "MSBUILDDISABLENODEREUSE": "1", "LEDGER_NO_BUILD": "1"},
            "probe_patch_sha256": sha(gzip.decompress((here / "probe.patch.gz").read_bytes())),
            "mist_core_sha256_by_attempt": cores}


def main():
    scratch = (repo / sys.argv[1]).resolve()
    out = pathlib.Path(sys.argv[2]).resolve() if len(sys.argv) > 2 else here
    out.mkdir(parents=True, exist_ok=True)
    attempts = sorted((json.loads(p.read_text()) for p in (scratch / "attempts").glob("*.json")), key=lambda a: (a.get("before", {}).get("utc", ""), a["label"]))
    definitions, lookup = [], {}
    executions = {}
    builds = {"schema": 1, "row_columns": ROW, "frame_columns": ["assembly", "type", "method", "compiler_generated"],
              "frames": [], "stacks": [], "strings": [], "attempts": {}}
    ids = ({}, {}, {})
    for attempt in attempts:
        label = attempt["label"]
        attempt["environment"] = {k: (clean(v) if isinstance(v, str) else v) for k, v in attempt.get("environment", {}).items()}
        for name in ("summary", "failures"):
            if isinstance(attempt.get(name), str):
                attempt[name] = clean(attempt[name])
        if "ledger" in attempt:
            packed_files = []
            for path in sorted((repo / attempt["ledger"] / "trx").glob("*.trx")):
                packed = trx.pack_trx(trx.raw_rows(path), lookup, definitions)
                packed["raw"] = {"path": str(path.relative_to(repo)), "bytes": path.stat().st_size, "sha256": sha(path.read_bytes())}
                packed_files.append(packed)
            executions[label] = packed_files
        if "builds_directory" in attempt:
            builds["attempts"][label] = pack_builds(repo / attempt["builds_directory"], builds["frames"], ids[0], builds["stacks"], ids[1],
                                                    builds["strings"], ids[2])
    order = sorted(range(len(definitions)), key=lambda i: definitions[i])
    sorted_definitions = [definitions[i] for i in order]
    relookup = {tuple(d): i for i, d in enumerate(sorted_definitions)}
    for label, files in list(executions.items()):
        executions[label] = [dict(trx.pack_trx(trx.unpack_trx(packed, definitions), relookup, None), raw=packed["raw"]) for packed in files]
    outputs = [trx.write_gzip(out / "attempts.json.gz", {"schema": 1, "attempts": attempts}),
               trx.write_gzip(out / "executions.json.gz", {"schema": 2, "definition_columns": ["assembly", "className", "methodName", "nameSuffix"],
                                                            "definitions": trx.squeeze(sorted_definitions), "attempts": executions}),
               trx.write_gzip(out / "builds.json.gz", builds)]
    (out / "environment.json").write_text(json.dumps(environment(attempts), indent=1, sort_keys=True) + "\n")

    validations = []
    reread = trx.read_gzip(out / "executions.json.gz")
    for attempt in attempts:
        if "ledger" not in attempt:
            continue
        for packed, path in zip(reread["attempts"][attempt["label"]], sorted((repo / attempt["ledger"] / "trx").glob("*.trx"))):
            raw = trx.raw_rows(path)
            rebuilt = trx.unpack_trx(packed, trx.unsqueeze(reread["definitions"]))
            outcomes = {}
            for row in raw["rows"]:
                outcomes[row["outcome"]] = outcomes.get(row["outcome"], 0) + 1
            counters = raw["counters"] or {}
            validations.append({"kind": "trx", "label": attempt["label"], "assembly": raw["assembly"], "rows": len(raw["rows"]), "definitions": raw["definitions"],
                                "outcomes": outcomes, "exact_roundtrip_of_every_retained_field": trx.plain(rebuilt) == trx.plain(raw),
                                "counter_total_matches": int(counters.get("total", -1)) == len(raw["rows"]),
                                "counter_passed_matches": int(counters.get("passed", -1)) == outcomes.get("Passed", 0),
                                "counter_failed_matches": int(counters.get("failed", -1)) == outcomes.get("Failed", 0),
                                "raw_sha256": packed["raw"]["sha256"]})
    reread = trx.read_gzip(out / "builds.json.gz")
    for attempt in attempts:
        if "builds_directory" not in attempt:
            continue
        directory = repo / attempt["builds_directory"]
        files = sorted(directory.glob("builds-*.tsv"))
        packed_processes = reread["attempts"][attempt["label"]]
        for process, path in zip(packed_processes, files):
            raw = raw_process(path)
            expected = [row[:15] + [[tuple(raw["frames"][n]) for n in row[15]]] + row[16:] for row in raw["rows"]]
            lines = sum(1 for line in path.read_text().split("\n") if line.startswith("B\t"))
            validations.append({"kind": "builds", "label": attempt["label"], "file": path.name, "rows": len(raw["rows"]),
                                "exact_roundtrip_of_every_build_row": trx.plain(unpack_rows(process, reread)) == trx.plain(expected),
                                "raw_B_line_count_matches": lines == len(process["rows"]),
                                "trailer_present": raw["trailer"] is not None,
                                "trailer_written_count_matches": raw["trailer"] is None or raw["trailer"][0] == len(raw["rows"]),
                                "control_matches": process["control"] == raw["control"], "raw_sha256": process["raw"]["sha256"]})
        validations.append({"kind": "builds-files", "label": attempt["label"], "files_match": len(files) == len(packed_processes)})
    checked = [v[k] for v in validations for k in v if k.endswith("matches") or k.startswith("exact") or k == "files_match"]
    report = {"schema": 1, "extractor_sha256": sha(pathlib.Path(__file__).read_bytes()),
              "trx_extractor": {"path": str((TRX / "extract.py").relative_to(repo)), "sha256": sha((TRX / "extract.py").read_bytes())},
              "outputs": outputs, "validations": validations, "all_valid": all(checked)}
    (out / "extraction-validation.json").write_text(json.dumps(report, indent=1, sort_keys=True) + "\n")
    print(json.dumps({"outputs": outputs, "all_valid": report["all_valid"], "validations": len(validations)}, indent=1))
    raise SystemExit(0 if report["all_valid"] else 1)


if __name__ == "__main__":
    main()
