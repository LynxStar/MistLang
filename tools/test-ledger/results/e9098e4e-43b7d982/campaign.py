#!/usr/bin/env python3
"""Run predeclared serial captures, retaining contaminated and deferred attempts."""
import json
from pathlib import Path
import subprocess
import sys
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
mode = sys.argv[1]

def run(label, variant, stratum, affected=False):
    subprocess.run(['python3', str(BUNDLE / 'switch.py'), variant], check=True, cwd=REPO)
    retry = 1
    while True:
        actual = label if retry == 1 else label + f'-retry{retry}'
        command = ['python3', str(BUNDLE / 'capture.py'), actual, variant, stratum]
        if affected:
            command.append('FullyQualifiedName~Mist.Tests.ProgramAnalysis.IntrinsicIndexDecisionTests')
        result = subprocess.run(command, cwd=REPO)
        record = json.loads((REPO / 'TestResults/MIST-2527' / actual / 'attempt.json').read_text())
        if result.returncode == 75:
            retry += 1
            continue
        if result.returncode or record.get('failures'):
            raise SystemExit('Stop for preserved failure: ' + actual)
        break

if mode == 'test-controls':
    for label in ('A-warm-test', 'A-test-control1', 'A-test-control2', 'A-test-control3'):
        run(label, 'A', 'test-only')
elif mode == 'pairs':
    assert (BUNDLE / 'NOISE.md').exists(), 'Commit the measured baseline rule before candidate timing'
    run('affected-A', 'A', 'test-only', True)
    run('affected-B', 'B', 'test-only', True)
    for prefix, stratum in (('BI', 'build-inclusive'), ('TO', 'test-only')):
        run(prefix + '-B-warm', 'B', stratum)
        for pair, order in ((1, 'AB'), (2, 'BA'), (3, 'AB')):
            for variant in order:
                run(f'{prefix}-p{pair}-{variant}', variant, stratum)
    subprocess.run(['python3', str(BUNDLE / 'switch.py'), 'A'], check=True, cwd=REPO)
else:
    raise SystemExit('mode must be test-controls or pairs')
