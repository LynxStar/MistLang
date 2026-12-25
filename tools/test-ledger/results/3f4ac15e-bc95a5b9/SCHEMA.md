# MIST-3042 bundle schema

Measurement evidence, not a work ledger. Source `3f4ac15e7affd0e5d000b3c79a73ceaacf6ce91d`
(origin `refs/heads/main` when captured), Storm submodule `b71f605438263e820b6271123f1eb703af458563`,
run `bc95a5b9-a183-474a-ba86-c752ae95881a`, worker Session `89f5caed-fcaf-42bc-a11e-7b321a3ab805`,
mode `current-main-elapsed-critical-path-v1`. Python 3 standard library only.

## Files

| File | Role |
|---|---|
| `REPORT.md` | Results, limits and next question per native key |
| `NUMBERS.md` | Every table the report quotes; generated, byte-reproducible |
| `rows.json.gz` | Complete normalised input: all 8 attempts, 214,216 execution rows (`mist3042-rows-1`) |
| `rows-validation.json` | Row-for-row validation of `rows.json.gz` against the raw TRX |
| `cross-check.json` | Row-for-row agreement with the accepted `profile_extract.py` projection |
| `source-audit.json` | xUnit parallelisation and collection audit of the four test projects |
| `environment.json` | Allow-listed environment manifest |
| `analysis.json.gz` | Derived: every reported number (`mist3042-analysis-1`) |
| `tables.json.gz` | Derived: complete class, concurrency, idle-gap and per-second tables (`mist3042-tables-1`) |
| `capture-transcript.txt` | Inherited ledger stdout of the whole series, home path replaced by `~` |
| `checks-transcript.txt` | Build, validation and diff checks |
| `capture_series.py` | Quiet gate plus the accepted `tools/test-ledger/profile_capture.py`, unchanged, per attempt |
| `normalize.py` | Projector and raw validator |
| `cross_check.py`, `source_audit.py`, `environment.py`, `critical_path.py`, `render_numbers.py`, `readback.py` | Checks, audits, analysis, rendering, Git readback |
| `BYTE-INVENTORY.md`, `byte_inventory.py` | Sizes and hashes, and their generator |

## Reuse of the accepted tooling

`profile_capture.py` (timing wrapper) and `profile_codec.py` (tick and stamp conversion) are used
unchanged. The accepted `profile_extract.py` schema fits these captures and was run unchanged, but
its output for eight attempts is 7,544,321 bytes, which with the rest of the bundle leaves about
0.2 MiB of the 8,388,608-byte task budget. It keeps a random execution UUID per row, which this
mode does not need. `rows.json.gz` is 4,549,731 bytes; `cross-check.json` records that both
projections agree on all 214,216 rows, all definitions, counters, run times and raw hashes, and
keeps the accepted output's size and SHA-256. The accepted output stays in ignored scratch.

## `rows.json.gz` (`mist3042-rows-1`)

Deterministic gzip (level 9, mtime 0) of canonical JSON (sorted keys, ASCII, no spaces).

```python
import sys
sys.path.insert(0, "tools/test-ledger/results/3f4ac15e-bc95a5b9")
from normalize import load, decode_assembly
package = load("tools/test-ledger/results/3f4ac15e-bc95a5b9/rows.json.gz")
rows = decode_assembly(package["attempts"][0]["assemblies"][0], package["populations"])
# rows[i] == [testId, testName, outcome, duration, startTime, endTime], the original TRX strings
```

- `populations`: keyed by SHA-256 of the canonical content. `storages` is the lower-case assembly
  file name. `definitions` is every `UnitTest` as `[id, name, className, methodName]` in canonical
  sorted order; `name` is `null` when it equals `className.methodName` (`unfold` restores it). The
  four populations are identical in all eight attempts, so each is stored once.
- `attempts`: ordered by start time. Each keeps the whole `profile_capture.py` record (label,
  stratum, warm-up flag, source, dirty state, preparation build result, load and process
  snapshots before and after, command, environment allow-list, wrapper `elapsed_seconds` from
  `time.perf_counter`, exit, raw file list with sizes and SHA-256, ledger summary and failures
  text, MSBuild-reported build time, ledger outcome, exclusion), plus `quiet_gate` (every gate
  sample), `ledger_file_times` (creation time and last-write time of every ledger file, from
  `stat`), the head and outcome lines of `env.txt`, and the per-assembly console lines.
- `attempts[].assemblies[]`: one per TRX, in file-name order: `trx`, `population`, `root`
  attributes, `times` (creation, queuing, start, finish, verbatim), `counters` (verbatim),
  `summary_outcome`, `entries` count, `results` count, `raw` (path, bytes, SHA-256, file times),
  and `columns`.
- `columns`, one value per `UnitTestResult` in TRX order (the ordinal):
  `definition` is the index into the population, delta-coded; `duration` is 100 ns ticks;
  `start` is ticks since `origin_ticks` (Unix epoch ticks), delta-coded; `end_residual` is
  `end − start − duration` in ticks; `outcome` and `zone` index `outcomes` and `zones` and collapse
  to a single integer when constant. `test_name_exceptions` lists `[ordinal, testName]` where the
  result's name differs from its definition's. `verbatim_rows` would hold any row whose stamps do
  not parse (none here). `nonpassing` would hold full attributes and output of any non-passing
  row (none here).

Multiplicity is the number of rows that reference one definition. Timezone and the original seven
fractional digits are reproduced exactly; the validator compares the rebuilt strings with the XML.

### Not retained from the XML

Execution UUIDs, `computerName`, `testType`, `testListId`, `relativeResultsDirectory`, the TRX
order of definitions, `TestEntries` rows (count kept), test lists, settings, per-test stdout,
`ResultSummary` details other than counters and outcome. No conclusion here depends on them.
A raw hash is provenance only; the raw XML is not durable.

## `source-audit.json`

Per project: tracked-file count and combined hash, runner configuration files, every line
matching a parallelisation or runtime setting pattern, every `[CollectionDefinition]` and
`[Collection]` with path, line, argument and class, classes deriving from a collection-attributed
class, fixture-interface mention counts, `Task.Delay`/`Thread.Sleep` text hits, project lines, and
the built `runtimeconfig.json` of each test assembly.

## Derived files

`analysis.json.gz` and `tables.json.gz` are written by
`critical_path.py rows.json.gz source-audit.json analysis.json.gz tables.json.gz`, and `NUMBERS.md`
by `render_numbers.py analysis.json.gz NUMBERS.md`. `readback.py <commit>` reads every file with
`git show`, regenerates the three and compares bytes.

Table columns are named inside `tables.json.gz` (`class_columns`, `idle_gap_columns`,
`timeline_columns`); `concurrency_ticks` maps a number of simultaneously running tests to ticks.
