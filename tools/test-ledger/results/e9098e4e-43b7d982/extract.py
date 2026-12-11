#!/usr/bin/env python3
"""Canonical execution identities + accepted lossless TRX projection/codec, schema 1."""
from collections import Counter
import copy
import base64
import gzip
import hashlib
import json
import re
from pathlib import Path
import sys
import uuid
sys.dont_write_bytecode = True
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
sys.path.insert(0, str(REPO / 'tools/test-ledger'))
from profile_extract import compact, expand, extract, write_gzip
from profile_codec import pack, unpack


CASE_IDS = {}

def canonicalize(item):
    mapping = {}
    test_ids = {}
    occurrences = Counter()
    for definition in item['definitions']:
        key_node = copy.deepcopy(definition)
        key_node[1].pop('id', None)
        for child in key_node[3]:
            if child[0] == 'Execution':
                child[1].pop('id', None)
        key = json.dumps(key_node, sort_keys=True, separators=(',', ':'))
        occurrence = occurrences[key]
        occurrences[key] += 1
        original = definition[1].get('id')
        case_key = key + '#' + str(occurrence)
        if case_key not in CASE_IDS:
            CASE_IDS[case_key] = len(CASE_IDS) + 1
        replacement = str(uuid.UUID(int=CASE_IDS[case_key]))
        assert original not in test_ids, 'Duplicate raw definition id requires explicit disambiguation'
        test_ids[original] = replacement
        definition[1]['id'] = replacement
    assert len(set(test_ids.values())) == len(test_ids)
    def identity(value):
        if value not in mapping:
            mapping[value] = str(uuid.UUID(int=len(mapping) + 1))
        return mapping[value]
    for definition in item['definitions']:
        for child in definition[3]:
            if child[0] == 'Execution' and 'id' in child[1]:
                child[1]['id'] = identity(child[1]['id'])
    for attrs, _ in item['results']:
        if attrs.get('testId') in test_ids:
            attrs['testId'] = test_ids[attrs['testId']]
        if 'executionId' in attrs:
            original = attrs['executionId']
            attrs['executionId'] = identity(original)
            if attrs.get('relativeResultsDirectory') == original:
                attrs['relativeResultsDirectory'] = identity(original)
    for entry in item['entries']:
        if entry.get('testId') in test_ids:
            entry['testId'] = test_ids[entry['testId']]
        if 'executionId' in entry:
            entry['executionId'] = identity(entry['executionId'])
    return dict(execution_identity_count=len(mapping), definition_identity_count=len(test_ids), bijective=len(set(mapping.values())) == len(mapping), definition_bijection=True)


def restore_execution_ids(package):
    package = copy.deepcopy(package)
    for attempt in package['attempts']:
        for assembly in attempt.get('assemblies', []):
            if 'execution_uuid_count' in assembly:
                count = assembly.pop('execution_uuid_count')
                assembly['execution_uuid_bytes'] = base64.b64encode(b''.join(uuid.UUID(int=i+1).bytes for i in range(count))).decode()
    return package


def encode_execution_ids(package):
    package = copy.deepcopy(package)
    package['normalization_schema'] = 2
    for attempt in package['attempts']:
        for assembly in attempt.get('assemblies', []):
            raw = base64.b64decode(assembly['execution_uuid_bytes'])
            count = len(raw) // 16
            assert raw == b''.join(uuid.UUID(int=i+1).bytes for i in range(count))
            del assembly['execution_uuid_bytes']
            assembly['execution_uuid_count'] = count
    return package


def population(attempt):
    return Counter((a['assembly'], attrs.get('testId'), attrs.get('testName'), attrs.get('outcome'))
                   for a in attempt.get('assemblies', []) for attrs, _ in a['results'])


def main():
    attempts = []
    validations = []
    paths = sorted((REPO / 'TestResults/MIST-2527').glob('*/attempt.json'), key=lambda p: json.loads(p.read_text())['utc'])
    for path in paths:
        attempt = json.loads(path.read_text())
        manual = json.loads((BUNDLE / 'exclusions.json').read_text())
        if attempt['label'] in manual:
            attempt['automatic_exclusion'] = attempt.get('exclusion')
            attempt['exclusion'] = manual[attempt['label']]
        if 'ledger' in attempt:
            projected, checks = extract(REPO / attempt['ledger'], REPO)
            identities = [canonicalize(a) for a in projected['assemblies']]
            attempt.update(projected)
            build_log = REPO / attempt['ledger'] / 'build.log'
            attempt['ledger_build_zero_warnings'] = '0 Warning(s)' in build_log.read_text() if build_log.exists() else None
            if attempt.get('no_build') != '1':
                assert attempt['ledger_build_zero_warnings'], 'Timed build did not report zero warnings'
            attempt['ledger_test_elapsed_reported'] = re.findall(r'test exit \d+ after (\d+)s', attempt.get('summary', ''))
            expected_missing = [] if attempt['command'][1] == 'Mist.slnx' else sorted(set(projected['missing_assemblies']))
            assert projected['missing_assemblies'] == expected_missing
            assert all(c[k] for c in checks for k in ('counter_matches', 'all_definitions_resolve', 'exact_result_attributes', 'exact_definition_nodes', 'outcomes_match'))
            validations.append(dict(label=attempt['label'], checks=checks, identities=identities,
                                    missing_assemblies=projected['missing_assemblies']))
        attempts.append(attempt)
    packed = pack(attempts)
    assert unpack(packed) == attempts
    output = Path(sys.argv[1]) if len(sys.argv) > 1 else BUNDLE / 'attempts.json.gz'
    encoded = encode_execution_ids(packed)
    assert unpack(restore_execution_ids(encoded)) == attempts
    inventory = write_gzip(output, compact(encoded))
    readback = unpack(restore_execution_ids(expand(json.loads(gzip.decompress(output.read_bytes())))))
    assert readback == attempts
    (output.parent / 'extraction-validation.json').write_text(json.dumps(dict(schema=1, inventory=inventory,
        validated_against_raw=True, canonical_identity_policy='per-assembly execution ordinals and definition signature+duplicate ordinal bijections; original random UUID strings omitted; all ordered identities/names/mappings retained',
        validations=validations), indent=2) + '\n')
    print(json.dumps(dict(attempts=len(attempts), inventory=inventory, validated_assemblies=sum(len(v['checks']) for v in validations)), indent=2))

if __name__ == '__main__':
    main()
