#!/usr/bin/env python3
"""Retain every decisive probe input; deduplicate exactly equal preservation outputs."""
import gzip
import hashlib
import json
from pathlib import Path
import sys
sys.dont_write_bytecode=True
BUNDLE=Path(__file__).resolve().parent
REPO=BUNDLE.parents[3]
sys.path.insert(0,str(REPO/'tools/test-ledger'))
from profile_extract import compact,expand
output=Path(sys.argv[1]) if len(sys.argv)>1 else BUNDLE
output.mkdir(parents=True,exist_ok=True)
owners={}
preservation=[]
for path in sorted((REPO/'TestResults/MIST-2527').glob('*/attempt.json')):
    attempt=json.loads(path.read_text())
    if 'proof' not in attempt:
        continue
    raw=REPO/attempt['proof']['path']
    data=raw.read_bytes()
    assert len(data)==attempt['proof']['bytes'] and hashlib.sha256(data).hexdigest()==attempt['proof']['sha256']
    value=json.loads(data)
    if value.get('mode')=='owner':
        owners[attempt['label']]=value
    else:
        preservation.append(value)
if preservation:
    assert all(value==preservation[0] for value in preservation), 'Distinct preservation inputs require separate complete populations'
    value=preservation[0]
    packed=compact(value)
    assert expand(packed)==value
    (output/'preservation.json.gz').write_bytes(gzip.compress(json.dumps(packed,sort_keys=True,separators=(',',':')).encode(),mtime=0))
if owners:
    packed=compact(owners)
    assert expand(packed)==owners
    (output/'owner.json.gz').write_bytes(gzip.compress(json.dumps(packed,sort_keys=True,separators=(',',':')).encode(),mtime=0))
print(json.dumps(dict(preservation_captures=len(preservation), owner_captures=len(owners), exact_roundtrips=True)))
