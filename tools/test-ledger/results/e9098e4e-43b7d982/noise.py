#!/usr/bin/env python3
"""Freeze the predeclared threshold from uncontaminated current baseline controls."""
import json
from pathlib import Path
import statistics
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
rows = {}
for stratum, prefix in (('build-inclusive','A-control'), ('test-only','A-test-control')):
    samples = [json.loads((REPO/'TestResults/MIST-2527'/(f'{prefix}{i}' if (prefix,i) != ('A-control',1) else 'A-control1-replacement')/'attempt.json').read_text()) for i in range(1,4)]
    assert all(s['exit'] == 0 and s['exclusion'] is None for s in samples)
    seconds = [s['elapsed_seconds'] for s in samples]
    median = statistics.median(seconds)
    variation = max(seconds) - min(seconds)
    rows[stratum] = dict(labels=[s['label'] for s in samples], seconds=seconds, median=median, range=variation,
                         useful_threshold_seconds=max(2, .02 * median, variation))
target = BUNDLE/'NOISE.md'
assert not target.exists(), 'Never rewrite a frozen retention rule'
target.write_text('# Frozen baseline noise rule\n\nGenerated before candidate timings from the predeclared formula. All controls are uninstrumented, same-runner, full unfiltered default Debug with identical successful untimed preparation.\n\n```json\n'+json.dumps(rows,indent=2)+'\n```\n\nRetention requires three positive paired elapsed gains in at least one stratum and median paired saving above that stratum\'s threshold. The other stratum must not show two regressions above its threshold. Affected-population improvement alone never warrants retention. Contaminated/inconclusive/no-gain candidates are reverted.\n')
print(target.read_text())
