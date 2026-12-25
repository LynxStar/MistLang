#!/usr/bin/env python3
"""Observe only the missing closure-input identities before their owning cases tear down."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
sys.dont_write_bytecode = True
from patch import BUNDLE, REPO, FACTORY, PROJECT, PREFIX, digest, restore


def apply(scratch):
    scratch.mkdir(parents=True, exist_ok=False)
    records = []
    for path in (FACTORY, PROJECT):
        target = REPO / path
        original = target.read_bytes()
        backup = scratch / 'backup' / path
        backup.parent.mkdir(parents=True, exist_ok=True)
        backup.write_bytes(original)
        text = original.decode('utf-8-sig')
        if path == FACTORY:
            old = '        var loaded = LoadAssemblies(assemblyPaths, context, diagnostics, unregisteredAssemblyNames);'
            new = f'''        {PREFIX}.Record("resolver-inputs", new {{ context = {PREFIX}.Id(context), resolver = {PREFIX}.Id(resolver), assemblies = assemblyPaths.Select({PREFIX}.FileInput).ToArray(), resolvable = resolvable.Select({PREFIX}.FileInput).ToArray(), resolverOnly = resolverOnlyDirectories.IsDefault ? null : resolverOnlyDirectories.ToArray(), unregistered = unregisteredAssemblyNames?.ToArray() }});
{old}'''
        else:
            old = '</Project>'
            relative = os.path.relpath(BUNDLE / 'PhaseObserver.cs', target.parent)
            new = f'<ItemGroup><Compile Include="{relative}" /></ItemGroup></Project>'
        assert text.count(old) == 1, (path, old)
        patched = (b'\xef\xbb\xbf' if original.startswith(b'\xef\xbb\xbf') else b'') + text.replace(old, new).encode()
        target.write_bytes(patched)
        records.append(dict(path=path, original_sha256=digest(original), patched_sha256=digest(patched)))
    (scratch / 'patch.json').write_text(json.dumps(records, indent=2))
    (scratch / 'patch.diff').write_bytes(subprocess.check_output(['git', 'diff', '--', FACTORY, PROJECT], cwd=REPO))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['apply', 'restore'])
    parser.add_argument('scratch', type=Path)
    args = parser.parse_args()
    (apply if args.mode == 'apply' else restore)(args.scratch.resolve())
