# Staged emitter census

MIST-4590 measured `samples/AllFeaturesV2` again after merging the three
hard cases (MIST-4587 run-time values, MIST-4588 owned types and construction
tracking, MIST-4589 evaluation order), with the check on every lowered body.
The method is the one MIST-4585 set up: the sample is one analyzed program,
including its source project references. The census starts with the root
entry point and the non-generic declarations of the composed user projects.
Closed generic copies and Standard members still enter through the
declaration queue. This lets the census inspect samples independently when
the orchestrator's entry body is refused.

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

Measured at code revision `787791bc8`. "Before" is the MIST-4586 measurement
at `a6b0a6c58`, which the compiler at `6aa37229a` reproduces exactly.

| | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Waiting members | Body blockers | Declaration refusals |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Before (MIST-4586) | 2,094 | 1,294 | 800 | 0 | 0 | 10,300 | 2,818 | 7,482 | 33 | 240 | 542 |
| Now (MIST-4590) | 2,148 | 1,491 | 657 | 0 | 0 | 10,436 | 3,486 | 6,950 | 35 | 290 | 344 |

69% of the reached bodies lower now, against 62% before, and 33% of the
reached statements, against 27%.

The body coverage tables give statements in whole bodies, so a refused body
contributes its full statement count to the refused column. Standard member
keys include supplied signatures and abstract slots. A field slot is counted on
its closed owner. The type definition count collapses copies of the same
Standard definition, including the multiple array shapes.

### Body coverage

**All sizes**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 2148 | 1491 | 657 | 0 | 0 | 10436 | 3486 | 6950 | 0 | 0 |
| User | 2128 | 1482 | 646 | 0 | 0 | 10378 | 3471 | 6907 | 0 | 0 |
| Standard | 20 | 9 | 11 | 0 | 0 | 58 | 15 | 43 | 0 | 0 |
| All, before | 2094 | 1294 | 800 | 0 | 0 | 10300 | 2818 | 7482 | 0 | 0 |

**20 or more statements**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 110 | 22 | 88 | 0 | 0 | 5347 | 979 | 4368 | 0 | 0 |
| User | 110 | 22 | 88 | 0 | 0 | 5347 | 979 | 4368 | 0 | 0 |
| Standard | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| All, before | 109 | 18 | 91 | 0 | 0 | 5307 | 788 | 4519 | 0 | 0 |

### Standard reach

| Reached | Count | Before |
| --- | ---: | ---: |
| Type instances | 156 | 113 |
| Distinct type definitions | 33 | 32 |
| Method and accessor keys | 41 | 31 |
| Field slots | 1 | 1 |
| Bound bodies | 20 | 17 |
| Bound statements | 58 | 50 |

Stage 4 marked **35** lowered members as waiting, 33 before.

### Body blockers

Observed **290** distinct body blockers, 240 before. The count rose because
bodies that stopped at one coarse refusal before (`type: refined`,
`type: tuple`) now get further and stop at a more specific one. "Before" is
the number of bodies the same construct blocked in the MIST-4586 census.

| Construct | Bodies blocked | Before | Statements in those bodies | Only blocker | Meaning |
| --- | ---: | ---: | ---: | ---: | --- |
| type: array or span | 114 | 125 | 1095 | 54 | An array or span falls outside the admitted primitive-array shapes. |
| type: generic construction | 89 | 86 | 1803 | 20 | The closed generic is outside the admitted concrete Mist types and primitive arrays. |
| property without a standalone getter | 68 | 67 | 1610 | 15 | The selected property's getter cannot be lowered as a separate body. |
| expression: ResultConstructionExpression | 57 | 56 | 358 | 28 | The bound expression constructs a success or failure case of a result. |
| type: enum | 49 | 49 | 883 | 5 | A value or signature position uses an enum type. |
| access: enum member | 40 | 40 | 818 | 0 | A member access names a declared enum variant. |
| type: unknown | 36 | 35 | 893 | 0 | A value or signature position retains Mist's unknown type. |
| construction: initializer block | 35 | 34 | 645 | 9 | A construction includes a block of member initializers. |
| indexer without a standalone getter | 35 | 0 | 894 | 1 | An indexed read selects an indexer whose getter cannot be lowered as a separate body. |
| local: receiver or context binding | 31 | 31 | 267 | 0 | A local reference stands for a receiver or a value supplied by a clause. |
| assignment: target MemberAccessExpression | 29 | 29 | 501 | 13 | A member assignment needs a location the current place lowering cannot represent. |
| base constructor without a layout | 28 | 28 | 24 | 26 | The constructor delegates to a base whose staged field layout is unavailable. |
| member: context clause | 27 | 27 | 30 | 2 | The member declares inputs supplied by a context clause. |
| call: local function | 25 | 39 | 673 | 4 | The selected call target is a function declared inside a body. |
| expression: ElementReadExpression | 25 | 25 | 129 | 0 | The binder represents an element supplied by an enclosing operation as a separate read. |
| expression: ResultPropagationExpression | 25 | 25 | 129 | 0 | A result propagation expression exits early when its operand is a failure. |
| missing getter body | 25 | 25 | 442 | 8 | A property read selects a getter the model gives no body for. |
| type: stays open after the type arguments are applied | 25 | 24 | 746 | 0 | A type still mentions a type parameter after the closing is applied. |
| absence: in a union wider than an optional | 24 | 23 | 183 | 0 | The absence literal enters a union with more alternatives than an optional. |
| pattern: unsupported optional | 24 | 22 | 410 | 0 | A type pattern tests an optional whose payload is outside the admitted type shapes. |
| statement: WithBlockStatement | 23 | 23 | 532 | 4 | A `with` block supplies context values to the statements inside it. |
| operator: built-in operator over a non-primitive | 22 | 106 | 648 | 0 | A built-in operator takes an operand outside the supported primitive types. |
| pattern: type test through a union, a refinement or dependent captures | 22 | 22 | 596 | 5 | A type pattern tests through a wider union, a refined type or a dependently closed type. |
| assignment: target IndexExpression | 21 | 30 | 581 | 0 | An indexed assignment needs a location the current place lowering cannot represent. |
| conversion: closed struct to closed struct | 21 | 16 | 659 | 3 | A conversion between two closed struct constructions has no supported route. |
| foreach over a non-array or converted element | 21 | 21 | 501 | 5 | A loop walks something other than an array, or converts each element. |
| construction: of a type parameter, whose constructor was chosen for the constraint and not for the closed type | 20 | 20 | 21 | 20 | `new T()` picked its constructor from the constraint, which the closed type need not have. |
| expression: CastExpression | 18 | 29 | 546 | 3 | An explicit cast is outside the supported numeric conversions. |
| type: optional of ownership-qualified | 18 | 15 | 86 | 0 | An optional wraps a type written with an ownership qualifier. |
| expression: DefaultExpression | 17 | 20 | 320 | 0 | A `default` of a type outside the admitted defaults. |
| call: spread, variadic or defaulted arguments | 15 | 15 | 432 | 2 | A call spreads an argument, fills a variadic parameter or leaves a default to the callee. |
| call: context clause | 14 | 14 | 291 | 0 | The call supplies inputs through a context clause. |
| conversion: closed class to closed class | 13 | 30 | 369 | 1 | A conversion between two closed class constructions has no supported route. |
| pattern: type test from unknown to closed class | 13 | 12 | 432 | 0 | A type pattern tests a value of Mist's unknown type against a closed class. |
| pattern: unsupported union | 13 | 13 | 266 | 0 | A pattern tests a union outside the admitted shapes. |
| access: dependent captures | 12 | 12 | 175 | 1 | A member access carries values captured for a dependent slot. |
| assignment: target PropertyReferenceExpression | 11 | 11 | 63 | 6 | An assignment to a property needs a location the current place lowering cannot represent. |
| expression: StackallocExpression | 11 | 14 | 256 | 1 | A stack allocation outside the admitted span of primitives. |
| conversion without a declared body | 9 | 0 | 433 | 3 | A declared conversion whose operator has no body to lower. |
| type: optional of enum | 9 | 9 | 230 | 0 | An optional wraps an enum type. |

### Declaration refusals

Recorded **344** distinct declaration refusals, 542 before.

| Construct | Declarations | Before |
| --- | ---: | ---: |
| class inheritance | 40 | 44 |
| nested type | 38 | 38 |
| extension blocks | 18 | 18 |
| indexer | 13 | 22 |
| declared operator | 12 | 25 |
| property Name without a standalone getter | 7 | 7 |
| property Value without a standalone getter | 7 | 32 |
| abstract conformance IMeter<2> | 5 | 5 |
| declaration EnumType Mode | 5 | 5 |
| property Second without a standalone getter | 4 | 4 |
| declaration EnumType Direction | 3 | 3 |
| property Label without a standalone getter | 3 | 3 |
| property Spare without a standalone getter | 3 | 3 |
| property Y without a standalone getter | 3 | 3 |
| property label without a standalone getter | 3 | 3 |
| ref struct | 3 | 3 |
| static or generic slot | 3 | 3 |
| abstract conformance Holder<Int32> | 2 | 2 |
| abstract conformance IEnumerator<Int32> | 2 | 2 |
| abstract conformance ISiblingSlot<1> | 2 | 2 |
| abstract conformance IUpdatingMeter<2> | 2 | 2 |
| abstract conformance Named<Int32> | 2 | 2 |
| abstract conformance Named<String> | 2 | 2 |
| abstract conformance Sized<1> | 2 | 2 |
| abstract conformance Transformable<Widget> | 2 | 2 |
| declaration EnumType Corner | 2 | 2 |
| declaration EnumType Door | 2 | 2 |
| declaration EnumType HttpStatus | 2 | 2 |
| declaration EnumType LogLevel | 2 | 2 |
| declaration EnumType Permission | 2 | 2 |
| declaration EnumType Priority | 2 | 2 |
| open method op_Multiply | 2 | 2 |
| property Level without a standalone getter | 2 | 2 |
| property Mode without a standalone getter | 2 | 2 |
| property Number without a standalone getter | 2 | 2 |
| property Scale without a standalone getter | 2 | 2 |
| property Score without a standalone getter | 2 | 2 |
| property Stored without a standalone getter | 2 | 2 |
| property X without a standalone getter | 2 | 2 |
| property keeper without a standalone getter | 2 | 2 |

### Bodies the check rejected

The check accepted every lowered body.

The first run on the merged branch rejected one body,
`RuntimeDependentValues.ClosingOperations.OwnSlot()`: `rule 4 (no open
type): an argument in Declare of t5 mentions the open type Array<Int32, N>`.
The MIST-4587 branch rejects the same body on its own. A method group on a
closed generic receiver passed its arguments at the callee's open parameter
type. Fixed in `BodyLowering.Deferred.cs`; the body lowers now.

### Crashes

The four stages completed with no recorded crashes.

## What changed against the previous census

I ran the compiler of `6aa37229a` and of each of the three branches over the
same sample and compared the reports body by body.

| Body outcome, before → now | Bodies | Statements |
| --- | ---: | ---: |
| Lowered → lowered | 1,294 | 2,818 |
| Refused → lowered | 157 | 612 |
| Not reached → lowered | 40 | 56 |
| Refused → refused | 640 | 6,861 |
| Not reached → refused | 17 | 89 |
| Refused → not reached | 3 | 9 |
| Lowered → refused | 0 | 0 |

Each branch alone, and the merge:

| Compiler | Bodies reached | Lowered | Refused | Rejected | Statements lowered | Waiting | Body blockers | Declaration refusals |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `6aa37229a` | 2,094 | 1,294 | 800 | 0 | 2,818 | 33 | 240 | 542 |
| MIST-4587, run-time values | 2,124 | 1,461 | 662 | 1 | 3,373 | 35 | 331 | 447 |
| MIST-4588, construction | 2,100 | 1,298 | 802 | 0 | 2,840 | 33 | 239 | 515 |
| MIST-4589, order | 2,104 | 1,321 | 783 | 0 | 2,902 | 33 | 242 | 456 |
| Merged | 2,148 | 1,491 | 657 | 0 | 3,486 | 35 | 290 | 344 |

* **Nothing was lost.** No body that lowered before the merges, or on any of
  the three branches, is refused now.
* **Ten bodies lower only on the merged branch**, 47 statements. The largest
  is `QualifiedArrayStorage.Program.RunDemo()` with 29: it needed the
  refinement handling of MIST-4587 and the release made from storage of
  MIST-4588, and each branch alone refused it for what the other supplies.
* **Gone from the blockers.** `type: refined` (155 bodies), `access:
  TypeResult` (64), `conversion: primitive to refined` (63), `expression:
  ArrayLiteralExpression` (57), `type: tuple` (41), `expression:
  FunctionReferenceExpression` (37), `call: closing, spread or catch
  machinery` (32), `expression: TupleLiteralExpression` (30), `conversion:
  refined to primitive` (24), `call: argument by reference` (23),
  `parameter: by reference` (20) and `release: cleanup synthesized from
  storage` (9) no longer appear.
* **Fallen.** `operator: built-in operator over a non-primitive` from 106 to
  22, `expression: IndexExpression` from 48 to 7, `construction: closing,
  spread or context machinery` from 43 to 8, `expression:
  ArrayCreationExpression` from 31 to 3, `type: unit value` from 29 to 6,
  `conversion: closed class to closed class` from 30 to 13.
* **New or risen.** `indexer without a standalone getter` (35) and
  `conversion without a declared body` (9) are new names. All but one of
  those bodies were refused before under another name, such as `expression:
  IndexExpression` or `expression: CastExpression`. `conversion: closed
  struct to closed struct` rose from 16 to 21 in the same way: all 21 bodies
  were refused before.
* **Declarations.** `owned type` (27) and `property IsSuccess without a
  standalone getter` (25) are gone. `property Value without a standalone
  getter` fell from 32 to 7, `declared operator` from 25 to 12, `indexer`
  from 22 to 13 and `class inheritance` from 44 to 40.

A refined type is lowered as its base type. That is sound only because the
analysis gate has already refused a value that is not proven to meet the
refinement (MIST0272), and because a test against a refinement is still
refused by name (`pattern: type test through a union, a refinement or
dependent captures`, 22 bodies).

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
restriction. The 35 waiting members describe the lowered subgraph.
