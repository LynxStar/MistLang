#!/usr/bin/env python3
"""One serialized, prepared, uninstrumented ledger invocation; stdout is inherited."""
import datetime
import fcntl
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import time

REPO = Path(__file__).resolve().parents[4]
os.chdir(REPO)
label, variant, stratum, *extra = sys.argv[1:]
scratch = REPO / 'TestResults' / 'MIST-2527' / label
scratch.mkdir(parents=True, exist_ok=False)
record_path = scratch / 'attempt.json'
IDLE_SERVICES = {}
env = dict(os.environ, PATH='/Users/lynxstar/.dotnet:' + os.environ['PATH'],
           DOTNET_USE_POLLING_FILE_WATCHER='1', MSBUILDDISABLENODEREUSE='1')
env.pop('LEDGER_NO_BUILD', None)

def now():
    return datetime.datetime.now(datetime.timezone.utc).isoformat()

def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def command(args):
    return subprocess.check_output(args, text=True).strip()

def service_snapshot():
    rows = []
    for line in command(['ps', '-axo', 'pid=,ppid=,time=,command=']).splitlines():
        parts = line.strip().split(None, 3)
        if len(parts) == 4:
            pid, parent, cpu, cmd = parts
            rows.append(dict(pid=int(pid), parent=int(parent), cpu=cpu,
                             msbuild_node='/nodemode:' in cmd and '/nodeReuse:true' in cmd))
    children = {r['parent'] for r in rows}
    return {r['pid']: r for r in rows if r['msbuild_node'] and r['parent'] == 1 and r['pid'] not in children}

def qualify_services(stage):
    first = service_snapshot()
    time.sleep(1)
    second = service_snapshot()
    IDLE_SERVICES.clear()
    IDLE_SERVICES.update({pid: row for pid, row in second.items() if pid in first and first[pid]['cpu'] == row['cpu']})
    record.setdefault('service_checks', []).append(dict(stage=stage, first=list(first.values()), second=list(second.values()), excluded=list(IDLE_SERVICES.values())))

def processes():
    rows = []
    for line in command(['ps', '-axo', 'pid=,ppid=,pcpu=,rss=,comm=']).splitlines():
        parts = line.strip().split(None, 4)
        if len(parts) == 5:
            rows.append((int(parts[0]), int(parts[1]), parts[2], parts[3], Path(parts[4]).name))
    owned = {os.getpid()}
    while True:
        expanded = owned | {p[0] for p in rows if p[1] in owned}
        if expanded == owned:
            break
        owned = expanded
    services = service_snapshot()
    return [list(p) for p in rows if p[0] not in owned and p[4] in ('dotnet', 'testhost', 'MSBuild')
            and not (p[0] in IDLE_SERVICES and p[0] in services and IDLE_SERVICES[p[0]]['cpu'] == services[p[0]]['cpu'])]

def save():
    record_path.write_text(json.dumps(record, indent=2) + '\n')

record = dict(schema=1, label=label, variant=variant, stratum=stratum, utc=now(),
              lock='/tmp/mist-performance-runner.lock', busy=[], environment={k: env.get(k) for k in (
                  'DOTNET_USE_POLLING_FILE_WATCHER', 'MSBUILDDISABLENODEREUSE', 'DOTNET_GCServer',
                  'DOTNET_TieredCompilation', 'DOTNET_TieredPGO', 'COMPlus_gcServer', 'FSCheck_Replay')})
save()
with open(record['lock'], 'a') as lock:
    fcntl.flock(lock, fcntl.LOCK_EX)
    while True:
        qualify_services('before')
        outside = processes()
        jobs = outside
        if not jobs:
            break
        record['busy'].append(dict(utc=now(), processes=outside))
        save()
        print('Runner busy; retained deferral', label, flush=True)
        time.sleep(10)
    record.update(source=command(['git', 'rev-parse', 'HEAD']),
                  origin_main=command(['git', 'rev-parse', 'origin/main']),
                  submodules=command(['git', 'submodule', 'status']),
                  dirty=command(['git', 'status', '--short']),
                  diff=command(['git', 'diff', 'HEAD', '--', 'Source', 'Test']),
                  load_before=os.getloadavg(), processes_before=outside,
                  host=command(['uname', '-a']), sdk=command(['/Users/lynxstar/.dotnet/dotnet', '--version']))
    prep = scratch / 'preparation-build.log'
    record['preparation_started'] = now()
    with prep.open('w') as stream:
        status = subprocess.run(['dotnet', 'build', 'Mist.slnx'], env=env, stdout=stream, stderr=subprocess.STDOUT).returncode
    text = prep.read_text()
    record['preparation'] = dict(command=['dotnet', 'build', 'Mist.slnx'], path=str(prep.relative_to(REPO)),
                                 bytes=prep.stat().st_size, sha256=sha(prep), exit=status,
                                 zero_warnings=bool(re.search(r'\b0 Warning\(s\)', text)))
    print(text[-1600:], flush=True)
    if status or not record['preparation']['zero_warnings']:
        record.update(exit=status or 1, exclusion='preparation failure or warnings')
        save()
        sys.exit(1)
    record['binaries'] = {str(p): sha(p) for p in sorted(Path('Test').glob('*/bin/Debug/net10.0/*.dll'))}
    record['binaries'].update({str(p): sha(p) for pattern in ('Source/Storm.SourceGenerator/Test/*/bin/Debug/net10.0/*.dll', 'Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/*.dll', 'Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/*.runtimeconfig.json') for p in sorted(Path('.').glob(pattern))})
    record['runner_inputs'] = {str(p): sha(p) for p in (Path('tools/test-ledger/run.sh'), Path('tools/test-ledger/failures.py'), Path(__file__))}
    record['source_inputs'] = {str(p): sha(p) for p in sorted(Path('Source/Standard').rglob('*.mist'))}
    qualify_services('after-preparation')
    record['processes_after_preparation'] = processes()
    if record['processes_after_preparation']:
        record.update(exit=75, exclusion='outside job after preparation')
        save()
        sys.exit(75)
    if stratum == 'test-only':
        env['LEDGER_NO_BUILD'] = '1'
    target = 'Test/Mist.Tests' if extra else 'Mist.slnx'
    cmd = ['tools/test-ledger/run.sh', target] + (['--filter', extra[0]] if extra else [])
    record.update(command=cmd, measured_started=now(), no_build=env.get('LEDGER_NO_BUILD'))
    save()
    begin = time.perf_counter()
    process = subprocess.Popen(cmd, env=env)
    observations = []
    while process.poll() is None:
        rows = processes()
        if rows:
            observations.append(dict(utc=now(), processes=rows))
        time.sleep(0.5)
    elapsed = time.perf_counter() - begin
    ledger = Path('TestResults/ledger/latest').resolve()
    record.update(exit=process.returncode, elapsed_seconds=elapsed, measured_finished=now(),
                  foreign_during=observations, load_after=os.getloadavg(), ledger=str(ledger.relative_to(REPO)))
    record['summary'] = (ledger / 'summary.txt').read_text()
    record['failures'] = (ledger / 'failures.txt').read_text()
    print(record['summary'], record['failures'], flush=True)
    record['raw'] = [dict(path=str(p.relative_to(REPO)), bytes=p.stat().st_size, sha256=sha(p))
                     for p in sorted(ledger.rglob('*')) if p.is_file()]
    record['build_elapsed'] = re.findall(r'Time Elapsed (.*)', (ledger / 'build.log').read_text()) if (ledger / 'build.log').exists() else []
    record['seeds_and_nonpassing'] = re.findall(r'^.*(?:Failed|Skipped|seed|Seed|Replay).*$', (ledger / 'test.log').read_text(), re.M)
    record['exclusion'] = 'warmup' if 'warm' in label else None
    if process.returncode:
        record['exclusion'] = 'failure; inspect retained ledger'
    if any(row['processes'] for row in observations):
        record['exclusion'] = 'competing job during measurement'
    save()
    print(json.dumps({k: record[k] for k in ('label', 'exit', 'elapsed_seconds', 'exclusion', 'ledger')}), flush=True)
    sys.exit(process.returncode or (75 if record['exclusion'] == 'competing job during measurement' else 0))
