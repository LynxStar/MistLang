#!/usr/bin/env python3
"""Serialize count-ledger/owner probes, preparation and overhead observations on this runner."""
import argparse
import fcntl
import hashlib
import json
import os
import platform
from pathlib import Path
import subprocess
import threading
import time

BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
IDLE_SERVICES = {}
DOTNET = '/Users/lynxstar/.dotnet/dotnet'

def digest(path):
    data = path.read_bytes()
    return dict(path=str(path.relative_to(REPO)) if path.is_relative_to(REPO) else str(path), bytes=len(data), sha256=hashlib.sha256(data).hexdigest())

def processes():
    rows = []
    for line in subprocess.check_output(['ps', '-axo', 'pid=,ppid=,comm='], text=True).splitlines():
        parts = line.strip().split(None, 2)
        if len(parts) == 3:
            rows.append((int(parts[0]), int(parts[1]), Path(parts[2]).name))
    return rows

def service_snapshot():
    rows = []
    for line in subprocess.check_output(['ps', '-axo', 'pid=,ppid=,time=,command='], text=True).splitlines():
        parts = line.strip().split(None, 3)
        if len(parts) == 4:
            pid, parent, cpu, command = parts
            rows.append(dict(pid=int(pid), parent=int(parent), cpu=cpu,
                msbuild_node='/nodemode:' in command and '/nodeReuse:true' in command))
    children = {row['parent'] for row in rows}
    return {row['pid']: row for row in rows if row['msbuild_node'] and row['parent'] == 1 and row['pid'] not in children}

def outsiders():
    rows = processes()
    owned = {os.getpid()}
    while True:
        expanded = owned | {pid for pid, parent, _ in rows if parent in owned}
        if expanded == owned:
            break
        owned = expanded
    services = service_snapshot() if IDLE_SERVICES else {}
    return [dict(pid=pid, parent=parent, executable=name) for pid, parent, name in rows
            if pid not in owned and name in ('dotnet', 'testhost', 'MSBuild')
            and not (pid in IDLE_SERVICES and pid in services and services[pid]['cpu'] == IDLE_SERVICES[pid]['cpu'])]

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['ledger', 'owner', 'checks'])
    parser.add_argument('scratch', type=Path)
    parser.add_argument('--instrument', action='store_true')
    parser.add_argument('--filter-file', default='filter.txt')
    parser.add_argument('--project', default='Test/Mist.Tests')
    parser.add_argument('--prepared-by', type=Path)
    parser.add_argument('--wait-idle', action='store_true')
    args = parser.parse_args()
    scratch = args.scratch.resolve()
    scratch.mkdir(parents=True, exist_ok=False)
    env = dict(os.environ, PATH='/Users/lynxstar/.dotnet:' + os.environ['PATH'],
        DOTNET_USE_POLLING_FILE_WATCHER='1', MSBUILDDISABLENODEREUSE='1', LEDGER_NO_BUILD='1')
    env.pop('MIST_METADATA_AUDIT', None)
    if args.instrument or args.mode == 'owner':
        env['MIST_METADATA_AUDIT'] = str(scratch / 'events')
    if args.mode == 'owner':
        env['DOTNET_TieredCompilation'] = '0'
    record = dict(schema='metadata-attempt-v1', source=subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=REPO, text=True).strip(),
        mode=args.mode, label=scratch.name, instrument=args.instrument, lock='/tmp/mist-performance-runner.lock',
        startUtc=time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()), preparations=[], samples=[], status='started',
        environment={key: env.get(key) for key in ('DOTNET_USE_POLLING_FILE_WATCHER', 'MSBUILDDISABLENODEREUSE',
            'DOTNET_TieredCompilation', 'DOTNET_GCServer', 'DOTNET_GCHeapHardLimit')})
    def save():
        (scratch / 'attempt.json').write_text(json.dumps(record, indent=2) + '\n')
    with open(record['lock'], 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        def wait_idle(stage):
            while True:
                first = service_snapshot()
                time.sleep(1)
                second = service_snapshot()
                IDLE_SERVICES.clear()
                IDLE_SERVICES.update({pid: row for pid,row in second.items() if pid in first and first[pid]['cpu'] == row['cpu']})
                check = dict(stage=stage, utc=time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()), first=list(first.values()), second=list(second.values()), excluded=list(IDLE_SERVICES.values()))
                record.setdefault('serviceChecks', []).append(check)
                record[stage] = outsiders()
                if not record[stage]:
                    return True
                record.setdefault('idleWaits', []).append(dict(stage=stage, utc=check['utc'], outside=record[stage]))
                record['status'] = 'waiting-for-idle'
                save()
                if not args.wait_idle:
                    return False
                time.sleep(10)
        if not wait_idle('before'):
            record['status'] = 'busy-deferred'
            save()
            print('Runner busy; retained', scratch)
            return 75
        commands = [[DOTNET, 'build', 'Mist.slnx']]
        if args.prepared_by:
            assert args.mode in ('ledger','owner'), 'Only count ledgers or owner probe solution preparation may be reused'
            prior = json.loads(args.prepared_by.read_text())
            assert prior['source'] == record['source']
            assert prior['sourceState'] == subprocess.check_output(['git','diff','--','Source','Test'],cwd=REPO,text=True)
            assert prior['preparations'] and all(p['exit']==0 and p['zero_warnings'] for p in prior['preparations'])
            for item in prior['binaries']:
                assert digest(REPO/item['path']) == item
            observer = next(item for item in prior['harnessSources'] if item['path'].endswith('/PhaseObserver.cs'))
            assert digest(REPO/observer['path']) == observer
            record['reusedPreparation'] = dict(attempt=digest(args.prepared_by.resolve()), source=prior['source'], binaries=prior['binaries'], observer=observer)
            record['preparations'] = [item for item in prior['preparations'] if 'Mist.slnx' in item['command']]
            commands = []
        if args.mode == 'owner':
            commands.append([DOTNET, 'build', str((BUNDLE / 'probe/OwnerProbe.csproj').relative_to(REPO))])
        for index, command in enumerate(commands):
            result = subprocess.run(command, cwd=REPO, env=env, text=True, capture_output=True)
            path = scratch / f'preparation-{index}.log'
            path.write_text(result.stdout + result.stderr)
            zero_warnings = '0 Warning(s)' in result.stdout
            record['preparations'].append(dict(command=command, exit=result.returncode, zero_warnings=zero_warnings, raw=digest(path)))
            if result.returncode or not zero_warnings:
                record.update(status='preparation-failed', failure=result.stdout + result.stderr)
                save()
                print(record['failure'])
                return 1
        record['sdkVersion'] = subprocess.check_output([DOTNET, '--version'], cwd=REPO, env=env, text=True).strip()
        record['platform'] = dict(system=platform.system(), release=platform.release(), machine=platform.machine(), cpus=os.cpu_count())
        record['harnessSources'] = [digest(path) for path in [BUNDLE/'capture.py', BUNDLE/'PhaseObserver.cs', *sorted((BUNDLE/'probe').glob('*.cs')), *sorted((BUNDLE/'probe').glob('*.csproj'))]]
        record['binaries'] = [digest(REPO / name) for name in ('Source/Mist/bin/Debug/net10.0/Mist.Core.dll',
            'Test/Mist.Tests/bin/Debug/net10.0/Mist.Tests.dll', 'Test/Mist.Tests.InteropFixtures/bin/Debug/net10.0/Mist.Tests.InteropFixtures.dll',
            'Source/Storm.SourceGenerator/bin/Debug/netstandard2.0/Storm.SourceGenerator.dll',
            'Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll', 'Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/Mist.Core.dll',
            'Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.runtimeconfig.json', 'Test/Mist.CLI.Tests/bin/Debug/net10.0/Mist.CLI.Tests.dll')]
        if args.mode == 'owner':
            record['binaries'].append(digest(BUNDLE / 'probe/bin/Debug/net10.0/Mist.Tests.dll'))
        record['sourceState'] = subprocess.check_output(['git', 'diff', '--', 'Source', 'Test'], cwd=REPO, text=True)
        if not wait_idle('beforeProbe'):
            record['status'] = 'busy-deferred-after-build'
            save()
            return 75
        if args.mode == 'ledger':
            command = ['tools/test-ledger/run.sh', args.project, '--filter', (BUNDLE / args.filter_file).read_text().strip()]
        elif args.mode == 'owner':
            command = [DOTNET, str(BUNDLE / 'probe/bin/Debug/net10.0/Mist.Tests.dll'), str(scratch / 'probe.json')]
        else:
            command = [DOTNET, 'format', 'Mist.slnx', '--verify-no-changes']
        record['command'] = command
        stop = threading.Event()
        start = time.perf_counter()
        def monitor():
            while not stop.wait(0.1):
                record['samples'].append(dict(offset=time.perf_counter() - start, outsiders=outsiders(), services=list(service_snapshot().values())))
        watcher = threading.Thread(target=monitor)
        watcher.start()
        try:
            if args.mode == 'ledger':
                result = subprocess.run(command, cwd=REPO, env=env)
            else:
                result = subprocess.run(command, cwd=REPO, env=env, capture_output=True, text=True)
                (scratch / 'probe.log').write_text(result.stdout + result.stderr)
                record['transcript'] = result.stdout + result.stderr
                record['transcriptRaw'] = digest(scratch / 'probe.log')
                print(record['transcript'])
        finally:
            stop.set()
            watcher.join()
        record.update(exit=result.returncode, elapsed_seconds=time.perf_counter() - start, after=outsiders(),
            status='finished' if result.returncode == 0 else 'probe-failed', finishUtc=time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()))
        if args.mode == 'ledger':
            record['ledger'] = str((REPO / 'TestResults/ledger/latest').resolve().relative_to(REPO))
            print('Read summary/failures at', record['ledger'])
        if (scratch / 'probe.json').exists():
            record['raw'] = digest(scratch / 'probe.json')
        save()
        return result.returncode

if __name__ == '__main__':
    raise SystemExit(main())
