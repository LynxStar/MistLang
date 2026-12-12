#!/usr/bin/env python3
"""Validate complete owner observations and reproduce the retained checkpoint from Git bytes."""
import argparse
from collections import Counter
import gzip
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
sys.dont_write_bytecode = True
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
RELATIVE = BUNDLE.relative_to(REPO)
from analyze import load, derive, SOURCE
from census import packed
from resolver_audit import check as check_resolvers


def check(bundle):
    observations = load(bundle / 'observations.json.gz')
    expected = derive(observations)
    assert packed(expected) == (bundle / 'derived.json.gz').read_bytes()
    assert expected['nativeTotals']['construct']==expected['nativeTotals']['dispose']==79
    assert expected['nativeTotals']['build']==78 and expected['nativeTotals']['project']==98
    assert expected['nativeTotals']['factory-create']==11 and expected['nativeTotals']['create-over']==14
    assert expected['preservedCaseMultiset'] and expected['observedUnionCases']==247
    current=Counter()
    for attempt in expected['attempts']:
        if attempt['mode']=='ledger' and attempt['status']=='finished' and not attempt['instrument']:
            current |= Counter({tuple(row[:-1]):row[-1] for row in attempt['cases']})
    for attempt in load(bundle/'historical.json.gz')['populations']:
        historical=Counter({tuple(row[:-1]):row[-1] for row in attempt['cases']})
        assert Counter({key[:2]:value for key,value in current.items()})==Counter({key[:2]:value for key,value in historical.items()})
        if all(key[2]=='Passed' for key in historical):
            assert current==historical
    assert all(row['missing']==0 for row in expected['memberCoverage'] if row['label'] in expected['decisiveLabels'])
    assert not expected['memberInventoryErrors'] and all(row['sameMemberPopulation'] for row in expected['reflectionVariants'])
    owner_attempts = [r for r in expected['attempts'] if 'ownerSummary' in r and r['status'] == 'finished']
    assert owner_attempts
    for attempt in owner_attempts:
        data = attempt['ownerSummary']
        assert data['equivalentFreshOutputs'] and data['distinctAdditionalAssemblyOutput'] and data['directEquivalentOutputs']
        assert all(len(set(ids)) == len(ids) for ids in data['freshProviderIdentities'].values())
        assert all(value for value in data['lifetime'].values() if isinstance(value,bool))
        assert data['lifetime']['tupleReadersBefore'] == data['lifetime']['tupleReadersAfter']
        assert data['factoryControls']['unregisteredCount'] == data['factoryControls']['resolverOnlyCount'] == data['factoryControls']['missingCount'] == 0
        assert len(data['factoryControls']['diagnostics']) == 1
        assert data['lookupOnly']['resolverIsNull'] and data['lookupOnly']['found']
        assert all(row['medianBytes'] == 0 for row in data['allocations'] if row['operation'] == 'empty-control')
    for attempt in observations['attempts']:
        if attempt['status'] != 'finished':
            continue
        assert attempt['exit'] == 0 and all(p['exit'] == 0 and p['zero_warnings'] for p in attempt['preparations'])
        assert not attempt['before'] and not attempt['beforeProbe']
        if attempt['mode']=='owner':
            assert not attempt['after'] and not any(sample['outsiders'] for sample in attempt['samples'])
        if 'assemblies' in attempt:
            assert not attempt['failures']
            assert all(row[0]['outcome'] == 'Passed' for a in attempt['assemblies'] for row in a['results'])
        if 'owner' in attempt:
            assert not attempt['sourceState'], 'Owner allocations must use restored production/test inputs'
            assert all(c['unbuiltResolverIsNull'] and c['aliasIsOwnStandard'] and c['coldMemberResult'].startswith('ICE:') for c in attempt['owner']['providerCaptures'])
    for row in load(bundle / 'census.json.gz')['source']:
        raw = subprocess.check_output(['git', 'show', SOURCE + ':' + row['path']], cwd=REPO)
        assert hashlib.sha256(raw).hexdigest() == row['sha256']
    check_resolvers(bundle)
    print('PASS: exact derivation, case outcomes, clean runner controls, fresh equivalent outputs, added-input falsification, lifetime/interner/disposal/negative controls, cold state and source identities')


def readback(checkpoint):
    names = subprocess.check_output(['git', 'ls-tree', '-r', '--name-only', checkpoint, '--', str(RELATIVE)], cwd=REPO, text=True).splitlines()
    assert names
    extra = ['tools/test-ledger/' + name for name in ('profile_extract.py','profile_codec.py')]
    extra += ['tools/test-ledger/results/2f66b1d1-cea02fd4/' + name for name in ('executions.json.gz','attribution.json.gz')]
    with tempfile.TemporaryDirectory(prefix='metadata2512-readback-') as directory:
        root = Path(directory)
        for name in names + extra:
            target = root / name
            target.parent.mkdir(parents=True,exist_ok=True)
            target.write_bytes(subprocess.check_output(['git','show',checkpoint+':'+name],cwd=REPO))
        bundle = root / RELATIVE
        originals = {name:(bundle/name).read_bytes() for name in ('derived.json.gz','historical.json.gz','resolver-coverage.json.gz')}
        environment = dict(os.environ, GIT_DIR=subprocess.check_output(['git','rev-parse','--absolute-git-dir'],cwd=REPO,text=True).strip(),GIT_WORK_TREE=str(REPO),PYTHONDONTWRITEBYTECODE='1')
        for command in ([sys.executable,str(bundle/'analyze.py'),'recompute'],[sys.executable,str(bundle/'analyze.py'),'historical'],[sys.executable,str(bundle/'resolver_audit.py'),'recompute','--bundle',str(bundle)]):
            result=subprocess.run(command,cwd=REPO,env=environment,capture_output=True,text=True)
            assert result.returncode == 0,result.stdout+result.stderr
        for name,data in originals.items():
            assert (bundle/name).read_bytes() == data,name
        result=subprocess.run([sys.executable,str(bundle/'verify.py'),'check','--bundle',str(bundle)],cwd=REPO,env=environment,capture_output=True,text=True)
        assert result.returncode == 0,result.stdout+result.stderr
        for name in names:
            subprocess.run(['git','ls-files','--error-unmatch',name],cwd=REPO,stdout=subprocess.DEVNULL,check=True)
    print('PASS: every bundle file tracked/readable; byte-identical derived and historical recomputation from Git without worker raw files')


if __name__ == '__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode',choices=['check','readback'])
    parser.add_argument('--bundle',type=Path,default=BUNDLE)
    parser.add_argument('--checkpoint',default='HEAD')
    args=parser.parse_args()
    check(args.bundle) if args.mode=='check' else readback(args.checkpoint)
