# Staged emitter census

The [tail join](notes/tail.md) brings together routes, supplied code and waits.
The sample is one analyzed program, including its source project references.
The census starts with the root entry point and the non-generic declarations
of the composed user projects. Closed generic copies and Standard members
enter through the declaration queue. This lets the census inspect samples
independently when the orchestrator's entry body is refused.

## Reproduce

Use a .NET 10 SDK. These commands use macOS background priority. On other
platforms, omit `taskpolicy -a`.

```sh
mkdir -p TestResults/staged-census
taskpolicy -a dotnet build Mist.slnx
MIST_STAGED_CENSUS="$PWD/TestResults/staged-census/all.tsv" \
  DOTNET_USE_POLLING_FILE_WATCHER=1 \
  taskpolicy -a dotnet run --no-build --project Source/Mist.CLI -- \
  build samples/AllFeaturesV2 --pipeline staged --quiet \
  --output "$PWD/TestResults/staged-census/out" \
  --bin "$PWD/TestResults/staged-census/bin"
python3 spikes/backend/staged/measure.py TestResults/staged-census/all.tsv --top 9999
```

The environment variable holds the report path. A successful `build` writes
the report and exits 0. Stage 4 completes before the file is written.
The command produces no emitted source or executable.

Each `body` row carries the closed owner, member signature, source origin,
bound statement count, outcome and one tab-separated field per distinct
refusal message. A closed copy gets its own row. The statement count includes
nested bound statements and excludes block containers. An initializer or
expression-bodied getter lowered through a synthetic return counts that return.
The outcome is `lowered`, `refused`, `rejected` or `crashed`. A rejected body
is one the lowering produced and the check did not accept. Its row carries the
findings. The other rows record reached type instances, member keys, field
slots, declaration refusals, crashes and the stage 4 waiting count. Crash rows
include the exception and stack.

## AllFeaturesV2 results

The tail measurement uses .NET SDK 10.0.113 at `9c2250b70`. The
[wave three](notes/wave-3.md) numbers describe the starting revision
`3000cae49`. The check runs on every lowered body.

| Revision | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Waiting members | Body blockers | Declaration refusals |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Before `ea9092f26` | 2,680 | 2,186 | 494 | 0 | 0 | 11,601 | 6,196 | 5,405 | 91 | 221 | 30 |
| Wave 2 | 3,189 | 3,047 | 142 | 0 | 0 | 12,653 | 10,456 | 2,197 | 129 | 92 | 8 |
| Wave 3 | 3,409 | 3,392 | 17 | 0 | 0 | 12,880 | 12,369 | 511 | 153 | 8 | 0 |
| Tail | 3,470 | 3,470 | 0 | 0 | 0 | 12,917 | 12,917 | 0 | 81 | 0 | 0 |

All 110 bodies of at least 20 statements lower, up from 105. This covers
all 5,347 statements in those bodies, up from 4,956. Standard member keys
include supplied signatures and abstract slots. Field slots count on their
closed owners. Distinct definitions group closed copies of a definition.

### Body coverage

**All sizes**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 3470 | 3470 | 0 | 0 | 0 | 12917 | 12917 | 0 | 0 | 0 |
| User | 3438 | 3438 | 0 | 0 | 0 | 12817 | 12817 | 0 | 0 | 0 |
| Standard | 32 | 32 | 0 | 0 | 0 | 100 | 100 | 0 | 0 | 0 |

**20 or more statements**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 110 | 110 | 0 | 0 | 0 | 5347 | 5347 | 0 | 0 | 0 |
| User | 110 | 110 | 0 | 0 | 0 | 5347 | 5347 | 0 | 0 | 0 |
| Standard | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

### Standard reach

| Reached | Count |
| --- | ---: |
| Type instances | 460 |
| Distinct type definitions | 49 |
| Method and accessor keys | 281 |
| Field slots | 5 |
| Bound bodies | 32 |
| Bound statements | 100 |

Stage 4 marked **81** lowered members as waiting.

### Body blockers

Observed **0** distinct body blockers.

| Construct | Bodies blocked | Statements in those bodies | Only blocker |
| --- | ---: | ---: | ---: |

### Declaration refusals

Recorded **0** distinct declaration refusals.

| Construct | Declarations |
| --- | ---: |

### Bodies the check rejected

The check accepted every lowered body.

### Crashes

The four stages completed with no recorded crashes.

## Changes in reach

All 17 previously refused bodies lower. The net increase is 78 lowered
bodies and 548 lowered statements. User reach grew by 79 bodies and
64 statements. Direct Result formation removed 18 Standard bodies and
27 statements from reach. The [wait analysis](notes/waits.md) follows
callback sources and separates the declared task contract from the
effects of the body. The complete graph has 81 waiting members, compared
with 80 on the waits branch alone and 153 before the join.

The [sample comparison](SAMPLES.md) measures individual projects.
The [whole program](notes/tail.md) also ran through stages 5–9 and
matched the baseline byte for byte. A first run exposed a C# delegate
mismatch even though the census already had no refusals or findings.

## Limits

The reached set is a lower bound. A refused or crashed body contributes no
references to the queue, even if the diagnostic pass can inspect calls in it.
A declaration refusal can also hide bodies and references. The census checks
independent declarations and member forms where the model still supplies
enough information. In particular it inspects direct members of refused
classes without inventing inherited body copies or a base field layout.

The blocker ranking combines type roles and diagnostic names that describe
the same construct. The TSV keeps each original message. Blocker rows
overlap, and the statement weight counts the size of each affected body.
The diagnostic pass keeps inspecting independent statements, expressions
and patterns. A check that needs an unavailable binding or layout can still
hide a second refusal. “Only blocker” means the sole recorded construct in
that body.

These counts cover closed keys discovered by the four stages. The frontend
analyzes all of Standard. Its full inventory and the runtime work done by
the sample suite are outside this measurement. The census stops before
stages 5–9. A separate run checks representation, wait safety and
emission. The 81 waiting members describe the lowered subgraph.
