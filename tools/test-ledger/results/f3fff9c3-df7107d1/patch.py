#!/usr/bin/env python3
"""Install or byte-for-byte restore the bounded count observer, refusing concurrent edits."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess

BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
PROVIDER = 'Source/Mist/Backends/CSharpTranspiler/AmbientProvider/AmbientTypeProviderV2.cs'
FACTORY = 'Source/Mist/Backends/CSharpTranspiler/AmbientProvider/AmbientTypeProviderV2Factory.cs'
HELPER = 'Test/Mist.Tests/Backend/AmbientProviderTestHelper.cs'
PROJECT = 'Source/Mist/Mist.csproj'
PREFIX = 'Mist.MetadataAudit.PhaseObserver'

def digest(data):
    return hashlib.sha256(data).hexdigest()

def apply(scratch):
    scratch.mkdir(parents=True, exist_ok=False)
    records = []
    for path in (PROVIDER, FACTORY, HELPER, PROJECT):
        target = REPO / path
        original = target.read_bytes()
        backup = scratch / 'backup' / path
        backup.parent.mkdir(parents=True, exist_ok=True)
        backup.write_bytes(original)
        text = original.decode('utf-8-sig')
        replacements = []
        if path == PROVIDER:
            replacements = [
                ('        LoadedAssemblies = assemblies;', f'        {PREFIX}.Record("construct", new {{ provider = {PREFIX}.Id(this), context = {PREFIX}.Id(metadataContext), assemblies = assemblies.Select({PREFIX}.AssemblyInput).ToArray() }});\n        LoadedAssemblies = assemblies;'),
                ('        var wellKnownTypes = ResolveWellKnownTypes(programModel);', f'        using var observation = {PREFIX}.Begin("build", new {{ provider = {PREFIX}.Id(this), model = {PREFIX}.Id(programModel), interner = {PREFIX}.Id(programModel.TypeInterner) }});\n        var wellKnownTypes = ResolveWellKnownTypes(programModel);'),
                ('        metadataContext?.Dispose();', f'        {PREFIX}.Record("dispose", new {{ provider = {PREFIX}.Id(this), context = {PREFIX}.Id(metadataContext) }});\n        metadataContext?.Dispose();'),
                ('        AmbientTypeAvailability.Prepare(shells, clrTypes, wellKnownTypes, resolver);', f'        using var observation = {PREFIX}.Begin("project", new {{ resolver = {PREFIX}.Id(resolver), shells = shells.Select(pair => new {{ key = pair.Key, identity = {PREFIX}.Id(pair.Value) }}).ToArray(), types = clrTypes.Select(pair => new {{ key = pair.Key, type = pair.Value.FullName, assembly = pair.Value.Assembly.FullName, mvid = pair.Value.Module.ModuleVersionId, token = pair.Value.MetadataToken }}).ToArray(), aliases = wellKnownTypes.Select(pair => new {{ key = pair.Key, identity = {PREFIX}.Id(pair.Value) }}).ToArray() }});\n        AmbientTypeAvailability.Prepare(shells, clrTypes, wellKnownTypes, resolver);')]
        elif path == FACTORY:
            replacements = [
                ('        var assemblyPaths = ResolveSdkAndAdditionalPaths', f'        {PREFIX}.Record("factory-create", new {{ targetFramework, additional = additionalAssemblyPaths.IsDefault ? null : additionalAssemblyPaths.ToArray(), resolverOnly = resolverOnlyDirectories.IsDefault ? null : resolverOnlyDirectories.ToArray(), unregistered = unregisteredAssemblyNames?.ToArray() }});\n        var assemblyPaths = ResolveSdkAndAdditionalPaths'),
                ('        var resolver = new PathAssemblyResolver(resolvable);', f'        {PREFIX}.Record("create-over", new {{ assemblies = assemblyPaths.Select({PREFIX}.FileInput).ToArray(), resolvable = resolvable.Select({PREFIX}.FileInput).ToArray(), resolverOnly = resolverOnlyDirectories.IsDefault ? null : resolverOnlyDirectories.ToArray(), unregistered = unregisteredAssemblyNames?.ToArray() }});\n        var resolver = new PathAssemblyResolver(resolvable);'),
                ('        var loaded = ImmutableArray.CreateBuilder<LoadedAssemblyInfo>();', f'        {PREFIX}.Record("load", new {{ context = {PREFIX}.Id(context), paths = assemblyPaths.Select({PREFIX}.FileInput).ToArray(), unregistered = unregisteredAssemblyNames?.ToArray() }});\n        var loaded = ImmutableArray.CreateBuilder<LoadedAssemblyInfo>();')]
        elif path == HELPER:
            replacements = [('        return new MetadataLoadContext(new PathAssemblyResolver(resolvable));', f'        var paths = resolvable.ToArray();\n        {PREFIX}.Record("runtime-resolver", new {{ paths, files = paths.Select({PREFIX}.FileInput).ToArray() }});\n        return new MetadataLoadContext(new PathAssemblyResolver(paths));')]
        else:
            relative = __import__('os').path.relpath(BUNDLE / 'PhaseObserver.cs', target.parent)
            replacements = [('</Project>', f'<ItemGroup><Compile Include="{relative}" /></ItemGroup></Project>')]
        for old, new in replacements:
            assert text.count(old) == 1, (path, old)
            text = text.replace(old, new)
        patched = (b'\xef\xbb\xbf' if original.startswith(b'\xef\xbb\xbf') else b'') + text.encode()
        target.write_bytes(patched)
        records.append(dict(path=path, original_sha256=digest(original), patched_sha256=digest(patched)))
    (scratch / 'patch.json').write_text(json.dumps(records, indent=2))
    (scratch / 'patch.diff').write_bytes(subprocess.check_output(['git', 'diff', '--', PROVIDER, FACTORY, HELPER, PROJECT], cwd=REPO))

def restore(scratch):
    for row in json.loads((scratch / 'patch.json').read_text()):
        target = REPO / row['path']
        assert digest(target.read_bytes()) == row['patched_sha256'], 'Concurrent edit: refuse restoration'
        data = (scratch / 'backup' / row['path']).read_bytes()
        assert digest(data) == row['original_sha256']
        target.write_bytes(data)

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['apply', 'restore'])
    parser.add_argument('scratch', type=Path)
    args = parser.parse_args()
    (apply if args.mode == 'apply' else restore)(args.scratch.resolve())
