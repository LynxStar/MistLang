#!/usr/bin/env python3
"""Run one bounded survey capture with the campaign's lock and idle prechecks."""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import subprocess
import threading
import time

BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
PROJECT = BUNDLE / 'probe/SurveyProbe.csproj'

def digest(path):
    data = path.read_bytes()
    return dict(path=str(path.relative_to(REPO)), bytes=len(data), sha256=hashlib.sha256(data).hexdigest())

def processes():
    rows = []
    for line in subprocess.check_output(['ps', '-axo', 'pid=,ppid=,comm='], text=True).splitlines():
        parts = line.strip().split(None, 2)
        if len(parts) == 3:
            rows.append((int(parts[0]), int(parts[1]), Path(parts[2]).name))
    return rows

def outsiders():
    rows = processes()
    owned = {os.getpid()}
    while True:
        expanded = owned | {pid for pid, parent, _ in rows if parent in owned}
        if expanded == owned:
            break
        owned = expanded
    return [dict(pid=pid, parent=parent, executable=name) for pid, parent, name in rows
            if pid not in owned and name in ('dotnet', 'testhost', 'MSBuild')]

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('scratch', type=Path)
    args = parser.parse_args()
    scratch = args.scratch.resolve()
    scratch.mkdir(parents=True, exist_ok=False)
    env = dict(os.environ, PATH='/Users/lynxstar/.dotnet:' + os.environ['PATH'],
               DOTNET_USE_POLLING_FILE_WATCHER='1', MSBUILDDISABLENODEREUSE='1', DOTNET_TieredCompilation='0')
    record = dict(schema=1, source=subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=REPO, text=True).strip(),
                  label=scratch.name, lock='/tmp/mist-performance-runner.lock',
                  startUtc=time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()),
                  environment={key: env.get(key) for key in ('DOTNET_USE_POLLING_FILE_WATCHER', 'MSBUILDDISABLENODEREUSE',
                      'DOTNET_TieredCompilation', 'DOTNET_GCServer', 'DOTNET_GCHeapHardLimit')},
                  preparations=[], samples=[], status='started')
    def save():
        (scratch / 'attempt.json').write_text(json.dumps(record, indent=2) + '\n')
    with open(record['lock'], 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        record['before'] = outsiders()
        if record['before']:
            record['status'] = 'busy-deferred'
            save()
            print('Runner busy; deferred capture retained at', scratch)
            return 75
        for index, command in enumerate((['dotnet', 'build', 'Mist.slnx'], ['dotnet', 'build', str(PROJECT.relative_to(REPO))])):
            result = subprocess.run(command, cwd=REPO, env=env, text=True, capture_output=True)
            path = scratch / f'preparation-{index}.log'
            path.write_text(result.stdout + result.stderr)
            zero_warnings = '0 Warning(s)' in result.stdout
            record['preparations'].append(dict(command=command, exit=result.returncode, zero_warnings=zero_warnings, raw=digest(path)))
            if result.returncode or not zero_warnings:
                record['status'] = 'preparation-failed'
                record['failure'] = result.stdout + result.stderr
                save()
                print(record['failure'])
                return 1
        record['binaries'] = [digest(path) for path in (PROJECT.parent / 'bin/Debug/net10.0/Mist.Tests.dll',
            REPO / 'Source/Mist/bin/Debug/net10.0/Mist.Core.dll',
            REPO / 'Source/Storm.SourceGenerator/bin/Debug/netstandard2.0/Storm.SourceGenerator.dll')]
        record['probeSources'] = [digest(path) for path in sorted(PROJECT.parent.glob('*')) if path.is_file()]
        record['beforeProbe'] = outsiders()
        if record['beforeProbe']:
            record['status'] = 'busy-deferred-after-build'
            save()
            return 75
        command = ['dotnet', str(PROJECT.parent / 'bin/Debug/net10.0/Mist.Tests.dll'), str(scratch / 'probe.json')]
        record['command'] = [str(Path(c).relative_to(REPO)) if c.startswith(str(REPO) + '/') else c for c in command]
        stop = threading.Event()
        start = time.perf_counter()
        def monitor():
            while not stop.wait(0.1):
                record['samples'].append(dict(offset=time.perf_counter() - start, outsiders=outsiders()))
        watcher = threading.Thread(target=monitor)
        watcher.start()
        try:
            result = subprocess.run(command, cwd=REPO, env=env)
        finally:
            stop.set()
            watcher.join()
        record.update(exit=result.returncode, elapsed_seconds=time.perf_counter() - start, after=outsiders(),
                      status='finished' if result.returncode == 0 else 'probe-failed',
                      finishUtc=time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()))
        if (scratch / 'probe.json').exists():
            record['raw'] = digest(scratch / 'probe.json')
        save()
        return result.returncode

if __name__ == '__main__':
    raise SystemExit(main())
