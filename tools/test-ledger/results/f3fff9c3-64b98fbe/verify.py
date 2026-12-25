#!/usr/bin/env python3
"""Check completion gates, evidence integrity and preservation from normalized inputs."""
import gzip,hashlib,json,subprocess,sys,tempfile
from pathlib import Path
BUNDLE=Path(__file__).resolve().parent;REPO=BUNDLE.parents[3]
def load(name):return json.loads(gzip.decompress((BUNDLE/name).read_bytes()))
def check():
    value=load('observations.json.gz');derived=load('derived.json.gz');source=load('source-map.json.gz')
    attempts={a['label']:a for a in value['attempts']}
    for label in ('build-active5','build-observer-final','controls-build4','controls-build5','build-restored','active-ledger4','control-ledger','format-restored'):
        assert attempts[label]['exit']==0,label
    for label in ('build-active5','build-observer-final','controls-build4','controls-build5','build-restored'):
        output='\n'.join(attempts[label]['buildSummary']);assert '0 Warning(s)' in output and '0 Error(s)' in output,label
    for a in derived['populationComparison']:assert a['equal'] and a['currentCases']==83
    assert len(derived['populationComparison'])==2
    assert all('exit' in a for a in value['attempts'])
    for version in value['toolVersions']:
        assert hashlib.sha256(version['text'].encode()).hexdigest()==version['raw']['sha256']
    finals=[c for c in value['controls'] if '/controls-final2/' in c['raw']['path']]
    assert len(finals)==1
    data=finals[0]['data'];assert len(data['checks'])==18
    rows=[r for r in data['rows'] if 'name' in r];assert len(rows)==12 and sum(r['Succeeded'] for r in rows)==7
    runtime=[r for r in data['rows'] if 'runtime' in r]
    assert [r['stdout'].strip() for r in runtime]==['owner-control','reference','reference','runtime']
    assert all(r['exit']==0 and r['stderr']=='' for r in runtime)
    assert all(r['historical'][0]['identical'] for r in source['selected'])
    assert len(source['selected'])==31
    bypath={r['path']:r for r in source['files']}
    patch=next(p for p in value['patches'] if '/patch3/' in p['raw']['path'])
    for row in patch['changes']:assert row['original']==bypath[row['path']]['sha256']
    active=next(a for a in derived['attempts'] if a['label']=='active-ledger4')
    expected={'begin':29,'plan':29,'sources':28,'syntax':27,'core-build':1,'compilation':27,'emit':27,'cleanup':2,'runtimeconfig':25,'deployment':25,'copy-success':149,'facade-write':2,'end':29}
    assert all(active['branches'][key]==count for key,count in expected.items())
    print('completion, raw-source-version integrity, controls, population, patch restoration identities and count gates passed')
def readback(commit):
    rel=BUNDLE.relative_to(REPO)
    with tempfile.TemporaryDirectory(prefix='ownership2511-gates-') as temporary:
        root=Path(temporary)
        for name in ('verify.py','observations.json.gz','derived.json.gz','source-map.json.gz'):
            path=str(rel/name);raw=subprocess.check_output(['git','show',commit+':'+path],cwd=REPO);out=root/path;out.parent.mkdir(parents=True,exist_ok=True);out.write_bytes(raw)
        subprocess.run([sys.executable,str(root/rel/'verify.py')],check=True)
    print('completion-gate Git readback passed:',commit)
if __name__=='__main__':
    if len(sys.argv)>1:readback(sys.argv[1])
    else:check()
