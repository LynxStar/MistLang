#!/usr/bin/env python3
"""Index source/caller/assertion contracts and exact historical population deltas."""
import gzip, hashlib, json, re, subprocess, sys
from pathlib import Path
BUNDLE=Path(__file__).resolve().parent;REPO=BUNDLE.parents[3]
SOURCE='f3fff9c39da10980a1a0c39a5585fe5f8cd72afb'
BASE='2f66b1d1e3f758cd45e3281fde05699789ef8840'
def git(*args):return subprocess.check_output(['git',*args],cwd=REPO)
def save(path,value):path.write_bytes(gzip.compress(json.dumps(value,sort_keys=True,separators=(',',':')).encode(),mtime=0))
def index():
    files=[];selected=[];related=[]
    for path in git('ls-tree','-r','--name-only',SOURCE,'Source','Test').decode().splitlines():
        if not path.endswith(('.cs','.csproj','.props','.targets','.storm')):continue
        raw=git('show',SOURCE+':'+path);text=raw.decode('utf-8-sig'); sha=hashlib.sha256(raw).hexdigest()
        files.append(dict(path=path,bytes=len(raw),sha256=sha))
        if not path.startswith('Test/'):continue
        is_selected=path.startswith('Test/Mist.Tests/') and ('.Compile(' in text or 'new CSharpEmitterV2' in text) and 'SnippetCompilerEntryPointFallbackTests' not in path
        match=any(s in text for s in ('CSharpCompilation.Create','CSharpSyntaxTree.ParseText','ProcessStartInfo','Process.Start(','new CompilerDriver','CSharpCompilationDriver','CSharpEmitterV2','ScriptedDriver'))
        if not (is_selected or match):continue
        row=dict(path=path,sha256=sha,selected=is_selected,
            declarations=[dict(line=i+1,text=line.strip()) for i,line in enumerate(text.splitlines()) if re.search(r'(?:\[Fact|\[Theory|\[Property|\[InlineData|\[Trait|\[Collection|class |public (?:async )?(?:void|Task)|CompilerDriver|CSharpEmitterV2|CSharpCompilationDriver|CSharpCompilation\.Create|CSharpSyntaxTree\.ParseText|Assert\.|ProcessStartInfo|Process.Start\(|Dispose\(|\.Compile\()',line)],
            assertions=sum('Assert.' in line for line in text.splitlines()),
            ownership=[dict(line=i+1,text=line.strip()) for i,line in enumerate(text.splitlines()) if re.search(r'(?:static readonly|IClassFixture|Lazy<|CompilerDriver|Dispose\(|Directory.Delete|Unload\(|Collection\()',line)],
            historical=[])
        for revision in (BASE,'e96cffad89ff93547eb76c90e9b298da4ede3c16','44314c04628c6b68864c4110b6f78a50319fc22d'):
            result=subprocess.run(['git','show',revision+':'+path],cwd=REPO,capture_output=True)
            row['historical'].append(dict(revision=revision,exists=result.returncode==0,identical=result.returncode==0 and result.stdout==raw))
        (selected if is_selected else related).append(row)
    expected='|'.join('FullyQualifiedName~'+Path(row['path']).stem for row in selected)+'\n'
    assert expected==(BUNDLE/'filter.txt').read_text()
    value=dict(schema=1,source=SOURCE,baseline=BASE,files=files,selected=selected,related=related,
        deltas={rev:git('diff','--name-status',rev,SOURCE,'--','Source','Test').decode().splitlines() for rev in (BASE,'e96cffad89ff93547eb76c90e9b298da4ede3c16')},
        limitations='Syntactic source index; selected closure reviewed manually in CALLERS.md. Lines do not imply dynamic calls. Full method contracts remain reachable at source commit. Source/Storm is a gitlink and separately pinned; direct Roslyn Storm population is reused by accepted evidence, not re-executed.')
    save(BUNDLE/'source-map.json.gz',value);print(json.dumps(dict(sourceFiles=len(files),selected=len(selected),related=len(related),unchangedSinceBaseline=sum(row['historical'][0]['identical'] for row in selected))))
if __name__=='__main__':index()
