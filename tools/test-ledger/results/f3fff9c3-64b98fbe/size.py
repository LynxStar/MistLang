#!/usr/bin/env python3
"""Account for current files and every newly introduced evidence blob across checkpoints."""
import hashlib, subprocess
from pathlib import Path
BUNDLE=Path(__file__).resolve().parent;REPO=BUNDLE.parents[3]
BASE='f3fff9c39da10980a1a0c39a5585fe5f8cd72afb'
relative=str(BUNDLE.relative_to(REPO))
def git(*args):return subprocess.check_output(['git',*args],cwd=REPO).decode()
paths=sorted(set(git('ls-files','-c','-o','--exclude-standard','--',relative).splitlines()))
paths=[p for p in paths if Path(p).name!='BYTE-INVENTORY.md']
objects={}
for line in git('rev-list','--objects',BASE+'..HEAD','--',relative).splitlines():
    oid=line.split()[0];result=subprocess.check_output(['git','cat-file','-t',oid],cwd=REPO,text=True).strip()
    if result=='blob':objects[oid]=int(git('cat-file','-s',oid))
rows=[]
for path in paths:
    data=(REPO/path).read_bytes();oid=git('hash-object','--',path).strip();objects[oid]=len(data)
    rows.append((path,len(data),hashlib.sha256(data).hexdigest()))
inventory=BUNDLE/'BYTE-INVENTORY.md';last=None
for _ in range(30):
    invsize=inventory.stat().st_size if inventory.exists() else 0
    previous=set(objects)
    if inventory.exists():
        invo=git('hash-object','--',str(inventory.relative_to(REPO))).strip()
        cumulative=sum(objects.values())+(0 if invo in previous else invsize)
    else:cumulative=sum(objects.values())
    current=sum(size for _,size,_ in rows)+invsize
    text='# MIST-2511 evidence byte inventory\n\n| Path | Bytes | SHA-256 |\n|---|---:|---|\n'
    text+=''.join(f'| `{Path(path).name}` | {size} | `{sha}` |\n' for path,size,sha in rows)
    text+=f'| `BYTE-INVENTORY.md` | {invsize} | Self; Git blob identity is checked at handoff |\n\nCurrent bundle bytes: **{current:,}**. Cumulative unique evidence Git blob bytes, including this inventory and all task checkpoints: **{cumulative:,} / 8,388,608**.\n\n'
    text+='Existing accepted data is referenced by reachable commit/path and not copied. Raw TRX/JSONL/build/test logs stay ignored. The self row omits a recursive content hash; the size command and Session evidence report the exact committed blob total. No storage exception or upload is used.\n'
    if text==last:break
    inventory.write_text(text);last=text
else:raise SystemExit('Inventory failed to converge')
assert current<=8388608 and cumulative<=8388608
print(f'current={current} cumulativeUnique={cumulative} limit=8388608 files={len(rows)+1}')
