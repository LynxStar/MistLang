#!/usr/bin/env python3
"""Canonical execution identities + accepted lossless TRX projection/codec, schema 1."""
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path
import sys
import uuid
sys.dont_write_bytecode = True
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
sys.path.insert(0, str(REPO / 'tools/test-ledger'))
from profile_extract import compact, expand, extract, write_gzip
from profile_codec import pack, unpack


def canonicalize(item):
    mapping = {}
    def identity(value):
        if value not in mapping:
            mapping[value] = str(uuid.UUID(int=len(mapping) + 1))
        return mapping[value]
    for definition in item['definitions']:
        for child in definition[3]:
            if child[0] == 'Execution' and 'id' in child[1]:
                child[1]['id'] = identity(child[1]['id'])
    for attrs, _ in item['results']:
        if 'executionId' in attrs:
            original = attrs['executionId']
            attrs['executionId'] = identity(original)
            if attrs.get('relativeResultsDirectory') == original:
                attrs['relativeResultsDirectory'] = identity(original)
    for entry in item['entries']:
        if 'executionId' in entry:
            entry['executionId'] = identity(entry['executionId'])
    return dict(execution_identity_count=len(mapping), bijective=len(set(mapping.values())) == len(mapping))


def population(attempt):
    return Counter((a['assembly'], attrs.get('testId'), attrs.get('testName'), attrs.get('outcome'))
                   for a in attempt.get('assemblies', []) for attrs, _ in a['results'])


def main():
    attempts = []
    validations = []
    paths = sorted((REPO / 'TestResults/MIST-2527').glob('*/attempt.json'), key=lambda p: json.loads(p.read_text())['utc'])
    for path in paths:
        attempt = json.loads(path.read_text())
        if 'ledger' in attempt:
            projected, checks = extract(REPO / attempt['ledger'], REPO)
            identities = [canonicalize(a) for a in projected['assemblies']]
            attempt.update(projected)
            expected_missing = [] if attempt['command'][1] == 'Mist.slnx' else sorted(set(projected['missing_assemblies']))
            assert projected['missing_assemblies'] == expected_missing
            assert all(c[k] for c in checks for k in ('counter_matches', 'all_definitions_resolve', 'exact_result_attributes', 'exact_definition_nodes', 'outcomes_match'))
            validations.append(dict(label=attempt['label'], checks=checks, identities=identities,
                                    missing_assemblies=projected['missing_assemblies']))
        attempts.append(attempt)
    packed = pack(attempts)
    assert unpack(packed) == attempts
    output = Path(sys.argv[1]) if len(sys.argv) > 1 else BUNDLE / 'attempts.json.gz'
    inventory = write_gzip(output, compact(packed))
    readback = unpack(expand(json.loads(gzip.decompress(output.read_bytes()))))
    assert readback == attempts
    (output.parent / 'extraction-validation.json').write_text(json.dumps(dict(schema=1, inventory=inventory,
        validated_against_raw=True, canonical_identity_policy='per-assembly first-observation bijection; original random UUID strings omitted',
        validations=validations), indent=2) + '\n')
    print(json.dumps(dict(attempts=len(attempts), inventory=inventory, validated_assemblies=sum(len(v['checks']) for v in validations)), indent=2))

if __name__ == '__main__':
    main()
