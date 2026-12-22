# Byte inventory

Evidence budget: 8,388,608 bytes of new unique blobs, cumulative over the run. Measured with `python3 tools/test-ledger/profile_size.py 60f9a0f51898abc440430ec049799ab9996a195e d5aad3203b6a25f3667e96171925faccc1fdaa0f`.

| Blob | Bytes |
|---|---:|
| `executions.json.gz` | 4,465,853 |
| `owner-patch.json.gz` | 481,447 |
| `sites.json.gz` | 423,702 |
| `owner.json.gz` | 330,904 |
| `recorder.json.gz` | 222,937 |
| `attempts.json.gz` | 74,498 |
| `results.json.gz` | 52,768 |
| `TABLES.md` | 51,770 |
| `analyze.py` | 38,538 |
| `REPORT.md` | 34,145 |
| `extraction-validation.json` | 30,567 |
| `extract.py` | 20,281 |
| `tables.py` | 13,344 |
| `owner-probe/Program.cs` | 10,296 |
| `recorder/StartupHook.cs` | 9,027 |
| `owner-probe/OwnerTemplate.cs` | 7,132 |
| `capture.py` | 6,364 |
| `environment.json` | 4,901 |
| `readback.py` | 2,881 |
| `binary_manifest.py` | 1,177 |
| `owner-probe/OwnerProbe.csproj` | 571 |
| `owner_restore.py` | 462 |
| `recorder/GcRecorder.csproj` | 390 |
| **Total at `d5aad3203`** | **6,283,955** |

The follow-up commit adds this file and `readback-transcript.txt` (about 11 KB together); rerun the command above with `HEAD` for the exact final total, which the stage report also states. Nothing was dropped or sampled to fit: every attempt, execution row, recorder record and owner row is retained. The only raw TRX fields not retained are the random execution GUID and the XML row order, as `REPORT.md` explains.
