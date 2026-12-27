# Staged emitter census

The second wave joins generics, unions, contexts and calls.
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

Both runs use the same sample and .NET SDK 10.0.113. The check runs on
every lowered body. “Before” means the shared parent of the four branches.

| Revision | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Waiting members | Body blockers | Declaration refusals |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Before `ea9092f26` | 2,680 | 2,186 | 494 | 0 | 0 | 11,601 | 6,196 | 5,405 | 91 | 221 | 30 |
| Wave 2 | 3,189 | 3,047 | 142 | 0 | 0 | 12,653 | 10,456 | 2,197 | 129 | 92 | 8 |

Body coverage rose from 82% to 96% and statement coverage from 53% to
83%. Of the 110 bodies with at least 20 statements, 81 now lower against
44 before. Their lowered statement count rose from 2,019 to 3,803.

The body tables count all statements in a refused body as refused.
Standard member keys include supplied signatures and abstract slots.
A field slot counts on its closed owner. Distinct definitions group all
copies of the same Standard definition, including array shapes.

### Body coverage

**All sizes**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 3189 | 3047 | 142 | 0 | 0 | 12653 | 10456 | 2197 | 0 | 0 |
| User | 3146 | 3007 | 139 | 0 | 0 | 12534 | 10345 | 2189 | 0 | 0 |
| Standard | 43 | 40 | 3 | 0 | 0 | 119 | 111 | 8 | 0 | 0 |

**20 or more statements**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 110 | 81 | 29 | 0 | 0 | 5347 | 3803 | 1544 | 0 | 0 |
| User | 110 | 81 | 29 | 0 | 0 | 5347 | 3803 | 1544 | 0 | 0 |
| Standard | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

### Standard reach

| Reached | Count |
| --- | ---: |
| Type instances | 397 |
| Distinct type definitions | 45 |
| Method and accessor keys | 247 |
| Field slots | 4 |
| Bound bodies | 43 |
| Bound statements | 119 |

Stage 4 marked **129** lowered members as waiting.

### Body blockers

Observed **92** distinct body blockers, down from **221**. Every row
counts whole bodies once per construct. The Before column counts bodies on the
shared parent. The other columns describe the join. See the [ten largest
by statement count](notes/wave-2.md#largest-remaining-obstacles).

| Construct | Before | Bodies blocked | Statements in those bodies | Only blocker |
| --- | ---: | ---: | ---: | ---: |
| pattern: tuple over a tuple value | 3 | 18 | 113 | 10 |
| conversion: closed class to closed class | 13 | 15 | 328 | 5 |
| conversion: closed struct to closed struct | 16 | 11 | 213 | 5 |
| type: stays open after the type arguments are applied | 3 | 9 | 55 | 4 |
| call: local function | 13 | 8 | 59 | 6 |
| newtype conversion with readonly, owned or dependent storage | 6 | 8 | 0 | 8 |
| pattern: type test through a union, a refinement or dependent captures | 22 | 8 | 143 | 5 |
| expression: TypeReferenceExpression | 2 | 6 | 26 | 0 |
| parameter: an optional or a union of an owned struct lent as its lender's storage | 6 | 6 | 41 | 6 |
| pattern: moving an owned scrutinee | 0 | 6 | 164 | 6 |
| type: LiftedType | 2 | 6 | 26 | 0 |
| conversion: closed class to class | 4 | 5 | 108 | 3 |
| conversion: primitive to class | 5 | 5 | 73 | 3 |
| conversion: type parameter to unknown | 0 | 5 | 33 | 0 |
| type: type parameter | 0 | 5 | 33 | 0 |
| bodyless member Clone | 6 | 4 | 0 | 4 |
| conversion: closed abstract to closed abstract | 4 | 4 | 111 | 0 |
| conversion: closed struct to optional | 3 | 4 | 130 | 0 |
| expression: CastExpression | 13 | 4 | 163 | 2 |
| pattern: type test from LiftedType to closed class | 0 | 4 | 24 | 0 |
| `read of N on GridSized<unknown>` | 4 | 4 | 103 | 1 |
| a narrowed optional used by reference | 0 | 3 | 61 | 1 |
| call: static member of a generic type no closing is known for | 2 | 3 | 32 | 1 |
| conversion: class to closed abstract | 3 | 3 | 36 | 0 |
| conversion: closed abstract to optional | 1 | 3 | 97 | 0 |
| conversion: closed class to optional | 3 | 3 | 94 | 1 |
| conversion: closed class to union | 2 | 3 | 100 | 1 |
| conversion: tuple to tuple | 3 | 3 | 135 | 1 |
| pattern: RegexPattern | 3 | 3 | 134 | 2 |
| pattern: member outside the supported places | 3 | 3 | 149 | 1 |
| pattern: type test from closed abstract to closed abstract | 3 | 3 | 64 | 0 |
| pattern: type test from closed struct to closed struct | 4 | 3 | 46 | 1 |
| value parameter N without storage | 3 | 3 | 9 | 3 |
| access: conditional through class | 2 | 2 | 51 | 0 |
| access: field outside the supported places | 6 | 2 | 36 | 1 |
| access: member of a generic type reached through a base | 3 | 2 | 4 | 1 |
| call: generic method with an open type argument | 0 | 2 | 12 | 0 |
| call: open argument slot | 0 | 2 | 168 | 1 |
| conversion: closed abstract to union | 1 | 2 | 83 | 0 |
| conversion: closed class to closed abstract | 2 | 2 | 25 | 0 |
| conversion: closed struct to union | 1 | 2 | 83 | 0 |
| conversion: union to union | 2 | 2 | 16 | 2 |
| expression: AsyncBlockExpression | 2 | 2 | 37 | 2 |
| expression: RegexLiteralExpression | 2 | 2 | 165 | 1 |
| function reference without a matching static signature | 5 | 2 | 40 | 0 |
| local: narrowed read of optional as closed struct | 2 | 2 | 47 | 0 |
| newtype conversion with incompatible storage | 0 | 2 | 24 | 0 |
| operator: built-in operator over a non-primitive | 6 | 2 | 189 | 0 |
| `read of N on ISized<unknown>` | 2 | 2 | 23 | 0 |
| tuple deconstruction with dependent captures | 0 | 2 | 39 | 0 |
| access: conditional through closed class | 1 | 1 | 27 | 0 |
| access: property with accessor bodies or on an abstract | 2 | 1 | 108 | 1 |
| access: static member of a generic type no closing is known for | 1 | 1 | 2 | 1 |
| bodyless member Count | 1 | 1 | 0 | 1 |
| bodyless member Label | 1 | 1 | 0 | 1 |
| bodyless member Set_Label | 1 | 1 | 0 | 1 |
| bodyless member Tick | 1 | 1 | 0 | 1 |
| catch without a fixed function signature | 1 | 1 | 27 | 1 |
| coalescing: over closed class | 1 | 1 | 5 | 1 |
| computed default entry on Person | 0 | 1 | 141 | 0 |
| conversion without a declared body | 1 | 1 | 87 | 0 |
| conversion: AnonymousType to unknown | 1 | 1 | 34 | 0 |
| conversion: LiftedType to primitive | 1 | 1 | 1 | 0 |
| conversion: LiftedType to unknown | 1 | 1 | 1 | 0 |
| conversion: class to class | 1 | 1 | 28 | 0 |
| conversion: function to class | 1 | 1 | 27 | 0 |
| conversion: function to union | 1 | 1 | 8 | 0 |
| conversion: optional to closed class | 1 | 1 | 18 | 0 |
| conversion: optional to closed struct | 1 | 1 | 38 | 0 |
| conversion: optional to optional | 1 | 1 | 141 | 0 |
| conversion: struct to closed abstract | 1 | 1 | 12 | 0 |
| conversion: struct to optional | 0 | 1 | 2 | 1 |
| conversion: tuple to class | 1 | 1 | 28 | 0 |
| default storage of (Boolean, Byte) | 0 | 1 | 155 | 0 |
| default storage of DateTime | 0 | 1 | 155 | 0 |
| expression: AnonymousObjectExpression | 1 | 1 | 34 | 0 |
| expression: DefaultExpression | 6 | 1 | 27 | 0 |
| expression: IndexExpression | 8 | 1 | 44 | 0 |
| expression: PropertyReferenceExpression | 0 | 1 | 1 | 1 |
| function reference requiring argument adaptation | 0 | 1 | 13 | 0 |
| list pattern with a slice or optional input | 1 | 1 | 44 | 0 |
| local: narrowed read of optional as closed class | 1 | 1 | 18 | 0 |
| operator on a run-time closing | 0 | 1 | 6 | 0 |
| pattern: type test from function to function | 0 | 1 | 8 | 0 |
| `read of N on GridGet<unknown>` | 0 | 1 | 10 | 1 |
| `read of N on IResultSlot<unknown>` | 1 | 1 | 13 | 0 |
| `read of N on ITupleSlot<unknown>` | 1 | 1 | 13 | 0 |
| `read of N on IUpdatingMeter<unknown>` | 1 | 1 | 12 | 0 |
| `read of N on SlotMiddle<unknown>` | 1 | 1 | 15 | 0 |
| release: a task that was read, watched or handed on | 1 | 1 | 13 | 0 |
| type: AnonymousType | 1 | 1 | 34 | 0 |
| unresolved slot Value | 1 | 1 | 2 | 0 |

### Declaration refusals

Recorded **8** distinct declaration refusals, down from **30**. The Before column
counts matching declarations on the shared parent. Seven closings require
a release chain for elements in supplied storage.

| Construct | Before | Declarations |
| --- | ---: | ---: |
| `release of elements in supplied storage List<Faulty>` | 0 | 1 |
| `release of elements in supplied storage List<Lin>` | 0 | 1 |
| `release of elements in supplied storage List<LinS>` | 0 | 1 |
| `release of elements in supplied storage List<List<Lin>>` | 0 | 1 |
| `release of elements in supplied storage List<Void \| Lin>` | 0 | 1 |
| `release of elements in supplied storage ListʹUnrestricted<Rel>` | 0 | 1 |
| `release of elements in supplied storage ListʹUnrestricted<SharedResource>` | 0 | 1 |
| unfilled slot Apply | 0 | 1 |

### Bodies the check rejected

The check accepted every lowered body.

### Crashes

The four stages completed with no recorded crashes.

## Changes in reach

Compared by closed owner, member signature, origin and statement count,
with duplicates retained, the join adds **861 lowered bodies containing
4,260 statements**. All bodies that lowered on the base or any of the four
branches still lower. **229 bodies containing 973 statements** lower only
after the join. The [wave report](notes/wave-2.md) gives the individual
measurements. The [sample comparison](SAMPLES.md) covers the other
manifests through execution.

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
restriction. The 129 waiting members describe the lowered subgraph.
