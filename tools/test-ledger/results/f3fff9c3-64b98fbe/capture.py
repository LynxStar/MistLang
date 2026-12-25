#!/usr/bin/env python3
"""Serialize branch audit captures; retain every launch/deferral and owned binary hashes."""
import fcntl, hashlib, json, os, subprocess, sys, time
from pathlib import Path
BUNDLE=Path(__file__).resolve().parent
REPO=BUNDLE.parents[3]
label=sys.argv[1]; command=sys.argv[2:]
scratch=Path(os.environ.get('MIST_AUDIT_SCRATCH',REPO/'TestResults/ownership2511')).resolve()
attempt=scratch/label; attempt.mkdir(parents=True,exist_ok=False)
admitted={}
def node_services():
    services={}
    for line in subprocess.check_output(['ps','-axo','pid=,ppid=,time=,args='],text=True).splitlines():
        parts=line.strip().split(None,3)
        if len(parts)==4 and parts[1]=='1' and all(flag in parts[3] for flag in ('/MSBuild.dll','/nodemode:1','/nodeReuse:true')):
            services[int(parts[0])]=dict(pid=int(parts[0]),parent=1,cpuTime=parts[2],kind='orphan reusable MSBuild node',flags=['nodemode:1','nodeReuse:true'])
    return services
def processes():
    rows=[]
    for line in subprocess.check_output(['ps','-axo','pid=,ppid=,comm='],text=True).splitlines():
        v=line.strip().split(None,2)
        if len(v)==3: rows.append((int(v[0]),int(v[1]),Path(v[2]).name))
    owned={os.getpid()}
    while True:
        expanded=owned|{pid for pid,parent,_ in rows if parent in owned}
        if expanded==owned: break
        owned=expanded
    current=node_services() if admitted else {}
    return [dict(pid=pid,parent=parent,executable=name) for pid,parent,name in rows if pid not in owned and name in ('dotnet','testhost','MSBuild') and not (pid in admitted and current.get(pid)==admitted[pid])]
def save(): (attempt/'attempt.json').write_text(json.dumps(record,indent=2)+'\n')
record=dict(schema=1,label=label,command=command,utc=time.strftime('%Y-%m-%dT%H:%M:%SZ',time.gmtime()),source=subprocess.check_output(['git','rev-parse','HEAD'],cwd=REPO,text=True).strip(),lock='/tmp/mist-performance-runner.lock',measurement='counts/identities/outcomes only; elapsed fields are provenance, not timing comparisons',foreignDuring=[])
with open(record['lock'],'a') as lock:
    record['busyDeferrals']=[]
    while True:
        try:
            fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
            break
        except BlockingIOError:
            record['busyDeferrals'].append(dict(utc=time.strftime('%Y-%m-%dT%H:%M:%SZ',time.gmtime()),reason='campaign lock held'))
            if os.environ.get('MIST_AUDIT_WAIT')!='1':
                record.update(deferred='campaign lock held',exit=None);save();sys.exit(75)
            save();time.sleep(10)
    if os.environ.get('MIST_AUDIT_ALLOW_IDLE_NODES')=='1':
        first=node_services();time.sleep(1);second=node_services()
        admitted={pid:row for pid,row in second.items() if first.get(pid)==row}
        record['idleServicePrechecks']=dict(intervalSeconds=1,first=list(first.values()),second=list(second.values()),admitted=list(admitted.values()),claim='Counts only. Any subsequent CPU-time/parent/flag change reclassifies the PID as foreign work; no elapsed/GC/allocation/overhead comparison permitted.')
    before=processes()
    if before and os.environ.get('MIST_AUDIT_COUNT_ONLY_CONCURRENT')=='1':
        record['countOnlyConcurrentAdmission']=dict(foreignAtLaunch=before,reason='Owner input/count/outcome capture only; foreign work retained; no timing/allocation/GC/overhead claims. Campaign lock remains held.')
    while before and os.environ.get('MIST_AUDIT_COUNT_ONLY_CONCURRENT')!='1':
        record['busyDeferrals'].append(dict(utc=time.strftime('%Y-%m-%dT%H:%M:%SZ',time.gmtime()),reason='foreign dotnet runner busy',processes=before))
        if os.environ.get('MIST_AUDIT_WAIT')!='1':
            record.update(foreignBefore=before,deferred='foreign dotnet runner busy',exit=None);save();sys.exit(75)
        save();time.sleep(10);before=processes()
    record['foreignBefore']=before
    env=dict(os.environ,PATH='/Users/lynxstar/.dotnet:'+os.environ['PATH'],DOTNET_USE_POLLING_FILE_WATCHER='1',MSBUILDDISABLENODEREUSE='1')
    if label.startswith('active') or label.startswith('controls'):
        env['MIST_BRANCH_PROBE']=str(attempt/'events')
    record['environment']={k:env.get(k) for k in ('DOTNET_USE_POLLING_FILE_WATCHER','MSBUILDDISABLENODEREUSE','DOTNET_GCServer','DOTNET_TieredCompilation')}
    record['toolInputs']=[dict(path=path.name,sha256=hashlib.sha256(path.read_bytes()).hexdigest()) for path in sorted(BUNDLE.iterdir()) if path.suffix in ('.py','.cs','.csproj')]
    record['binaries']=[]
    for path in ('Source/Mist/bin/Debug/net10.0/Mist.Core.dll','Test/Mist.Tests/bin/Debug/net10.0/Mist.Tests.dll','Source/Storm.SourceGenerator/bin/Debug/netstandard2.0/Storm.SourceGenerator.dll'):
        p=REPO/path
        if p.exists(): record['binaries'].append(dict(path=path,sha256=hashlib.sha256(p.read_bytes()).hexdigest(),bytes=p.stat().st_size))
    ledger=command[0]=='tools/test-ledger/run.sh'
    if ledger:
        env['LEDGER_NO_BUILD']='1'
        record['environment']['LEDGER_NO_BUILD']='1'
    log=None if ledger else (attempt/'command.log').open('w')
    start=time.perf_counter(); child=subprocess.Popen(command,cwd=REPO,env=env,stdout=log,stderr=log)
    observed={}
    while child.poll() is None:
        for row in processes(): observed[row['pid']]=row
        time.sleep(.2)
    if log: log.close()
    record.update(exit=child.returncode,elapsedSeconds=time.perf_counter()-start,foreignDuring=list(observed.values()),idleServicesAtEnd=list(node_services().values()) if admitted else [])
    if ledger: record['ledger']=str((REPO/'TestResults/ledger/latest').resolve().relative_to(REPO))
    else:
        content=(attempt/'command.log').read_text(); print(content,end='')
        record['rawCommandLog']=dict(path=str((attempt/'command.log').relative_to(REPO)),bytes=len(content.encode()),sha256=hashlib.sha256((attempt/'command.log').read_bytes()).hexdigest())
        record['buildSummary']=[line for line in content.splitlines() if any(x in line for x in ('Warning(s)','Error(s)','warning ','error ','Build succeeded','Build FAILED'))]
    save();sys.exit(child.returncode)
