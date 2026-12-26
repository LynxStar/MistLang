# Staged emitter census

MIST-4585 measured `samples/AllFeaturesV2` as one analyzed program, including
its source project references. The census starts with the root entry point and
the non-generic declarations of the composed user projects. Closed generic
copies and Standard members still enter through the declaration queue. This
lets the census inspect samples independently when the orchestrator's entry
body is refused.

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
The other rows record reached type instances, member keys, field slots,
declaration refusals, crashes and the stage 4 waiting count. Crash rows include
the exception and stack.

## AllFeaturesV2 results

The body coverage tables give statements in whole bodies, so a refused body
contributes its full statement count to the refused column. Standard member
keys include supplied signatures and abstract slots. A field slot is counted on
its closed owner. The type definition count collapses copies of the same
Standard definition, including the multiple array shapes.

### Body coverage

**All sizes**

| Scope | Bodies reached | Lowered | Refused | Crashed | Statements reached | Lowered | Refused | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 2066 | 1242 | 824 | 0 | 10224 | 2693 | 7531 | 0 |
| User | 2049 | 1235 | 814 | 0 | 10174 | 2684 | 7490 | 0 |
| Standard | 17 | 7 | 10 | 0 | 50 | 9 | 41 | 0 |

**20 or more statements**

| Scope | Bodies reached | Lowered | Refused | Crashed | Statements reached | Lowered | Refused | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 109 | 17 | 92 | 0 | 5307 | 758 | 4549 | 0 |
| User | 109 | 17 | 92 | 0 | 5307 | 758 | 4549 | 0 |
| Standard | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

### Standard reach

| Reached | Count |
| --- | ---: |
| Type instances | 107 |
| Distinct type definitions | 32 |
| Method and accessor keys | 29 |
| Field slots | 1 |
| Bound bodies | 17 |
| Bound statements | 50 |

Stage 4 marked **0** lowered members as waiting.

### Body blockers

Observed **232** distinct body blockers.

| Construct | Bodies blocked | Statements in those bodies | Only blocker | Meaning |
| --- | ---: | ---: | ---: | --- |
| type: refined | 155 | 2114 | 18 | A value has a type restricted by a refinement predicate. |
| type: generic construction | 140 | 2365 | 17 | The closed generic is outside the admitted concrete Mist types and primitive arrays. |
| type: array or span | 108 | 1557 | 1 | An array or span falls outside the admitted primitive-array shapes. |
| operator: built-in operator over a non-primitive | 95 | 1536 | 8 | A built-in operator takes an operand outside the supported primitive types. |
| type: function | 95 | 1662 | 1 | A value or signature position holds a function type. |
| property without a standalone getter | 67 | 1570 | 15 | The selected property's getter cannot be lowered as a separate body. |
| access: TypeResult | 63 | 785 | 0 | A member access resolves to a type where the lowering expects a value. |
| conversion: primitive to refined | 58 | 1326 | 8 | A primitive value must convert to a type with a refinement predicate. |
| expression: ResultConstructionExpression | 56 | 355 | 27 | The bound expression constructs a success or failure case of a result. |
| call: function value | 52 | 1168 | 0 | An invocation uses a function-valued expression as its callee. |
| expression: ArrayLiteralExpression | 51 | 1216 | 3 | A bracketed array literal supplies its elements directly. |
| expression: LambdaExpression | 50 | 1357 | 0 | An inline function supplies a function value. |
| type: enum | 49 | 883 | 5 | A value or signature position uses an enum type. |
| call: task or await | 48 | 926 | 0 | The invocation starts or consumes task work that requires async or await handling. |
| expression: IndexExpression | 48 | 1216 | 2 | An indexed read falls outside the supported array element locations. |
| construction: closing, spread or context machinery | 43 | 724 | 0 | The constructor call needs dependent captures, an empty spread, or context arguments. |
| type: tuple | 41 | 1309 | 0 | A value or signature position uses a tuple type. |
| access: enum member | 40 | 818 | 0 | A member access names a declared enum variant. |
| call: local function | 39 | 741 | 3 | The selected call target is a function declared inside a body. |
| expression: FunctionReferenceExpression | 37 | 810 | 0 | A bound function reference supplies a callable value. |
| member: async | 36 | 166 | 0 | The member is declared with the async modifier. |
| type: unknown | 35 | 853 | 0 | A value or signature position retains Mist's unknown type. |
| construction: initializer block | 34 | 632 | 8 | A construction includes a block of member initializers. |
| absence: in a union wider than an optional | 32 | 237 | 0 | The absence literal enters a union with more alternatives than an optional. |
| call: closing, spread or catch machinery | 32 | 501 | 1 | A call carries dependent captures, an empty spread, a default closing, or a catch adapter. |
| local: receiver or context binding | 31 | 267 | 0 | A local reference stands for a receiver or a value supplied by a clause. |
| type: optional of linear or relevant value | 31 | 205 | 0 | The payload of an optional must obey linear or relevant ownership rules. |
| assignment: target IndexExpression | 30 | 881 | 0 | An indexed assignment needs a location the current place lowering cannot represent. |
| expression: TupleLiteralExpression | 30 | 1028 | 0 | A tuple literal must be represented as a value. |
| access: field outside the supported places | 29 | 730 | 0 | The selected field cannot be read using a supported storage location. |
| assignment: target MemberAccessExpression | 29 | 501 | 13 | A member assignment needs a location the current place lowering cannot represent. |
| expression: ArrayCreationExpression | 29 | 329 | 5 | The bound array creation is outside the supported size-and-element form. |
| expression: CastExpression | 29 | 959 | 6 | An explicit cast is outside the supported numeric conversions. |
| pattern: unsupported optional | 29 | 466 | 0 | A type pattern tests an optional whose payload is outside the admitted type shapes. |
| type: unit value | 29 | 385 | 19 | A value position requires a stored or evaluated unit value. |
| base constructor without a layout | 28 | 24 | 25 | The constructor delegates to a base whose staged field layout is unavailable. |
| conversion: closed class to closed class | 27 | 530 | 0 | A conversion between two closed class constructions has no supported route. |
| member: context clause | 27 | 30 | 2 | The member declares inputs supplied by a context clause. |
| expression: ElementReadExpression | 25 | 129 | 0 | The binder represents an element supplied by an enclosing operation as a separate read. |
| expression: ResultPropagationExpression | 25 | 129 | 0 | A result propagation expression exits early when its operand is a failure. |

### Declaration refusals

Recorded **535** distinct declaration refusals.

| Construct | Declarations |
| --- | ---: |
| class inheritance | 44 |
| nested type | 38 |
| property Value without a standalone getter | 32 |
| owned type | 27 |
| declared operator | 25 |
| property IsSuccess without a standalone getter | 25 |
| extension blocks | 18 |
| indexer | 17 |
| property Name without a standalone getter | 7 |
| abstract conformance IMeter<2> | 5 |
| declaration EnumType Mode | 5 |
| property Second without a standalone getter | 4 |
| declaration EnumType Direction | 3 |
| property Label without a standalone getter | 3 |
| property Spare without a standalone getter | 3 |
| property Y without a standalone getter | 3 |
| property label without a standalone getter | 3 |
| ref struct | 3 |
| static or generic slot | 3 |
| abstract conformance Holder<Int32> | 2 |
| abstract conformance IEnumerator<Int32> | 2 |
| abstract conformance ISiblingSlot<1> | 2 |
| abstract conformance IUpdatingMeter<2> | 2 |
| abstract conformance Named<Int32> | 2 |
| abstract conformance Named<String> | 2 |
| abstract conformance Sized<1> | 2 |
| abstract conformance Transformable<Widget> | 2 |
| declaration EnumType Corner | 2 |
| declaration EnumType Door | 2 |
| declaration EnumType HttpStatus | 2 |
| declaration EnumType LogLevel | 2 |
| declaration EnumType Permission | 2 |
| declaration EnumType Priority | 2 |
| declaration TypeAlias IntBox | 2 |
| declaration TypeAlias Level | 2 |
| declaration TypeAlias NonNegative | 2 |
| declaration TypeAlias Outcome | 2 |
| declaration TypeAlias PositiveInt | 2 |
| declaration TypeAlias Slot | 2 |
| open method op_Multiply | 2 |

### Crashes

The four stages completed with no recorded crashes.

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
restriction. Zero waiting members describes the lowered subgraph.

## Addition for the stage contracts

Document `MIST_STAGED_CENSUS=<path>` on `mist build --pipeline staged`.
It measures the composed program through stage 4, records body and
declaration refusals, and discards reach from failed bodies. Further stages
run only for normal staged emission. A normal staged build still stops at
the first refusal and reports one `MIST0736`.
