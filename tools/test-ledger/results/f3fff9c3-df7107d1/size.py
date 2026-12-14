#!/usr/bin/env python3
"""Inventory evidence bytes, including all unique historical blobs for this task bundle."""
import argparse
from pathlib import Path
import subprocess

BUNDLE=Path(__file__).resolve().parent
REPO=BUNDLE.parents[3]
RELATIVE=BUNDLE.relative_to(REPO)
BASE='f3fff9c39da10980a1a0c39a5585fe5f8cd72afb'
LIMIT=8388608

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--checkpoint',default='HEAD')
    args=parser.parse_args()
    names=sorted(set(subprocess.check_output(['git','ls-files','--cached','--others','--exclude-standard','--',str(RELATIVE)],cwd=REPO,text=True).splitlines()))
    inventory=BUNDLE/'BYTE-INVENTORY.md'
    if str(inventory.relative_to(REPO)) not in names:
        names.append(str(inventory.relative_to(REPO)))
        names.sort()
    prior={}
    objects=subprocess.check_output(['git','rev-list','--objects',BASE+'..'+args.checkpoint,'--',str(RELATIVE)],cwd=REPO,text=True).splitlines()
    for line in objects:
        oid=line.split()[0]
        result=subprocess.run(['git','cat-file','-t',oid],cwd=REPO,capture_output=True,text=True)
        if result.returncode==0 and result.stdout.strip()=='blob':
            prior[oid]=int(subprocess.check_output(['git','cat-file','-s',oid],cwd=REPO))
    for _ in range(10):
        rows=[]
        blobs=dict(prior)
        for name in names:
            path=REPO/name
            data=path.read_bytes() if path.exists() else b''
            oid=subprocess.check_output(['git','hash-object','--stdin'],cwd=REPO,input=data).decode().strip()
            blobs[oid]=len(data)
            rows.append((str(path.relative_to(BUNDLE)),len(data)))
        text='# Evidence byte inventory\n\nNew evidence budget: 8,388,608 bytes for MIST-2512 across all bundles/rework. Existing accepted captures are referenced by reachable commit/path and not copied. Raw inputs remain ignored local scratch.\n\n| File | Bytes |\n| --- | ---: |\n'
        text+=''.join(f'| `{name}` | {count} |\n' for name,count in rows)
        text+=f'\nCurrent file bytes: **{sum(count for _,count in rows):,}**. Cumulative unique evidence blob bytes (prior reachable task blobs plus current file contents): **{sum(blobs.values()):,} / {LIMIT:,}**.\n'
        if inventory.exists() and inventory.read_text()==text:
            break
        inventory.write_text(text)
    else:
        raise AssertionError('Inventory failed to converge')
    assert sum(blobs.values()) <= LIMIT
    print(f'PASS: {len(rows)} files, {sum(count for _,count in rows)} current bytes; {sum(blobs.values())} cumulative unique blob bytes / {LIMIT}')

if __name__=='__main__':
    main()
