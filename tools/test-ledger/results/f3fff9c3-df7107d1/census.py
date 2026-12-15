#!/usr/bin/env python3
"""Inventory every current metadata owner and its complete source/case declarations."""
import gzip
import hashlib
import json
from pathlib import Path
import re
import subprocess

BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
PATTERN = re.compile(r'AmbientTypeProviderV2|AmbientTypeProviderV2Factory|ProviderOver|RuntimeResolvingContext|ConstraintProjectionTestContext|StandardIntrinsicFixture|MetadataLoadContext|CompilerDriver|TypeInspector\.Inspect|\.ProjectTypes\(')

def packed(value):
    return gzip.compress(json.dumps(value, sort_keys=True, separators=(',', ':')).encode(), mtime=0)

def collect(root):
    files = subprocess.check_output(['git', 'ls-files', 'Source/Mist', 'Source/Mist.CLI', 'Test', 'tools/SnippetEmitter'], cwd=root, text=True).splitlines()
    source = []
    sites = []
    owners = []
    for name in files:
        if not name.endswith('.cs'):
            continue
        data = (root / name).read_bytes()
        text = data.decode('utf-8-sig')
        if not PATTERN.search(text) and not name.startswith('Source/Mist/Backends/CSharpTranspiler/AmbientProvider/') and name not in ('Source/Mist/Driver/LoadedAssemblyInfo.cs', 'Source/Mist/Driver/SdkDiscovery.cs', 'Test/Mist.CLI.Tests/RepeatedCliInvocationTests.cs', 'Test/Mist.Tests/Integration/SamplesCompileAndMatchBaselineTest.cs', 'Source/Mist/ProgramModel/Construction/ProgramModelBuilder.cs'):
            continue
        source.append(dict(path=name, sha256=hashlib.sha256(data).hexdigest(), bytes=len(data)))
        for index, line in enumerate(text.splitlines(), 1):
            if PATTERN.search(line):
                sites.append(dict(path=name, line=index, text=line.strip()))
        if name.startswith('Test/'):
            owners.append(dict(path=name, namespace=(re.search(r'namespace ([\w.]+)', text) or [None, ''])[1],
                classes=re.findall(r'\bclass\s+(\w+)', text),
                fixtures=re.findall(r'IClassFixture<([^>]+)>', text),
                methods=re.findall(r'public\s+(?:async\s+)?(?:void|Task|Property)\s+(\w+)\s*\(', text),
                traits=re.findall(r'\[Trait\("Tier", "(\d)"\)\]', text),
                fact_attributes=len(re.findall(r'\[(?:Fact|Theory|Property)(?:\(|\])', text)),
                inline_data=re.findall(r'\[InlineData\((.*)\)\]', text),
                property_attributes=re.findall(r'\[Property(?:\((.*?)\))?\]', text),
                pipelineInjection=('injected' if 'ambientTypes:' in text else 'default-or-not-constructed') if 'CompilerDriver' in text else None))
    return dict(schema='metadata-census-v1', source=source, sites=sites, owners=owners)

def main():
    data = collect(REPO)
    (BUNDLE / 'census.json.gz').write_bytes(packed(data))
    classes = set()
    for row in data['owners']:
        path = row['path']
        text = (REPO / path).read_text(encoding='utf-8-sig')
        if ('IClassFixture<AmbientTypeProviderV2' in text or
            any(token in text for token in ('new ConstraintProjectionTestContext', 'new AmbientTypeProviderV2(',
                'AmbientTypeProviderV2Factory.LoadAssemblies(', 'AmbientTypeProviderV2Factory.CreateOver(',
                'AmbientProviderTestHelper.ProviderOver('))):
            classes.add(row['namespace'] + '.' + row['classes'][0])
    classes.discard('Mist.Tests.Backend.AmbientTypeProviderV2InteropFixture')
    classes.discard('Mist.Tests.Backend.AmbientProviderTestHelper')
    classes.add('Mist.Tests.Backend.IntrinsicSupplyTests')
    classes.add('Mist.Tests.Backend.TypeInspectorTests')
    (BUNDLE / 'filter.txt').write_text('|'.join('FullyQualifiedName~' + c for c in sorted(classes)) + '\n')
    print(json.dumps(dict(files=len(data['source']), sites=len(data['sites']), classes=len(classes), selected=sorted(classes)), indent=2))

if __name__ == '__main__':
    main()
