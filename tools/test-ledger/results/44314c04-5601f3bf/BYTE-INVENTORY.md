# New evidence byte inventory

MIST-2497 cap: 8,388,608 cumulative unique new evidence Git blob bytes across all checkpoints/rework. Accepted MIST-2459/MIST-2467 inputs and scripts are referenced by exact commit/path and are not copied. This table includes every new tool, normalized input, report and itself; no raw TRX/log or upload is included. Before the first commit there are no earlier MIST-2497 evidence blobs. After committing, profile_size.py measures actual cumulative unique blobs from base 44314c04628c6b68864c4110b6f78a50319fc22d; any additional versions remain charged.

| File | Bytes |
|---|---:|
| tools/test-ledger/reference-controls/Program.cs | 5392 |
| tools/test-ledger/reference-controls/ReferenceControls.csproj | 349 |
| tools/test-ledger/reference-probe/IdentityTemplate.cs | 5784 |
| tools/test-ledger/reference-probe/Program.cs | 8084 |
| tools/test-ledger/reference-probe/ReferenceProbe.csproj | 574 |
| tools/test-ledger/reference_audit.py | 13105 |
| tools/test-ledger/reference_capture.py | 2169 |
| tools/test-ledger/reference_collect.py | 2819 |
| tools/test-ledger/reference_size.py | 1843 |
| tools/test-ledger/results/44314c04-5601f3bf/COMMANDS.md | 7051 |
| tools/test-ledger/results/44314c04-5601f3bf/REPORT.md | 18387 |
| tools/test-ledger/results/44314c04-5601f3bf/analysis.json.gz | 722902 |
| tools/test-ledger/results/44314c04-5601f3bf/identities.json.gz | 781216 |
| tools/test-ledger/results/44314c04-5601f3bf/identity-cases.json.gz | 42998 |
| tools/test-ledger/results/44314c04-5601f3bf/identity-controls-initial.json.gz | 1275 |
| tools/test-ledger/results/44314c04-5601f3bf/identity-controls.json | 8661 |
| tools/test-ledger/results/44314c04-5601f3bf/manifest.json | 24757 |
| tools/test-ledger/results/44314c04-5601f3bf/restored-cases.json.gz | 41878 |
| tools/test-ledger/results/44314c04-5601f3bf/source-audit.json.gz | 89604 |
| tools/test-ledger/results/44314c04-5601f3bf/BYTE-INVENTORY.md | 2139 |

Current new file bytes: **1,780,987**.
Exact cumulative Git result and checkpoint are recorded in the Session completion evidence. No storage blocker or inherited exception applies.
