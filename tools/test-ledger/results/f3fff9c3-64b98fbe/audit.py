#!/usr/bin/env python3
"""Collect complete owner observations; recompute without raw; verify committed Git readback."""
import argparse, collections, gzip, hashlib, json, os, platform, subprocess, sys, tempfile
from pathlib import Path
sys.dont_write_bytecode=True
BUNDLE=Path(__file__).resolve().parent; REPO=BUNDLE.parents[3]
sys.path.insert(0,str(REPO/'tools/test-ledger'))
from profile_extract import extract, expand
from profile_codec import unpack
SOURCE='f3fff9c39da10980a1a0c39a5585fe5f8cd72afb'
BASE=Path('tools/test-ledger/results/2f66b1d1-cea02fd4')
def load(path):return json.loads(gzip.decompress(path.read_bytes()))
def save(path,value):path.write_bytes(gzip.compress(json.dumps(value,sort_keys=True,separators=(',',':')).encode(),mtime=0))
def digest(path):
    data=path.read_bytes();return dict(path=str(path.relative_to(REPO)),bytes=len(data),sha256=hashlib.sha256(data).hexdigest())
def collect(scratch,destination=None):
    scratch=scratch.resolve()
    destination=destination or BUNDLE
    destination.mkdir(parents=True,exist_ok=True)
    attempts=[];raw=[]
    for path in sorted(scratch.glob('*/attempt.json'),key=lambda p:(json.loads(p.read_text())['utc'],p.parent.name)):
        attempt=json.loads(path.read_text());attempt['raw']=digest(path);raw.append(attempt['raw'])
        if 'ledger' in attempt:
            ledger=REPO/attempt['ledger'];projection,validation=extract(ledger,REPO)
            assert projection['assemblies'] and all(all(row[key] for key in ('counter_matches','all_definitions_resolve','exact_result_attributes','exact_definition_nodes','outcomes_match')) for row in validation)
            attempt.update(projection,validation=validation,summary=(ledger/'summary.txt').read_text(),failures=(ledger/'failures.txt').read_text())
            attempt['rawLogs']=[digest(ledger/p) for p in ('test.log','env.txt','summary.txt','failures.txt')]
            raw.extend(attempt['rawLogs']);raw.extend(a['raw'] for a in projection['assemblies'])
        log=path.parent/'command.log'
        if log.exists():
            raw.append(digest(log))
            if attempt.get('exit') not in (0,None):attempt['failureTranscript']=log.read_text()
        processes=[]
        for eventpath in sorted((path.parent/'events').glob('*.jsonl')):
            rows=[json.loads(line) for line in eventpath.read_text().splitlines()]
            assert all(row['pid']==int(eventpath.stem) for row in rows)
            identity=digest(eventpath);raw.append(identity);processes.append(dict(raw=identity,events=rows))
        attempt['processes']=processes;attempts.append(attempt)
    controls=[]
    for path in sorted(scratch.glob('*/output/controls.json')):
        controls.append(dict(raw=digest(path),data=json.loads(path.read_text())));raw.append(digest(path))
    patches=[]
    for path in sorted(scratch.glob('patch*/patch.json')):
        patches.append(dict(raw=digest(path),changes=json.loads(path.read_text()),diff=(path.parent/'patch.diff').read_text()))
    versions=[dict(raw=digest(path),text=path.read_text()) for path in sorted((scratch/'tool-versions').glob('*'))]
    value=dict(schema=1,source=SOURCE,attempts=attempts,controls=controls,patches=patches,toolVersions=versions,rawInputs=raw,
        extractor={name:digest(REPO/'tools/test-ledger'/name) for name in ('profile_extract.py','profile_codec.py')},
        host=dict(os=platform.platform(),machine=platform.machine(),python=platform.python_version(),cpus=os.cpu_count(),dotnet='/Users/lynxstar/.dotnet/dotnet',sdk='10.0.113',runtime='10.0.13',globalJson=(REPO/'global.json').exists(),storm=subprocess.check_output(['git','-C','Source/Storm.SourceGenerator','rev-parse','HEAD'],cwd=REPO,text=True).strip()),
        limitations='Count/identity/outcome-only observations. TRX successful stdout omitted; native failure details and control stdout retained. No per-call times, allocation, GC, overhead, critical-path or saving attribution. File identity reflects observation-time bytes; no future-cache safety inferred. PIDs/object IDs are capture-local. Incidental wrapper/TRX durations are provenance only.')
    save(destination/'observations.json.gz',value);assert load(destination/'observations.json.gz')==value
    derived=recompute(value,load(BUNDLE/'source-map.json.gz'))
    save(destination/'derived.json.gz',derived)
    print('raw reconciliation and complete semantic gzip roundtrip passed:',len(attempts),'attempts; output',destination)
    if destination==BUNDLE:check()
def cases(attempt,selected=None):
    rows=[]
    for assembly in attempt.get('assemblies',[]):
        definitions={d[1]['id']:d for d in assembly['definitions']}
        for attrs,details in assembly['results']:
            d=definitions[attrs['testId']];method=next((n[1] for n in d[3] if n[0]=='TestMethod'),{})
            cls=method.get('className','')
            if selected is not None and not any(cls.endswith('.'+name) for name in selected):continue
            rows.append((assembly['assembly'],cls,method.get('name'),attrs.get('testName'),attrs.get('outcome')))
    return rows
def recompute(value,source):
    totals=[];allcalls=[]
    for attempt in value['attempts']:
        counters=collections.Counter();owners=collections.Counter();calls=[];cores=[]
        for process in attempt['processes']:
            grouped=collections.defaultdict(list);control=None;labels={}
            for ordinal,event in enumerate(process['events']):
                counters[event['branch']]+=1
                if event['branch']=='control-case':control=event['data']['name']
                if event['branch']=='begin':labels[event['call']]=control
                if event['branch']=='core-build':continue
                if event['call']>0:grouped[event['call']].append((ordinal,event))
            for call,events in grouped.items():
                assert events[0][1]['branch']=='begin' and events[-1][1]['branch']=='end'
                bybranch=collections.defaultdict(list)
                for ordinal,event in events:bybranch[event['branch']].append(event['data'])
                begin=bybranch['begin'][0];frames=begin['callers'];testframes=[frame for frame in frames if frame.startswith('Mist.Tests.')]
                owner=testframes[0] if testframes else frames[-1]
                owners[owner]+=1
                sourcefiles=bybranch['sources'][0]['files'] if 'sources' in bybranch else []
                if 'syntax' in bybranch:assert bybranch['syntax'][0]['count']==len(sourcefiles)
                if 'compilation' in bybranch:
                    assert 'syntax' in bybranch and len(bybranch['compilation'])==1
                    c=bybranch['compilation'][0];core=c['core'];references=c['references'];cores.append((events[0][1]['pid'],[r['identity'] for r in core]))
                    assert references[:len(core)]==core
                    expected=[path for path in bybranch['plan'][0]['Paths'] if any(r.get('Display')==path for r in references[len(core):])]
                    assert [r['Display'] for r in references[len(core):]]==expected
                if 'emit' in bybranch:
                    success=bybranch['emit'][0]['Success']
                    assert ('runtimeconfig' in bybranch)==success
                    assert ('deployment' in bybranch)==success
                    assert ('cleanup' in bybranch)==(not success)
                if 'deployment' in bybranch:
                    count=len(bybranch['deployment'][0]['copies'])
                    assert len(bybranch['copy-success'])+len(bybranch['copy-refusal'])==count
                row=dict(attempt=attempt['label'],pid=events[0][1]['pid'],call=call,control=labels[call],owner=owner,callers=frames,
                    options=begin['options'],branches={k:len(v) for k,v in bybranch.items()},
                    syntaxFiles=len(sourcefiles),syntaxInput=[dict(path=f['path'],sha256=f['sha256']) for f in sourcefiles],
                    references=len(bybranch['compilation'][0]['references']) if 'compilation' in bybranch else 0,
                    emitSuccess=bybranch['emit'][0]['Success'] if 'emit' in bybranch else None,
                    copies=len(bybranch['deployment'][0]['copies']) if 'deployment' in bybranch else 0)
                calls.append(row);allcalls.append(row)
        for pid in {p for p,_ in cores}:
            sets=[ids for p,ids in cores if p==pid];assert all(ids==sets[0] for ids in sets)
        totals.append(dict(label=attempt['label'],exit=attempt.get('exit'),deferred=attempt.get('deferred'),cases=len(cases(attempt)),outcomes=dict(collections.Counter(row[-1] for row in cases(attempt))),branches=dict(counters),owners=dict(owners),calls=calls))
    selected=[Path(row['path']).stem for row in source['selected']]
    baseline=unpack(expand(load(REPO/BASE/'executions.json.gz')))
    historic=next(row for row in baseline if row['label']=='bi-1')
    historiccases=collections.Counter(cases(historic,selected))
    populations=[]
    for attempt in value['attempts']:
        if 'assemblies' not in attempt:continue
        current=collections.Counter(cases(attempt))
        populations.append(dict(label=attempt['label'],historicalCases=sum(historiccases.values()),currentCases=sum(current.values()),equal=current==historiccases,added=list((current-historiccases).elements()),removed=list((historiccases-current).elements())))
    controlrows=[dict(raw=row['raw'],cases=len([r for r in row['data']['rows'] if 'name' in r]),checks=len(row['data']['checks']),rows=row['data']['rows']) for row in value['controls']]
    return dict(schema=1,attempts=totals,populationComparison=populations,controls=controlrows,
        selectedClasses=len(selected),selectedAssertions=sum(row['assertions'] for row in source['selected']),
        historicalAttributionLimit='Accepted aggregate counters omit per-call source timelines/parent IDs. No exact historical case/child split or elapsed saving inferred.')
def check(write=False):
    value=load(BUNDLE/'observations.json.gz');source=load(BUNDLE/'source-map.json.gz');derived=recompute(value,source)
    if write:save(BUNDLE/'derived.json.gz',derived)
    else:assert derived==load(BUNDLE/'derived.json.gz')
    print(json.dumps(dict(selectedClasses=derived['selectedClasses'],selectedAssertions=derived['selectedAssertions'],attempts=[{k:v for k,v in a.items() if k not in ('calls','owners')} for a in derived['attempts']],populations=derived['populationComparison'],controls=[{k:v for k,v in row.items() if k!='rows'} for row in derived['controls']]),indent=2))
    return derived

def readback(checkpoint):
    relative=BUNDLE.relative_to(REPO)
    paths=subprocess.check_output(['git','ls-tree','-r','--name-only',checkpoint,'--',str(relative)],cwd=REPO,text=True).splitlines()
    assert paths
    with tempfile.TemporaryDirectory(prefix='ownership2511-readback-') as temporary:
        root=Path(temporary)
        needed=paths+[str(BASE/'executions.json.gz'),'tools/test-ledger/profile_extract.py','tools/test-ledger/profile_codec.py']
        for path in needed:
            raw=subprocess.check_output(['git','show',checkpoint+':'+path],cwd=REPO);out=root/path;out.parent.mkdir(parents=True,exist_ok=True);out.write_bytes(raw)
        result=subprocess.run([sys.executable,str(root/relative/'audit.py'),'check'],capture_output=True,text=True)
        assert result.returncode==0,result.stdout+result.stderr
        source=load(root/relative/'source-map.json.gz')
        process=subprocess.Popen(['git','cat-file','--batch'],cwd=REPO,stdin=subprocess.PIPE,stdout=subprocess.PIPE)
        for row in source['files']:
            process.stdin.write((SOURCE+':'+row['path']+'\n').encode());process.stdin.flush()
            header=process.stdout.readline().split();raw=process.stdout.read(int(header[2]));assert process.stdout.read(1)==b'\n'
            assert hashlib.sha256(raw).hexdigest()==row['sha256']
        process.stdin.close();assert process.wait()==0
        print(json.dumps(dict(checkpoint=checkpoint,bundleFiles=len(paths),gitOnlyRecomputation=True,sourceHashes=len(source['files'])),indent=2))
if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('mode',choices=['collect','check','readback']);parser.add_argument('input',nargs='?');parser.add_argument('--output',type=Path);args=parser.parse_args()
    if args.mode=='collect':collect(Path(args.input or REPO/'TestResults/ownership2511'),args.output)
    elif args.mode=='readback':readback(args.input or 'HEAD')
    else:check()
