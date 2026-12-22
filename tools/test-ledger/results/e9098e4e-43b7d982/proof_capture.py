#!/usr/bin/env python3
"""Serialize the bounded declaration/refusal preservation probe; no speed inference."""
import datetime
import fcntl
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import threading
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
os.chdir(REPO)
IDLE_SERVICES = {}
record = dict(schema=1, label=sys.argv[1], utc=datetime.datetime.now(datetime.timezone.utc).isoformat(), busy=[])
scratch = REPO / 'TestResults/MIST-2527' / record['label']
scratch.mkdir(parents=True, exist_ok=False)
record_path = scratch / 'attempt.json'
source = (BUNDLE / 'capture.py').read_text()
exec(compile(source[source.index('def now():'):source.index('record = dict(schema=1')], str(BUNDLE / 'capture.py'), 'exec'))
env = dict(os.environ, PATH='/Users/lynxstar/.dotnet:' + os.environ['PATH'], DOTNET_USE_POLLING_FILE_WATCHER='1', MSBUILDDISABLENODEREUSE='1')
with open('/tmp/mist-performance-runner.lock', 'a') as lock:
    fcntl.flock(lock, fcntl.LOCK_EX)
    while True:
        qualify_services('before')
        outside = processes()
        if not outside:
            break
        record['busy'].append(dict(utc=now(), processes=outside))
        save()
        time.sleep(10)
    project = BUNDLE / 'probe/Probe.csproj'
    record['commands'] = []
    for index, cmd in enumerate([['dotnet', 'build', 'Mist.slnx'], ['dotnet', 'build', str(project)]]):
        result = subprocess.run(cmd, env=env, capture_output=True, text=True)
        output = result.stdout + result.stderr
        path = scratch / f'build-{index}.log'
        path.write_text(output)
        record['commands'].append(dict(command=cmd, exit=result.returncode, zero_warnings='0 Warning(s)' in output, output=output))
        print(output[-2500:], flush=True)
        if result.returncode or '0 Warning(s)' not in output:
            record.update(exit=1, exclusion='probe preparation failed')
            save()
            sys.exit(1)
    record['source'] = subprocess.check_output(['git', 'rev-parse', 'HEAD'], text=True).strip()
    record['source_diff'] = subprocess.check_output(['git', 'diff', 'HEAD', '--', 'Source', 'Test'], text=True)
    record['environment'] = {k: env.get(k) for k in ('DOTNET_USE_POLLING_FILE_WATCHER', 'MSBUILDDISABLENODEREUSE', 'DOTNET_TieredCompilation', 'DOTNET_GCServer')}
    record['binaries'] = {str(p.relative_to(REPO)): sha(p) for p in sorted((BUNDLE / 'probe/bin/Debug/net10.0').glob('*')) if p.suffix in ('.dll', '.json')}
    paths = [BUNDLE / 'probe/Program.cs', BUNDLE / 'probe/StandardModelProbe.cs', BUNDLE / 'probe/Probe.csproj', REPO / 'Test/Mist.Tests/Helpers/StdlibTestHelper.cs', REPO / 'Test/Mist.Tests/Helpers/StandardInteropAmbient.cs', REPO / 'Test/Mist.Tests/ProgramAnalysis/IntrinsicIndexDecisionTests.cs', *sorted((REPO / 'Source/Standard').rglob('*.mist'))]
    record['inputs'] = {str(p.relative_to(REPO)): sha(p) for p in paths}
    record['limitation'] = 'Count/equivalence or bounded owner diagnostic only; no whole-suite elapsed inference'
    raw = scratch / 'proof.json'
    cmd = ['dotnet', str(BUNDLE / 'probe/bin/Debug/net10.0/Mist.Tests.dll'), str(raw)] + (['owner'] if len(sys.argv) > 2 and sys.argv[2] == 'owner' else [])
    qualify_services('before-probe')
    record['before_probe'] = processes()
    assert not record['before_probe'], 'Outside job before diagnostic; retain and retry'
    record['outside_samples'] = []
    stop = threading.Event()
    def monitor():
        while not stop.wait(0.1):
            outside = processes()
            if outside:
                record['outside_samples'].append(dict(utc=now(), processes=outside))
    watcher = threading.Thread(target=monitor)
    watcher.start()
    try:
        result = subprocess.run(cmd, env=env, capture_output=True, text=True)
    finally:
        stop.set()
        watcher.join()
    if record['outside_samples']:
        record['exclusion'] = 'Outside activity during diagnostic; no measurement inference'
    record.update(command=cmd, exit=result.returncode, transcript=result.stdout + result.stderr)
    print(record['transcript'], flush=True)
    if raw.exists():
        record['proof'] = dict(path=str(raw.relative_to(REPO)), bytes=raw.stat().st_size, sha256=sha(raw))
    save()
    sys.exit(result.returncode)
