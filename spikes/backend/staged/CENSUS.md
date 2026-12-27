# Staged emitter census

Wave three joins conversions, patterns, closings, functions and compilation-owned analysis state.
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

These measurements use the same sample and .NET SDK 10.0.113. The
check runs on every lowered body. Rebuilding `2bfe473bc` reproduced
the wave two counts. `cdf59c799` holds the wave three code.

| Revision | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Waiting members | Body blockers | Declaration refusals |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Before `ea9092f26` | 2,680 | 2,186 | 494 | 0 | 0 | 11,601 | 6,196 | 5,405 | 91 | 221 | 30 |
| Wave 2 | 3,189 | 3,047 | 142 | 0 | 0 | 12,653 | 10,456 | 2,197 | 129 | 92 | 8 |
| Wave 3 | 3,409 | 3,392 | 17 | 0 | 0 | 12,880 | 12,369 | 511 | 153 | 8 | 0 |

Coverage rose from 95.5% to 99.5% of reached bodies and from 82.6% to
96.0% of their statements. Of 110 bodies with at least 20 statements,
105 now lower against 81 before. Their lowered statement count rose
from 3,803 to 4,956.

The body tables count all statements in a refused body as refused.
Standard member keys include supplied signatures and abstract slots.
A field slot counts on its closed owner. Distinct definitions group all
copies of the same Standard definition, including array shapes.

### Body coverage

**All sizes**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 3409 | 3392 | 17 | 0 | 0 | 12880 | 12369 | 511 | 0 | 0 |
| User | 3359 | 3342 | 17 | 0 | 0 | 12753 | 12242 | 511 | 0 | 0 |
| Standard | 50 | 50 | 0 | 0 | 0 | 127 | 127 | 0 | 0 | 0 |

**20 or more statements**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 110 | 105 | 5 | 0 | 0 | 5347 | 4956 | 391 | 0 | 0 |
| User | 110 | 105 | 5 | 0 | 0 | 5347 | 4956 | 391 | 0 | 0 |
| Standard | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

### Standard reach

| Reached | Count |
| --- | ---: |
| Type instances | 444 |
| Distinct type definitions | 49 |
| Method and accessor keys | 286 |
| Field slots | 5 |
| Bound bodies | 50 |
| Bound statements | 127 |

Stage 4 marked **153** lowered members as waiting.

### Body blockers

Observed **8** distinct body blockers.

| Construct | Bodies blocked | Statements in those bodies | Only blocker |
| --- | ---: | ---: | ---: |
| conversion: analysis gives no route | 9 | 278 | 8 |
| union alternatives sharing a value closing | 3 | 32 | 3 |
| access: field outside the supported places | 1 | 2 | 1 |
| expression: DefaultExpression | 1 | 27 | 1 |
| operator: built-in operator over a non-primitive | 1 | 155 | 0 |
| query operator requiring a lambda expression tree | 1 | 30 | 1 |
| supplied member ToUpper on an intrinsic newtype | 1 | 141 | 1 |
| value parameter N without storage | 1 | 1 | 1 |

### Declaration refusals

Recorded **0** distinct declaration refusals.

| Construct | Declarations |
| --- | ---: |

### Bodies the check rejected

The check accepted every lowered body.

### Crashes

The four stages completed with no recorded crashes.

## Changes in reach

The net increase over wave two is **345 lowered bodies and 1,913 lowered
statements**. Compare the multiset of closed owner, member signature,
origin and statement count across the parent and all five branch tips.
**93 lowered rows containing 323 statements** appear only in the join.
This measures keys, not distinct source methods. In particular 79 old
lowered rows containing 141 statements no longer have identical keys.
A class can now share one closing for several literal arguments, a
qualified implementation can name its contract in the signature, and a
refusal cuts off downstream reach. For example, `Single.Size()` now
appears under `ExplicitClosingImplementations.Sized<4>.Size()`.
`DropSemantics.Program.AnyOverHeldResources` now stops at its query
instead of lowering an incorrect delegate call.

The [wave report](notes/wave-3.md) compares all five branches and groups
the remaining refusals. The [sample comparison](SAMPLES.md) measures
execution separately.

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
the sample suite are outside this measurement. Stages 5–9 did not run, so a
lowered body can still encounter a representation, wait-safety or emission
restriction. The 153 waiting members describe the lowered subgraph.
