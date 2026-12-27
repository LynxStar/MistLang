# Staged emitter census

The first wave joins arrays, enums, properties and declarations.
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
python3 spikes/backend/staged/measure.py TestResults/staged-census/all.tsv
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
| Before `8663bd457` | 2,148 | 1,486 | 662 | 0 | 0 | 10,436 | 3,473 | 6,963 | 71 | 291 | 344 |
| Joined `63b555ea4` | 2,680 | 2,186 | 494 | 0 | 0 | 11,601 | 6,196 | 5,405 | 91 | 221 | 30 |

Body coverage rose from 69% to 82% and statement coverage from 33% to
53%. Of the same 110 bodies with at least 20 statements, 44 now lower
against 22 before. Their lowered statement count rose from 979 to 2,019.

The body tables count all statements in a refused body as refused.
Standard member keys include supplied signatures and abstract slots.
A field slot counts on its closed owner. Distinct definitions group all
copies of the same Standard definition, including array shapes.

### Body coverage

**All sizes**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 2680 | 2186 | 494 | 0 | 0 | 11601 | 6196 | 5405 | 0 | 0 |
| User | 2656 | 2174 | 482 | 0 | 0 | 11529 | 6176 | 5353 | 0 | 0 |
| Standard | 24 | 12 | 12 | 0 | 0 | 72 | 20 | 52 | 0 | 0 |

**20 or more statements**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 110 | 44 | 66 | 0 | 0 | 5347 | 2019 | 3328 | 0 | 0 |
| User | 110 | 44 | 66 | 0 | 0 | 5347 | 2019 | 3328 | 0 | 0 |
| Standard | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

### Standard reach

| Reached | Count |
| --- | ---: |
| Type instances | 286 |
| Distinct type definitions | 40 |
| Method and accessor keys | 98 |
| Field slots | 4 |
| Bound bodies | 24 |
| Bound statements | 72 |

Stage 4 marked **91** lowered members as waiting.

### Body blockers

Observed **221** distinct body blockers, down from **291**. The table
shows the 40 most frequent by body count. Before counts bodies at the
base revision. Statements and sole blockers refer to the joined emitter.
The [wave report](notes/wave-1.md) ranks the ten largest by statements.

| Construct | Bodies blocked | Before | Statements in those bodies | Only blocker |
| --- | ---: | ---: | ---: | ---: |
| type: generic construction | 61 | 89 | 1042 | 39 |
| expression: ResultConstructionExpression | 60 | 57 | 371 | 29 |
| type: unknown | 36 | 36 | 893 | 0 |
| local: receiver or context binding | 32 | 31 | 268 | 0 |
| expression: ElementReadExpression | 28 | 25 | 142 | 0 |
| expression: ResultPropagationExpression | 28 | 25 | 142 | 0 |
| member: context clause | 28 | 27 | 31 | 2 |
| statement: WithBlockStatement | 23 | 23 | 532 | 4 |
| construction: of a type parameter, whose constructor was chosen for the constraint and not for the closed type | 22 | 20 | 23 | 22 |
| pattern: type test through a union, a refinement or dependent captures | 22 | 22 | 596 | 5 |
| call: returns a reference or a loan | 19 | 4 | 125 | 3 |
| type: optional of ownership-qualified | 18 | 18 | 86 | 2 |
| call: spread, variadic or defaulted arguments | 17 | 15 | 438 | 6 |
| pattern: unsupported optional | 17 | 24 | 113 | 0 |
| absence: in a union wider than an optional | 16 | 24 | 140 | 1 |
| conversion: closed struct to closed struct | 16 | 21 | 379 | 2 |
| call: additional captures on FromSource | 15 | 0 | 90 | 0 |
| call: context clause | 14 | 14 | 291 | 0 |
| pattern: type test from unknown to closed class | 14 | 13 | 445 | 0 |
| call: local function | 13 | 25 | 184 | 4 |
| conversion: closed class to closed class | 13 | 13 | 306 | 4 |
| expression: CastExpression | 13 | 18 | 289 | 3 |
| access: dependent captures | 12 | 12 | 175 | 1 |
| expression: ThisExpression | 10 | 8 | 46 | 4 |
| newtype conversion with non-field storage | 10 | 0 | 0 | 10 |
| expression: FieldReferenceExpression | 9 | 7 | 39 | 3 |
| type: optional of owned value | 9 | 8 | 45 | 1 |
| call: instance member without a receiver | 8 | 8 | 38 | 2 |
| expression: IndexExpression | 8 | 7 | 140 | 5 |
| call: through a value that is not a function | 7 | 2 | 81 | 5 |
| expression: AsExpression | 7 | 7 | 156 | 1 |
| pattern: type test for a non-constituent | 7 | 7 | 121 | 2 |
| statement: TupleDeconstructionStatement | 7 | 7 | 228 | 1 |
| type: union of linear or relevant value | 7 | 7 | 87 | 1 |
| access: field outside the supported places | 6 | 6 | 180 | 0 |
| bodyless member Clone | 6 | 6 | 0 | 6 |
| call: member of a constraint through a type parameter | 6 | 3 | 6 | 6 |
| construction: closing, spread or context machinery | 6 | 8 | 250 | 1 |
| declaration: dependent captures | 6 | 6 | 104 | 1 |
| expression: CloneExpression | 6 | 6 | 20 | 4 |

### Declaration refusals

Recorded **30** distinct declaration refusals, down from **344**.
All remaining reasons are shown. Before counts declarations at the base
revision. A newly reached declaration can add a refusal.

| Construct | Declarations | Before |
| --- | ---: | ---: |
| supplied generic method Empty | 5 | 0 |
| supplied generic method FirstOrDefault | 5 | 0 |
| supplied generic method Sort | 5 | 0 |
| supplied generic method GetValues | 2 | 0 |
| supplied generic method SizeOf | 2 | 0 |
| abstract conformance IComparable<ClearingItem> | 1 | 1 |
| abstract conformance IComparable<UnreadableItem> | 1 | 1 |
| abstract conformance IDisposable | 1 | 1 |
| base Branch | 1 | 0 |
| base List<Faulty> | 1 | 0 |
| base ListʹOwnedʹUnrestricted<Int32> | 1 | 0 |
| base ListʹUnrestricted<Branch> | 1 | 0 |
| base ListʹUnrestricted<Rel> | 1 | 0 |
| inherited field initializer on BaseTag<unknown> | 1 | 1 |
| inherited field initializer on ConstantTag<15> | 1 | 1 |
| supplied generic method Exchange | 1 | 0 |

### Bodies the check rejected

The check accepted every lowered body.

### Crashes

The four stages completed with no recorded crashes.

## Changes in reach

Comparing occurrences by closed owner, signature, origin and statement
count, 711 additional bodies lower (2,734 statements). Eleven previously
lowered one-statement bodies no longer appear on their derived owners.
Ten use the declaring base class directly. `StandardList.Leaf.Drop`
sits behind a missing base layout. No previously lowered body appears
as refused. The net gain is **700 bodies and 2,723 statements**.

Of those now lowered, 153 bodies with 661 statements appear in none of
the four separate sets of lowered bodies. The [wave report](notes/wave-1.md)
gives the branch measurements and the [sample comparison](SAMPLES.md)
covers all other manifests through execution.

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
restriction. The 91 waiting members describe the lowered subgraph.
