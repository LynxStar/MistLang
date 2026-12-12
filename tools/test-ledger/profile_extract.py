#!/usr/bin/env python3
"""Losslessly project TRX identities/executions and reconcile them with raw counters (schema 1)."""
import argparse
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET
sys.dont_write_bytecode = True
from profile_codec import pack, unpack

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
EXPECTED = {"mist.tests.dll", "mist.cli.tests.dll", "storm.consumerintegration.tests.dll", "storm.sourcegenerator.tests.dll"}


def sha(data):
    return hashlib.sha256(data).hexdigest()


def node(element):
    if element is None:
        return None
    return [element.tag.split("}")[-1], dict(sorted(element.attrib.items())), element.text,
            [node(child) for child in element]]


def write_gzip(path, obj):
    data = json.dumps(obj, ensure_ascii=True, separators=(",", ":"), sort_keys=True).encode()
    path.write_bytes(gzip.compress(data, compresslevel=9, mtime=0))
    return {"path": str(path), "bytes": path.stat().st_size, "sha256": sha(path.read_bytes()),
            "uncompressed_bytes": len(data)}


def extract(ledger, repo):
    assemblies = []
    validation = []
    for path in sorted((ledger / "trx").glob("*.trx")):
        raw = path.read_bytes()
        root = ET.fromstring(raw)
        definitions = root.findall("t:TestDefinitions/t:UnitTest", NS)
        assembly = Path(definitions[0].get("storage")).name if definitions else None
        counters = root.find("t:ResultSummary/t:Counters", NS)
        results = []
        for result in root.findall("t:Results/t:UnitTestResult", NS):
            attrs = dict(result.attrib)
            details = node(result.find("t:Output", NS)) if attrs.get("outcome") != "Passed" or result.find("t:Output/t:ErrorInfo", NS) is not None else None
            results.append([attrs, details])
        entries = [dict(e.attrib) for e in root.findall("t:TestEntries/t:TestEntry", NS)]
        summary = root.find("t:ResultSummary", NS)
        summary_details = [node(child) for child in summary if child.tag.split("}")[-1] != "Counters"] if summary is not None else []
        item = {"assembly": assembly, "root": dict(root.attrib),
                "times": dict(root.find("t:Times", NS).attrib) if root.find("t:Times", NS) is not None else None,
                "counters": dict(counters.attrib) if counters is not None else None,
                "definitions": [node(d) for d in definitions], "entries": entries,
                "results": results, "summary_attributes": dict(summary.attrib) if summary is not None else None,
                "summary_details": summary_details,
                "raw": {"path": str(path.relative_to(repo)), "bytes": len(raw), "sha256": sha(raw)}}
        raw_outcomes = Counter(r.get("outcome") for r in root.findall("t:Results/t:UnitTestResult", NS))
        projected_outcomes = Counter(r[0].get("outcome") for r in results)
        ids = {d.get("id") for d in definitions}
        unresolved = [r[0].get("testId") for r in results if r[0].get("testId") not in ids]
        counter_matches = counters is not None and int(counters.get("total")) == len(results)
        for outcome, key in (("Passed", "passed"), ("Failed", "failed"), ("NotExecuted", "notExecuted")):
            counter_matches &= counters is not None and int(counters.get(key, "0")) == raw_outcomes[outcome]
        checks = {"assembly": assembly, "results": len(results), "definitions": len(definitions),
                  "entries": len(entries), "outcomes": dict(raw_outcomes), "counter_matches": counter_matches,
                  "all_definitions_resolve": not unresolved,
                  "exact_result_attributes": all(a[0] == dict(b.attrib) for a, b in zip(results, root.findall("t:Results/t:UnitTestResult", NS))),
                  "exact_definition_nodes": [node(d) for d in definitions] == item["definitions"],
                  "outcomes_match": raw_outcomes == projected_outcomes}
        validation.append(checks)
        assemblies.append(item)
    present = {a["assembly"] for a in assemblies}
    return {"assemblies": assemblies, "missing_assemblies": sorted(EXPECTED - present),
            "unexpected_assemblies": sorted(present - EXPECTED)}, validation


def compact(data):
    found = set()

    def collect(value):
        if isinstance(value, str):
            found.add(value)
        elif isinstance(value, dict):
            for item in value.values():
                collect(item)
        elif isinstance(value, list):
            for item in value:
                collect(item)

    collect(data)
    strings = sorted(found)
    lookup = {value: index for index, value in enumerate(strings)}

    def encode(value):
        if isinstance(value, str):
            return {"s": lookup[value]}
        if isinstance(value, dict):
            return {k: encode(v) for k, v in value.items()}
        if isinstance(value, list):
            return [encode(v) for v in value]
        return value

    encoded = encode(data)
    return {"schema": 1, "strings": strings, "data": encoded}


def expand(package):
    strings = package["strings"]

    def decode(value):
        if isinstance(value, dict):
            if list(value) == ["s"]:
                return strings[value["s"]]
            return {k: decode(v) for k, v in value.items()}
        if isinstance(value, list):
            return [decode(v) for v in value]
        return value

    return decode(package["data"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("attempts", type=Path, nargs="+")
    args = parser.parse_args()
    repo = Path(__file__).resolve().parents[2]
    attempts = []
    validations = []
    for path in sorted(args.attempts, key=lambda path: json.loads(path.read_text())["utc"]):
        attempt = json.loads(path.read_text())
        if "ledger" in attempt:
            projected, checks = extract(repo / attempt["ledger"], repo)
            attempt.update(projected)
            validations.append({"label": attempt["label"], "checks": checks,
                                "missing_assemblies": projected["missing_assemblies"]})
            ledger = repo / attempt["ledger"]
            attempt["console_nonpassing"] = re.findall(r"^.*(?:Failed|Skipped|Error Message|Stack Trace|seed|Seed|Replay).*$", (ledger / "test.log").read_text(), re.M)
            components = ledger / "component-timings.jsonl"
            attempt["component_timings"] = [json.loads(line) for line in components.read_text().splitlines()] if components.exists() else None
        attempts.append(attempt)
    packed = pack(attempts)
    if unpack(packed) != attempts:
        raise SystemExit("Relational roundtrip failed")
    package = compact(packed)
    if unpack(expand(package)) != attempts:
        raise SystemExit("Dictionary roundtrip failed")
    inventory = write_gzip(args.output, package)
    reread = unpack(expand(json.loads(gzip.decompress(args.output.read_bytes()))))
    assert reread == attempts
    result = {"schema": 1, "projection_schema": 1, "relational_schema": 4,
              "script_sha256": {name: sha(Path(__file__).with_name(name).read_bytes()) for name in ("profile_extract.py", "profile_codec.py")}, "output": inventory,
              "dictionary_roundtrip": True, "gzip_roundtrip": True, "validations": validations}
    args.output.with_suffix(".validation.json").write_text(json.dumps(result, indent=2) + "\n")
    print(json.dumps({"output": inventory, "validations": validations}, indent=2))
    if any(not check[key] for validation in validations for check in validation["checks"]
           for key in ("counter_matches", "all_definitions_resolve", "exact_result_attributes", "exact_definition_nodes", "outcomes_match")):
        raise SystemExit("Raw reconciliation failed; retained validation describes the mismatch")


if __name__ == "__main__":
    main()
