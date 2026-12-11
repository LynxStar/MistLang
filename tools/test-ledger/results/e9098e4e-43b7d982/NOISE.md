# Frozen baseline noise rule

Generated before candidate timings from the predeclared formula. All controls are uninstrumented, same-runner, full unfiltered default Debug with identical successful untimed preparation.

```json
{
  "build-inclusive": {
    "labels": [
      "A-control1-replacement",
      "A-control2",
      "A-control3"
    ],
    "seconds": [
      115.48854374978691,
      110.26012337487191,
      111.95493195857853
    ],
    "median": 111.95493195857853,
    "range": 5.228420374915004,
    "useful_threshold_seconds": 5.228420374915004
  },
  "test-only": {
    "labels": [
      "A-test-control1",
      "A-test-control2",
      "A-test-control3"
    ],
    "seconds": [
      112.57723620906472,
      113.5410741660744,
      113.69649370759726
    ],
    "median": 113.5410741660744,
    "range": 1.1192574985325336,
    "useful_threshold_seconds": 2.270821483321488
  }
}
```

Retention requires three positive paired elapsed gains in at least one stratum and median paired saving above that stratum's threshold. The other stratum must not show two regressions above its threshold. Affected-population improvement alone never warrants retention. Contaminated/inconclusive/no-gain candidates are reverted.
