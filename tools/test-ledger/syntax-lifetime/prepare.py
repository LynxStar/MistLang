#!/usr/bin/env python3
"""Build replay inputs and disjoint lifetime accounting from accepted observations."""
import gzip
import hashlib
import json
from collections import defaultdict
from pathlib import Path
import subprocess
import sys

ACCEPTED = 'tools/test-ledger/results/44314c04-5601f3bf'
REVISION = '2c26f37de73fa752b5bc1c99b37a9ffbde4df1e7'
STORM = 'b71f605438263e820b6271123f1eb703af458563'

def read(name):
    return json.loads(gzip.decompress(subprocess.check_output(['git', 'show', REVISION + ':' + ACCEPTED + '/' + name])))

def canonical(value):
    return json.dumps(value, sort_keys=True, separators=(',', ':'))

def tree_key(tree):
    return {k: v for k, v in tree.items() if k != 'id'}

def derive():
    identities, audit = read('identities.json.gz'), read('source-audit.json.gz')
    files = {}
    for f in audit['files']:
        path = f['path']
        actual = Path(path).read_bytes()
        assert hashlib.sha256(actual).hexdigest() == f['sha256'], path
        files[path] = {'sha256': f['sha256'], 'compilations': [], 'parses': [], 'standalone': []}
    keys, inputs, pending, key_hosts = {}, [], defaultdict(list), defaultdict(set)
    for capture in identities['processes']:
        process = capture['data']
        pid, roslyn = process['pid'], process['roslyn']
        for o in sorted(process['observations'], key=lambda v: v['sequence']):
            path = o['site'].split(':')[0]
            detail = o['detail']
            if o['site'].endswith('ParseText'):
                key = canonical(tree_key(detail))
                ident = hashlib.sha256(key.encode()).hexdigest()
                keys[ident] = tree_key(detail)
                key_hosts[ident].add(roslyn)
                row = {'pid': pid, 'sequence': o['sequence'], 'id': detail['id'], 'key': ident, 'roslyn': roslyn}
                files[path]['parses'].append(row)
                pending[pid, path].append(row)
            elif o['site'].endswith('.Create'):
                trees = [tree_key(t) for t in detail['trees']]
                tree_ids = [hashlib.sha256(canonical(t).encode()).hexdigest() for t in trees]
                retained = {t['id'] for t in detail['trees']}
                batch = pending.pop((pid, path), [])
                row = {'pid': pid, 'sequence': o['sequence'], 'roslyn': roslyn,
                    'keys': tree_ids, 'parseObservations': batch,
                    'unretained': [p for p in batch if p['id'] not in retained]}
                files[path]['compilations'].append(row)
                if trees and '/Storm.SourceGenerator/' in path:
                    replay = {'path': path, 'roslyn': roslyn, 'trees': trees,
                        'referenceNames': [Path(r['file']).stem for r in detail['references']],
                        'assemblyName': detail['AssemblyName']}
                    signature = canonical([path, trees, replay['referenceNames']])
                    if not any(i['_signature'] == signature for i in inputs):
                        inputs.append(dict(replay, _signature=signature, id=len(inputs)))
    for (pid, path), rows in pending.items():
        files[path]['standalone'].extend(rows)
    retained_occurrences = []
    unretained = []
    for path, f in files.items():
        for c in f['compilations']:
            retained_occurrences.extend((c['pid'], k) for k in c['keys'])
            unretained.extend(c['unretained'])
        f['summary'] = {'parses': len(f['parses']), 'compilations': len(f['compilations']),
            'unretained': sum(len(c['unretained']) for c in f['compilations']),
            'standalone': len(f['standalone']),
            'retainedOccurrences': sum(len(c['keys']) for c in f['compilations']),
            'processLocalKeys': len({(c['pid'], k) for c in f['compilations'] for k in c['keys']})}
    total_parses = sum(len(f['parses']) for f in files.values())
    standalone = sum(len(f['standalone']) for f in files.values())
    assert total_parses == 416 and len(keys) == 55 and len(unretained) == 198
    assert total_parses == len(unretained) + len(retained_occurrences) + standalone
    roles = defaultdict(set)
    for path, f in files.items():
        for c in f['compilations']:
            if '/Storm.SourceGenerator/' in path:
                names = ['runtime', 'ast', 'lexer', 'parser', 'origin-stub'] if len(c['keys']) == 5 else []
            elif 'MistGrammarMigrationPropertyTests' in path:
                names = ['runtime', 'lexer', 'origin-stub']
            else:
                names = ['emitter-result'] * len(c['keys'])
            for key, role in zip(c['keys'], names, strict=True):
                roles[key].add(role)
        for row in f['standalone']:
            roles[row['key']].add('standalone-ast')
    key_map = {}
    for key in keys:
        key_roles = sorted(roles[key])
        key_map[key] = {'roles': key_roles, 'hosts': sorted(key_hosts[key]),
            'observations': [dict(p, path=path) for path,f in files.items() for p in f['parses'] if p['key'] == key],
            'constantCandidate': bool(set(key_roles) & {'runtime', 'origin-stub'}),
            'reuseDisposition': 'Supported for immutable tree only with exact tool/input key; diagnostic order and cancellation timing are not promised',
            'nextQuestion': 'Separately funded retention and full-suite behavior/noise proof; preserve fresh compilation and runtime' if set(key_roles) & {'runtime','origin-stub'} else 'Preserve generating inputs; equality of captured output does not justify caching generation or runtime'}
    return {'schema': 1, 'source': subprocess.check_output(['git','rev-parse','HEAD'],text=True).strip(),
        'acceptedRevision': REVISION, 'acceptedBundle': ACCEPTED, 'storm': STORM,
        'files': files, 'keys': keys, 'keyMap': key_map, 'keyHosts': {k: sorted(v) for k,v in key_hosts.items()},
        'inputs': [{k:v for k,v in i.items() if k != '_signature'} for i in inputs],
        'partition': {'parses': total_parses, 'keys': len(keys), 'withinCallUnretained': len(unretained),
            'retainedOccurrences': len(retained_occurrences), 'standalone': standalone,
            'processLocalRetainedKeys': len(set(retained_occurrences)),
            'crossCompilationRetainedRepeats': len(retained_occurrences) - len(set(retained_occurrences))}}

if __name__ == '__main__':
    target = Path(sys.argv[1])
    data = derive()
    target.write_bytes(gzip.compress(canonical(data).encode(), mtime=0))
    print(canonical(data['partition']))
