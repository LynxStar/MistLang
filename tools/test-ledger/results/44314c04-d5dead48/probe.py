#!/usr/bin/env python3
"""Apply/restore a caller-only observation patch; run serialized ledger controls."""
import argparse
import fcntl
import gzip
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import threading
import time
sys.dont_write_bytecode = True

BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
HELPER = 'Test/Mist.Tests/Helpers/StandardModelProbe.cs'
PROJECT = 'Test/Mist.Tests/Mist.Tests.csproj'


def digest(path):
    data = path.read_bytes()
    return dict(path=str(path.relative_to(REPO)), bytes=len(data), sha256=hashlib.sha256(data).hexdigest())


def save(path, value):
    path.write_bytes(gzip.compress(json.dumps(value, sort_keys=True, separators=(',', ':')).encode(), mtime=0))


def patch(scratch):
    scratch.mkdir(parents=True, exist_ok=True)
    changes = []
    for relative in (HELPER, PROJECT):
        path = REPO / relative
        original = path.read_bytes()
        backup = scratch / 'backup' / relative
        backup.parent.mkdir(parents=True, exist_ok=True)
        with backup.open('xb') as stream:
            stream.write(original)
        text = original.decode('utf-8-sig')
        if relative == HELPER:
            text = text.replace('        var source = $$', '        var callerProbe = MistCallerProbe.Begin(statements, extraTypes, ambient);\n        var source = $$', 1)
            text = text.replace('        var stdlibUnits = StdlibTestHelper.LoadStdlib();', '        var stdlibUnits = StdlibTestHelper.LoadStdlib();\n        MistCallerProbe.Units(callerProbe, stdlibUnits.Select(unit => (object?)unit.Ast));')
            text = text.replace('        var model = ProgramModelBuilder.Build(', '        var callerAmbient = new StandardInteropAmbient(ambient);\n        var model = ProgramModelBuilder.Build(')
            text = text.replace('            new StandardInteropAmbient(ambient));', '            callerAmbient);')
            text = text.replace('        return Assert.IsType<ProgramModelClass>(model);', '        MistCallerProbe.End(callerProbe, Assert.IsType<ProgramModelClass>(model), callerAmbient, diagnostics);\n        return Assert.IsType<ProgramModelClass>(model);')
        else:
            template = os.path.relpath(BUNDLE / 'CallerProbe.cs', path.parent)
            text = text.replace('</Project>', f'<ItemGroup><Compile Include="{template}" /></ItemGroup></Project>')
        path.write_bytes((b'\xef\xbb\xbf' if original.startswith(b'\xef\xbb\xbf') else b'') + text.encode())
        changes.append(dict(path=relative, original_sha256=hashlib.sha256(original).hexdigest(), patched=digest(path)))
    (scratch / 'patch.json').write_text(json.dumps(changes, indent=2))
    (scratch / 'patch.diff').write_bytes(subprocess.check_output(['git', 'diff', '--', HELPER, PROJECT], cwd=REPO))


def restore(scratch):
    for row in json.loads((scratch / 'patch.json').read_text()):
        path = REPO / row['path']
        assert digest(path)['sha256'] == row['patched']['sha256'], 'Concurrent edit; refuse restore'
        path.write_bytes((scratch / 'backup' / row['path']).read_bytes())
        assert digest(path)['sha256'] == row['original_sha256']


def processes():
    rows = []
    for line in subprocess.check_output(['ps', '-axo', 'pid=,ppid=,comm='], text=True).splitlines():
        parts = line.strip().split(None, 2)
        if len(parts) == 3:
            pid, parent, command = parts
            rows.append((int(pid), int(parent), Path(command).name))
    return rows


def outsiders():
    rows = processes()
    owned = {os.getpid()}
    while True:
        added = {pid for pid, parent, _ in rows if parent in owned}
        if added <= owned:
            break
        owned |= added
    return [dict(pid=pid, parent=parent, executable=name) for pid, parent, name in rows
            if pid not in owned and name in ('dotnet', 'testhost', 'MSBuild')]


def run(scratch, label, instrument):
    env = os.environ.copy()
    env.update(PATH='/Users/lynxstar/.dotnet:' + env['PATH'], DOTNET_USE_POLLING_FILE_WATCHER='1',
               MSBUILDDISABLENODEREUSE='1', LEDGER_NO_BUILD='1')
    if instrument:
        env.update(MIST_CALLER_PROBE=str(scratch / label / 'events'), MIST_CALLER_REPO=str(REPO))
    else:
        env.pop('MIST_CALLER_PROBE', None)
    attempt_dir = scratch / label
    attempt_dir.mkdir(parents=True, exist_ok=False)
    command = ['tools/test-ledger/run.sh', 'Test/Mist.Tests', '--filter', (BUNDLE / 'filter.txt').read_text().strip()]
    with open('/tmp/mist-performance-runner.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        before = outsiders()
        if before:
            (attempt_dir / 'deferred.json').write_text(json.dumps(before, indent=2))
            raise SystemExit('Runner busy: deferred before ledger; no other process terminated')
        build = subprocess.run(['dotnet', 'build', 'Mist.slnx'], cwd=REPO, env=env, capture_output=True, text=True)
        (attempt_dir / 'preparation.log').write_text(build.stdout + build.stderr)
        assert build.returncode == 0 and '0 Warning(s)' in build.stdout, build.stdout + build.stderr
        binaries = [digest(REPO / path) for path in (
            'Test/Mist.Tests/bin/Debug/net10.0/Mist.Tests.dll',
            'Test/Mist.Tests/bin/Debug/net10.0/Mist.Tests.pdb',
            'Source/Mist/bin/Debug/net10.0/Mist.Core.dll',
            'Source/Storm.SourceGenerator/bin/Debug/netstandard2.0/Storm.SourceGenerator.dll')]
        samples = []
        stop = threading.Event()
        def monitor():
            while not stop.wait(0.5):
                samples.append(dict(offset=time.perf_counter() - start, outsiders=outsiders()))
        start = time.perf_counter()
        watcher = threading.Thread(target=monitor)
        watcher.start()
        try:
            result = subprocess.run(command, cwd=REPO, env=env)
        finally:
            elapsed = time.perf_counter() - start
            stop.set()
            watcher.join()
        ledger = (REPO / 'TestResults/ledger/latest').resolve()
        record = dict(schema=1, label=label, instrument=instrument, command=command, preparation=['dotnet', 'build', 'Mist.slnx'],
                      source=subprocess.check_output(['git', 'rev-parse', 'HEAD'], text=True).strip(), binaries=binaries,
                      elapsed_seconds=elapsed, exit=result.returncode, ledger=str(ledger.relative_to(REPO)),
                      lock='/tmp/mist-performance-runner.lock', before=before, after=outsiders(), samples=samples,
                      compiler_services=[dict(pid=pid, parent=parent, executable=name) for pid, parent, name in processes() if name == 'VBCSCompiler'],
                      environment={key: env.get(key) for key in ('DOTNET_USE_POLLING_FILE_WATCHER', 'MSBUILDDISABLENODEREUSE',
                          'DOTNET_GCServer', 'DOTNET_TieredCompilation')},
                      preparation_output=build.stdout + build.stderr)
        (attempt_dir / 'attempt.json').write_text(json.dumps(record, indent=2))
        raise SystemExit(result.returncode)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['apply', 'restore', 'run'])
    parser.add_argument('--scratch', type=Path, default=REPO / 'TestResults/caller2496')
    parser.add_argument('--label', default='attribution')
    parser.add_argument('--instrument', action='store_true')
    args = parser.parse_args()
    {'apply': lambda: patch(args.scratch), 'restore': lambda: restore(args.scratch),
     'run': lambda: run(args.scratch, args.label, args.instrument)}[args.mode]()
