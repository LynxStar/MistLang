# Evidence byte inventory

MIST-2496 introduces one bundle and no earlier task checkpoints. Each newly introduced blob is unique in this first checkpoint; cumulative unique evidence bytes equal the file total below. Existing accepted baseline/inventory dependencies are referenced without copying. Raw files remain ignored. The inventory includes itself; file lengths are a fixed point.

| File | Bytes |
|---|---:|
| `BYTE-INVENTORY.md` | 1,174 |
| `CALLERS.md` | 23,063 |
| `COMMANDS.md` | 5,028 |
| `CallerProbe.cs` | 3,366 |
| `REPORT.md` | 12,769 |
| `SCHEMA.md` | 4,788 |
| `analyze.py` | 14,370 |
| `baseline.py` | 2,379 |
| `census.json.gz` | 136,880 |
| `derived.json.gz` | 1,330,181 |
| `filter.txt` | 3,144 |
| `historical.json.gz` | 219,705 |
| `manifest.json.gz` | 5,685 |
| `observations.json.gz` | 1,320,956 |
| `ownership.json.gz` | 30,595 |
| `probe.py` | 7,655 |
| `source.json.gz` | 62,804 |
| `verify.py` | 4,373 |

**Total and cumulative unique bytes: 3,188,915 / 8,388,608.**

Rework must count every additional unique historical blob, including replaced tables/reports, rather than just its current tree. No upload or larger-budget exception applies.
