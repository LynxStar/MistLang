# Cumulative evidence byte inventory

Base `e9098e4e533886ceac2b2734c17a5c3422ed6c14`; history checkpoint `d4de5857d542ff24bb602a4bed00a39bf197d536` plus the exact pending file contents and this inventory. Counts conservatively include every new task Git blob, including prototype Test code, overwritten scripts and deleted prototype patch. Repeated blob IDs count once. Existing accepted evidence is referenced, never copied.

Current bundle bytes: **7,689,838**. Projected cumulative unique task blob bytes: **7,753,213 / 8,388,608**. No uploads, dropped captures or inherited exception. The post-commit profile_size/verify output in Session evidence is the actual handoff readback.

| File | Bytes |
| --- | ---: |
| `tools/test-ledger/results/e9098e4e-43b7d982/BYTE-INVENTORY.md` | 3,137 |
| `tools/test-ledger/results/e9098e4e-43b7d982/COMMANDS.md` | 6,343 |
| `tools/test-ledger/results/e9098e4e-43b7d982/NOISE.md` | 1,237 |
| `tools/test-ledger/results/e9098e4e-43b7d982/PREDECLARATION.md` | 6,536 |
| `tools/test-ledger/results/e9098e4e-43b7d982/PRESERVATION.md` | 5,044 |
| `tools/test-ledger/results/e9098e4e-43b7d982/REPORT.md` | 12,720 |
| `tools/test-ledger/results/e9098e4e-43b7d982/SCHEMA.md` | 4,267 |
| `tools/test-ledger/results/e9098e4e-43b7d982/analyze.py` | 6,196 |
| `tools/test-ledger/results/e9098e4e-43b7d982/attempts.json.gz` | 7,260,211 |
| `tools/test-ledger/results/e9098e4e-43b7d982/campaign.py` | 1,891 |
| `tools/test-ledger/results/e9098e4e-43b7d982/candidate-inputs.json` | 17,301 |
| `tools/test-ledger/results/e9098e4e-43b7d982/capture.py` | 7,756 |
| `tools/test-ledger/results/e9098e4e-43b7d982/checks.json` | 1,747 |
| `tools/test-ledger/results/e9098e4e-43b7d982/collect_probes.py` | 1,670 |
| `tools/test-ledger/results/e9098e4e-43b7d982/derived.json` | 57,569 |
| `tools/test-ledger/results/e9098e4e-43b7d982/exclusions.json` | 418 |
| `tools/test-ledger/results/e9098e4e-43b7d982/extract.py` | 6,610 |
| `tools/test-ledger/results/e9098e4e-43b7d982/extraction-validation.json` | 62,012 |
| `tools/test-ledger/results/e9098e4e-43b7d982/manifest.json.gz` | 153,594 |
| `tools/test-ledger/results/e9098e4e-43b7d982/manifest.py` | 4,109 |
| `tools/test-ledger/results/e9098e4e-43b7d982/noise.py` | 1,667 |
| `tools/test-ledger/results/e9098e4e-43b7d982/owner.json.gz` | 1,493 |
| `tools/test-ledger/results/e9098e4e-43b7d982/preservation.json.gz` | 40,302 |
| `tools/test-ledger/results/e9098e4e-43b7d982/probe/Probe.csproj` | 850 |
| `tools/test-ledger/results/e9098e4e-43b7d982/probe/Program.cs` | 8,422 |
| `tools/test-ledger/results/e9098e4e-43b7d982/probe/StandardModelProbe.cs` | 3,226 |
| `tools/test-ledger/results/e9098e4e-43b7d982/proof_capture.py` | 4,317 |
| `tools/test-ledger/results/e9098e4e-43b7d982/size.py` | 2,845 |
| `tools/test-ledger/results/e9098e4e-43b7d982/switch.py` | 652 |
| `tools/test-ledger/results/e9098e4e-43b7d982/verify.py` | 5,696 |

Recompute actual history with `python3 tools/test-ledger/profile_size.py e9098e4e533886ceac2b2734c17a5c3422ed6c14 HEAD`. All raw TRX/logs and intermediate extraction trials remain ignored under TestResults and do not enter Git.
