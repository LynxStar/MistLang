#!/usr/bin/env python3
"""Serialize owner-thread allocation probes; preserve every busy or contaminated attempt."""
import fcntl
import json
import os
from pathlib import Path
import subprocess
import sys
import time

def processes():
    rows = []
    for line in subprocess.check_output(['ps', '-axo', 'pid=,ppid=,comm='], text=True).splitlines():
        parts = line.strip().split(None, 2)
        if len(parts) == 3:
            rows.append((int(parts[0]), int(parts[1]), parts[2]))
    owned = {os.getpid()}
    while True:
        expanded = owned | {pid for pid, parent, _ in rows if parent in owned}
        if expanded == owned:
            break
        owned = expanded
    return [{'pid': pid, 'executable': Path(comm).name} for pid, _, comm in rows
            if pid not in owned and Path(comm).name in ('dotnet', 'testhost', 'MSBuild')]

output = Path(sys.argv[1])
history = json.loads(output.read_text()) if output.exists() else []
with Path('/tmp/mist-performance-runner.lock').open('a') as lock:
    fcntl.flock(lock, fcntl.LOCK_EX)
    row = {'command': sys.argv[2:], 'utc': time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()),
           'before': processes(), 'during': [], 'lock': str(lock.name)}
    if row['before']:
        row['status'] = 'busy-deferred'
        history.append(row)
        output.write_text(json.dumps(history, indent=2) + '\n')
        print('Runner busy; deferral retained. No process terminated.')
        sys.exit(75)
    env = dict(os.environ, PATH='/Users/lynxstar/.dotnet:' + os.environ['PATH'],
        DOTNET_USE_POLLING_FILE_WATCHER='1', MSBUILDDISABLENODEREUSE='1')
    row['environment'] = {key: env[key] for key in ('DOTNET_USE_POLLING_FILE_WATCHER', 'MSBUILDDISABLENODEREUSE')}
    process = subprocess.Popen(sys.argv[2:], env=env)
    foreign = {}
    while process.poll() is None:
        for item in processes():
            foreign[item['pid']] = item
        time.sleep(0.2)
    row.update(exit=process.returncode, during=list(foreign.values()),
               status='contaminated' if foreign else 'finished',
               finishUtc=time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()))
    history.append(row)
    output.write_text(json.dumps(history, indent=2) + '\n')
    sys.exit(process.returncode)
