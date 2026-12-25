# Byte inventory

Evidence budget: 8,388,608 bytes of new unique blobs, cumulative over the task. Measured with `python3 tools/test-ledger/profile_size.py 2a2b3f5ed8f06f2bf7184ba25d47defcfc34194f b89501a8ec9d75ae2d18e1338a02d2a4f251740d`.

| Blob | Bytes |
|---|---:|
| `executions.json.gz` | 1,354,529 |
| `builds.json.gz` | 327,259 |
| `results.json` | 116,814 |
| `TABLES.md` | 55,177 |
| `analyze.py` | 40,791 |
| `REPORT.md` | 29,193 |
| `extraction-validation.json` | 15,116 |
| `extract.py` | 14,180 |
| `SITES.md` | 11,840 |
| `harness/Harness.cs` | 9,864 |
| `attempts.json.gz` | 8,677 |
| `sites.json` | 7,325 |
| `SCHEMA.md` | 7,263 |
| `capture.py` | 6,253 |
| `environment.json` | 5,296 |
| `harness.py` | 4,205 |
| `probe.patch.gz` | 3,737 |
| `readback.py` | 3,325 |
| `checks.py` | 2,661 |
| `probe.py` | 2,019 |
| `harness/Harness.csproj` | 1,240 |
| `checks.json` | 1,033 |
| **Total at `b89501a8e`** | **2,027,797** |
| `readback-transcript.txt`, added by the follow-up commit | 5,194 |

The follow-up commit adds `readback-transcript.txt` and this file. Rerun the command above with `HEAD` for the exact final total, which the stage report also states; it is 2,032,991 bytes plus the size of this file, under a quarter of the budget.

Nothing was dropped or sampled to fit. Every attempt, every execution row of the four full-suite attempts and the smoke run, every probe record of every probed process and every harness build is retained. The only raw TRX fields not retained are the random execution GUID and the XML row order. The harness's `bin` and `obj` directories, raw TRX, ledger text and raw probe files are ignored and uncommitted.
