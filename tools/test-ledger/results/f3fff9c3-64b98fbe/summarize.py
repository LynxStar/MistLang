#!/usr/bin/env python3
"""Derive all reported owner-work cardinalities from complete normalized observations."""
import argparse, collections, gzip, json, subprocess, sys, tempfile
from pathlib import Path
BUNDLE=Path(__file__).resolve().parent;REPO=BUNDLE.parents[3]
def load(path):return json.loads(gzip.decompress(path.read_bytes()))
def compute():
    value=load(BUNDLE/'observations.json.gz');out=[]
    for attempt in value['attempts']:
        events=[e for p in attempt['processes'] for e in p['events']]
        if not events:continue
        sources=[f for e in events if e['branch']=='sources' for f in e['data']['files']]
        extra=[];core=[];copies=[];referencegroups=collections.defaultdict(list);copyowners=collections.Counter()
        begins={(e['pid'],e['call']):e['data'] for e in events if e['branch']=='begin'}
        for e in events:
            if e['branch']=='compilation':
                c=e['data'];core.extend((e['pid'],r['identity']) for r in c['core'])
                for r in c['references'][len(c['core']):]:
                    extra.append((e['pid'],r['identity']))
                    key=(r['Display'],r['file']['sha256'],r['Kind'],tuple(r['Aliases']),r['EmbedInteropTypes'])
                    referencegroups[key].append(dict(pid=e['pid'],call=e['call'],identity=r['identity']))
            if e['branch']=='deployment':
                copies.extend(e['data']['copies']);b=begins[e['pid'],e['call']]
                owner=next((f for f in b['callers'] if f.startswith('Mist.Tests.')),b['callers'][-1])
                copyowners[owner]+=len(e['data']['copies'])
        groups=[dict(path=k[0],sha256=k[1],kind=k[2],aliases=list(k[3]),embedInteropTypes=k[4],observations=v) for k,v in referencegroups.items()]
        out.append(dict(label=attempt['label'],branches=dict(collections.Counter(e['branch'] for e in events)),
            outputKinds=dict(collections.Counter(e['data']['options']['outputType'] for e in events if e['branch']=='begin')),
            sources=dict(occurrences=len(sources),bytes=sum(f['bytes'] for f in sources),distinctContentHashes=len({f['sha256'] for f in sources}),
                groups=[dict(sha256=key,occurrences=sum(f['sha256']==key for f in sources)) for key in sorted({f['sha256'] for f in sources})]),
            core=dict(retainedObservations=len(core),distinctPidLocalObjects=len(set(core))),
            additionalReferences=dict(retainedObservations=len(extra),distinctPidLocalObjects=len(set(extra)),distinctOrderedElementInputKeys=len(groups),groups=groups),
            deployment=dict(plannedCopies=len(copies),plannedSourceBytes=sum(c['source']['bytes'] for c in copies),owners=dict(copyowners)),
            limitations='Reference counts describe retained initial compilation inputs, not an upper bound on factory invocation/allocation; facade image references append afterward. Source byte equality excludes paths and is not a sufficient cache key. Bytes/copies/objects are owner-work observations, not elapsed savings.'))
    return dict(schema=1,attempts=out)
def check():
    actual=compute();expected=json.loads((BUNDLE/'summary.json').read_text());assert actual==expected;print('summary recomputation passed')
def readback(commit):
    rel=BUNDLE.relative_to(REPO)
    with tempfile.TemporaryDirectory(prefix='ownership2511-summary-') as temporary:
        root=Path(temporary)
        for name in ('summarize.py','observations.json.gz','summary.json'):
            path=str(rel/name);raw=subprocess.check_output(['git','show',commit+':'+path],cwd=REPO);out=root/path;out.parent.mkdir(parents=True,exist_ok=True);out.write_bytes(raw)
        subprocess.run([sys.executable,str(root/rel/'summarize.py'),'check'],check=True)
    print('summary Git readback passed:',commit)
if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('mode',choices=['write','check','readback']);p.add_argument('commit',nargs='?',default='HEAD');args=p.parse_args()
    if args.mode=='write':(BUNDLE/'summary.json').write_text(json.dumps(compute(),indent=2)+'\n')
    elif args.mode=='check':check()
    else:readback(args.commit)
