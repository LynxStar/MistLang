#!/usr/bin/env python3
"""Inventory current files and all unique task-history blobs, including pending evidence."""
import json
from pathlib import Path
import subprocess
import sys
BUNDLE=Path(__file__).resolve().parent
REPO=BUNDLE.parents[3]
BASE='e9098e4e533886ceac2b2734c17a5c3422ed6c14'
BUDGET=8388608

def command(args, **kwargs):
    return subprocess.check_output(args,cwd=REPO,text=True,**kwargs)

if len(sys.argv)>1 and sys.argv[1]=='check':
    result=json.loads(command(['python3','tools/test-ledger/profile_size.py',BASE,sys.argv[2] if len(sys.argv)>2 else 'HEAD']))
    print(json.dumps(result,indent=2))
    raise SystemExit(0 if result['within_budget'] else 1)

history=json.loads(command(['python3','tools/test-ledger/profile_size.py',BASE,'HEAD']))
unique={row['oid']:row['bytes'] for row in history['blobs']}
paths=command(['git','ls-files','--cached','--others','--exclude-standard','--',str(BUNDLE.relative_to(REPO))]).splitlines()
files={}
for name in paths:
    path=REPO/name
    if not path.is_file() or path.name=='BYTE-INVENTORY.md':
        continue
    oid=command(['git','hash-object',name]).strip()
    files[name]=path.stat().st_size
    unique.setdefault(oid,path.stat().st_size)
base_total=sum(unique.values())
self_name=str((BUNDLE/'BYTE-INVENTORY.md').relative_to(REPO))
self_size=0
while True:
    listed=dict(files);listed[self_name]=self_size
    text='# Cumulative evidence byte inventory\n\n'
    text+=f'Base `{BASE}`; history checkpoint `{history["checkpoint"]}` plus the exact pending file contents and this inventory. Counts conservatively include every new task Git blob, including prototype Test code, overwritten scripts and deleted prototype patch. Repeated blob IDs count once. Existing accepted evidence is referenced, never copied.\n\n'
    text+=f'Current bundle bytes: **{sum(listed.values()):,}**. Projected cumulative unique task blob bytes: **{base_total+self_size:,} / {BUDGET:,}**. No uploads, dropped captures or inherited exception. The post-commit profile_size/verify output in Session evidence is the actual handoff readback.\n\n'
    text+='| File | Bytes |\n| --- | ---: |\n'
    text+=''.join(f'| `{name}` | {size:,} |\n' for name,size in sorted(listed.items()))
    text+='\nRecompute actual history with `python3 tools/test-ledger/profile_size.py '+BASE+' HEAD`. All raw TRX/logs and intermediate extraction trials remain ignored under TestResults and do not enter Git.\n'
    updated=len(text.encode())
    if updated==self_size:
        break
    self_size=updated
assert base_total+self_size<=BUDGET, 'Essential evidence storage exceeds authority; do not commit for acceptance'
(BUNDLE/'BYTE-INVENTORY.md').write_text(text)
print(json.dumps(dict(current_bundle_bytes=sum(files.values())+self_size,projected_cumulative_unique_blob_bytes=base_total+self_size,budget=BUDGET)))
