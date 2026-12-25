#!/usr/bin/env python3
"""Serialize identity-only probes and retain allowlisted process non-overlap observations."""
import fcntl
import json
import os
from pathlib import Path
import subprocess
import sys
import time

output = Path(sys.argv[1])
command = sys.argv[2:]
lock_path = Path('/tmp/mist-performance-runner.lock')

def processes():
    rows = []
    for line in subprocess.check_output(['ps', '-axo', 'pid=,ppid=,comm='], text=True).splitlines():
        parts = line.strip().split(None, 2)
        if len(parts) == 3:
            rows.append((int(parts[0]), int(parts[1]), parts[2]))
    return rows

def foreign(rows):
    owned = {os.getpid()}
    while True:
        expanded = owned | {pid for pid, parent, _ in rows if parent in owned}
        if expanded == owned:
            break
        owned = expanded
    return [{'pid': pid, 'executable': comm} for pid, _, comm in rows
            if pid not in owned and Path(comm).name in ('dotnet', 'testhost', 'MSBuild')]

with lock_path.open('a') as lock:
    fcntl.flock(lock, fcntl.LOCK_EX)
    before = foreign(processes())
    if before:
        raise SystemExit('Runner busy; defer capture: ' + json.dumps(before))
    env = dict(os.environ, PATH='/Users/lynxstar/.dotnet:' + os.environ['PATH'],
               DOTNET_USE_POLLING_FILE_WATCHER='1', MSBUILDDISABLENODEREUSE='1')
    observed = {}
    start = time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime())
    process = subprocess.Popen(command, env=env)
    while process.poll() is None:
        for row in foreign(processes()):
            observed[row['pid']] = row
        time.sleep(0.2)
    output.write_text(json.dumps({'schema': 1, 'command': command, 'exit': process.returncode,
        'startUtc': start, 'finishUtc': time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()),
        'lock': str(lock_path), 'foreignAtStart': before, 'foreignDuring': list(observed.values()),
        'environment': {k: env[k] for k in ('DOTNET_USE_POLLING_FILE_WATCHER', 'MSBUILDDISABLENODEREUSE')},
        'measurement': 'Identity/count/outcome only; no elapsed, allocation, GC, overhead or saving claim.'}, indent=2) + '\n')
    sys.exit(process.returncode)
