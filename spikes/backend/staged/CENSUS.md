# Staged emitter census

MIST-4586 measured `samples/AllFeaturesV2` again on the merged branch, with
the check on every lowered body. The method is the one MIST-4585 set up: the
sample is one analyzed program, including its source project references. The
census starts with the root entry point and the non-generic declarations of
the composed user projects. Closed generic copies and Standard members still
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

Measured at code revision `a6b0a6c58`. Before the merge (MIST-4585, census
branch): 2,066 bodies reached, 1,242 lowered, 824 refused, 0 crashed; 10,224
statements reached, 2,693 lowered, 7,531 refused; 0 waiting members; 232
distinct body blockers; 535 declaration refusals.

The body coverage tables give statements in whole bodies, so a refused body
contributes its full statement count to the refused column. Standard member
keys include supplied signatures and abstract slots. A field slot is counted on
its closed owner. The type definition count collapses copies of the same
Standard definition, including the multiple array shapes.

### Body coverage

**All sizes**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 2094 | 1294 | 800 | 0 | 0 | 10300 | 2818 | 7482 | 0 | 0 |
| User | 2077 | 1287 | 790 | 0 | 0 | 10250 | 2809 | 7441 | 0 | 0 |
| Standard | 17 | 7 | 10 | 0 | 0 | 50 | 9 | 41 | 0 | 0 |

**20 or more statements**

| Scope | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All | 109 | 18 | 91 | 0 | 0 | 5307 | 788 | 4519 | 0 | 0 |
| User | 109 | 18 | 91 | 0 | 0 | 5307 | 788 | 4519 | 0 | 0 |
| Standard | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

### Standard reach

| Reached | Count |
| --- | ---: |
| Type instances | 113 |
| Distinct type definitions | 32 |
| Method and accessor keys | 31 |
| Field slots | 1 |
| Bound bodies | 17 |
| Bound statements | 50 |

Stage 4 marked **33** lowered members as waiting.

### Body blockers

Observed **240** distinct body blockers.

| Construct | Bodies blocked | Statements in those bodies | Only blocker | Meaning |
| --- | ---: | ---: | ---: | --- |
| type: refined | 155 | 2114 | 18 | A value has a type restricted by a refinement predicate. |
| type: array or span | 125 | 1623 | 3 | An array or span falls outside the admitted primitive-array shapes. |
| operator: built-in operator over a non-primitive | 106 | 1596 | 8 | A built-in operator takes an operand outside the supported primitive types. |
| type: generic construction | 86 | 1750 | 18 | The closed generic is outside the admitted concrete Mist types and primitive arrays. |
| property without a standalone getter | 67 | 1570 | 15 | The selected property's getter cannot be lowered as a separate body. |
| access: TypeResult | 64 | 817 | 0 | A member access resolves to a type where the lowering expects a value. |
| conversion: primitive to refined | 63 | 1366 | 7 | A primitive value must convert to a type with a refinement predicate. |
| expression: ArrayLiteralExpression | 57 | 1222 | 3 | A bracketed array literal supplies its elements directly. |
| expression: ResultConstructionExpression | 56 | 355 | 27 | The bound expression constructs a success or failure case of a result. |
| type: enum | 49 | 883 | 5 | A value or signature position uses an enum type. |
| expression: IndexExpression | 48 | 1216 | 2 | An indexed read falls outside the supported array element locations. |
| construction: closing, spread or context machinery | 43 | 724 | 0 | The constructor call needs dependent captures, an empty spread, or context arguments. |
| type: tuple | 41 | 1309 | 0 | A value or signature position uses a tuple type. |
| access: enum member | 40 | 818 | 0 | A member access names a declared enum variant. |
| call: local function | 39 | 741 | 5 | The selected call target is a function declared inside a body. |
| expression: FunctionReferenceExpression | 37 | 810 | 2 | A bound function reference supplies a callable value. |
| type: unknown | 35 | 853 | 0 | A value or signature position retains Mist's unknown type. |
| construction: initializer block | 34 | 632 | 9 | A construction includes a block of member initializers. |
| call: closing, spread or catch machinery | 32 | 501 | 1 | A call carries dependent captures, an empty spread, a default closing, or a catch adapter. |
| expression: ArrayCreationExpression | 31 | 331 | 7 | The bound array creation is outside the supported size-and-element form. |
| local: receiver or context binding | 31 | 267 | 0 | A local reference stands for a receiver or a value supplied by a clause. |
| assignment: target IndexExpression | 30 | 881 | 0 | An indexed assignment needs a location the current place lowering cannot represent. |
| conversion: closed class to closed class | 30 | 586 | 1 | A conversion between two closed class constructions has no supported route. |
| expression: TupleLiteralExpression | 30 | 1028 | 0 | A tuple literal must be represented as a value. |
| access: field outside the supported places | 29 | 730 | 0 | The selected field cannot be read using a supported storage location. |
| assignment: target MemberAccessExpression | 29 | 501 | 13 | A member assignment needs a location the current place lowering cannot represent. |
| expression: CastExpression | 29 | 959 | 6 | An explicit cast is outside the supported numeric conversions. |
| type: unit value | 29 | 385 | 19 | A value position requires a stored or evaluated unit value. |
| base constructor without a layout | 28 | 24 | 25 | The constructor delegates to a base whose staged field layout is unavailable. |
| member: context clause | 27 | 30 | 2 | The member declares inputs supplied by a context clause. |
| expression: ElementReadExpression | 25 | 129 | 0 | The binder represents an element supplied by an enclosing operation as a separate read. |
| expression: ResultPropagationExpression | 25 | 129 | 0 | A result propagation expression exits early when its operand is a failure. |
| missing getter body | 25 | 442 | 4 | A property read selects a getter the model gives no body for. |
| conversion: refined to primitive | 24 | 190 | 0 | A value of a refined type must convert back to its primitive. |
| type: stays open after the type arguments are applied | 24 | 697 | 0 | A type still mentions a type parameter after the closing is applied. |
| absence: in a union wider than an optional | 23 | 182 | 0 | The absence literal enters a union with more alternatives than an optional. |
| call: argument by reference | 23 | 598 | 9 | A call passes an argument by reference, output or readonly reference. |
| statement: WithBlockStatement | 23 | 532 | 3 | A `with` block supplies context values to the statements inside it. |
| pattern: type test through a union, a refinement or dependent captures | 22 | 596 | 0 | A type pattern tests through a wider union, a refined type or a dependently closed type. |
| pattern: unsupported optional | 22 | 382 | 0 | A type pattern tests an optional whose payload is outside the admitted type shapes. |

### Declaration refusals

Recorded **542** distinct declaration refusals.

| Construct | Declarations |
| --- | ---: |
| class inheritance | 44 |
| nested type | 38 |
| property Value without a standalone getter | 32 |
| owned type | 27 |
| declared operator | 25 |
| property IsSuccess without a standalone getter | 25 |
| indexer | 22 |
| extension blocks | 18 |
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

### Bodies the check rejected

The check accepted every lowered body.

### Crashes

The four stages completed with no recorded crashes.

## What changed against the census branch

I ran the census branch's compiler over the same sample and compared the two
reports body by body.

| Body outcome, before → now | Bodies | Statements |
| --- | ---: | ---: |
| Lowered → lowered | 1,240 | 2,671 |
| Refused → lowered | 45 | 139 |
| Not reached → lowered | 9 | 8 |
| Refused → refused | 779 | 7,392 |
| Not reached → refused | 19 | 68 |
| Lowered → refused | 2 | 22 |

* **Gone from the blockers.** `type: function` (95 bodies), `call: function
  value` (52), `expression: LambdaExpression` (50), `call: task or await`
  (48), `member: async` (36) and `expression: AsyncExpression` (8) no longer
  appear. `type: generic construction` fell from 140 to 86, because task and
  function types are now admitted, and `type: optional of linear or relevant
  value` from 31 to 3.
* **Risen.** `type: array or span` (108 to 125), `operator: built-in operator
  over a non-primitive` (95 to 106), `expression: ArrayLiteralExpression`
  (51 to 57) and `conversion: primitive to refined` (58 to 63) rose only
  through the 28 newly reached bodies. No body that was reached before gained
  one of them.
* **Worse.** Two bodies that lowered before are now refused,
  `Ownership.ExchangeDemo.Run()` (19 statements) and
  `StandardList.Program.Fielded()` (3), both with `release: cleanup
  synthesized from storage`. The destination branch writes the steps of each
  release into the body and refuses a type whose release must be built from
  its fields. The census branch emitted a `Release` with no steps and left
  that question open. Seven bodies that were already refused gained the same
  reason.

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
restriction. The 33 waiting members describe the lowered subgraph.
