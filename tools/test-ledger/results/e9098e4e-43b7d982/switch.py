#!/usr/bin/env python3
"""Apply only the two exact owned candidate inputs; preserve concurrent modifications."""
import json
from pathlib import Path
import sys
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
variant = sys.argv[1]
assert variant in ('A', 'B')
for name, inputs in json.loads((BUNDLE / 'candidate-inputs.json').read_text()).items():
    path = REPO / name
    actual = path.read_bytes()
    assert actual in [inputs[k].encode() for k in ('original', 'candidate')], f'Concurrent modification: {name}'
    path.write_bytes(inputs['original' if variant == 'A' else 'candidate'].encode())
print('Applied variant', variant)
