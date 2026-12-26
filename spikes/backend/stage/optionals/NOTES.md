# Stage build: optionals and unions in the lowered form (MIST-4577)

An exploration branch. Nothing here is meant for main. It sits on the lowered-copies spike
(`spikes/backend/lowered-copies/NOTES.md`) and adds what a body needs to hold, make, test and open an optional or a
union.

**Result.** With both switches on, `samples/AllFeaturesV2` prints the same 3863 lines as before the change, and 241 more
emissions are lowered. Before, 105 bodies were kept out by an optional or a union and by nothing else. Now 11 are, and
each is named below with its reason. Two of the 11 were in reach and were not done; the other nine need something the
stage does not have yet.

Numbers were measured with .NET SDK 10.0.113 on macOS arm64. "Before" is commit `96745476f`. "After" is commit
`59b185553`; later commits on the branch add tests, probes and this report and change no compiler source.

## How to run it

```sh
MIST_SPIKE_SPECIALIZE_ALL=1 MIST_SPIKE_LOWERED_BODIES=1 MIST_SPIKE_LOWERED_REPORT=/abs/report.tsv \
  dotnet Source/Mist.CLI/bin/Debug/net10.0/<rid>/mist.dll run samples/AllFeaturesV2 --quiet
python3 spikes/backend/stage/optionals/measure.py /abs/report.tsv list   # coverage, and what optionals and unions still keep out
python3 spikes/backend/lowered-copies/measure.py /abs/report.tsv 45      # the ranking of every blocker
spikes/backend/stage/optionals/probes/run.sh                             # three small programs, lowered path against expected output
```

## Checks

| Check | Result |
|---|---|
| `AllFeaturesV2`, both switches on | exit 0, 3863 lines, identical to the output at `96745476f` |
| `AllFeaturesV2`, both switches off | identical to `samples/__baselines__/AllFeaturesV2.out` |
| `AllFeaturesV2`, lowered bodies alone | identical to the baseline |
| `AllFeaturesV2`, copies alone | identical to the both-switches output |
| Probes `present`, `in-place`, `unions` | same output on both paths; 22 of 22, 10 of 10 and 37 of 37 bodies lowered |
| `dotnet build Mist.slnx` | 0 warnings, 0 errors |
| `dotnet format Mist.slnx --verify-no-changes` | clean |
| `dotnet test Mist.slnx` | passed: 46, 935, 331 and 37968 tests in the four test assemblies, 0 failed |
| `Source/Mist/Lowering/` names `Mist.Backends` or the target language | no match |
| New thread-static field | none |

The both-switches output differs from the baseline in lines 2307 to 2310 only, as it did before this change. That
difference comes from the copy spike: four lines print the name of a copied type.

## Coverage

| | Before | After |
|---|---|---|
| Emissions lowered | 1355 of 3401 (39.8%) | 1596 of 3401 (46.9%) |
| Distinct bodies lowered (every emission) | 1092 of 2602 (42.0%) | 1196 of 2602 (46.0%) |
| Statements in those bodies | 1703 of 11541 (14.8%) | 2049 of 11541 (17.8%) |
| Bodies of 20 statements or more lowered | 6 of 110 (5.5%) | 10 of 110 (9.1%) |
| Bodies an optional or a union keeps out | 351 | 139 |
| ... and nothing else keeps out | 105 (286 statements) | 11 (29 statements) |

By member kind after: methods 828 of 2037, constructors 341 of 469, operators 27 of 38, local functions 0 of 58.

## What was added to the form

Two classes of type: `Optional` and `Union`. A union of exactly one type and the unit type is an optional; any other
union is a union. A type is of either class only when every constituent is itself a type the stage holds. Otherwise the
body is refused with the constituent's reason, for example `type: optional of enum`.

New kinds of step:

| Step | Meaning in Mist terms |
|---|---|
| `Convert Enter` | A value becomes a value of a union, as the constituent whose type the value has. |
| `Convert Take` | Reads the value a union holds, as one named constituent. It is valid only where a `Holds` test for that constituent held. |
| `Convert Spread` | A value of one union becomes a value of a wider union that has every constituent of the first. |
| `Test Holds` | Asks whether the value a union holds is of one constituent type. The question is put to the value held, not to how it entered. |
| `PayloadPlace` | The storage of what an optional holds, as a place. A member of a struct then runs on the value where it is stored and not on a copy. It is valid only where a test proved the optional holds a value. |

Kinds that were already in the form and are now produced and printed:

| Step | Meaning in Mist terms |
|---|---|
| `Constant Absent` | The absent value of an optional. |
| `Convert Present` | A value becomes a present value of an optional. |
| `Convert Unwrap` | Reads what an optional holds. It is valid only where a test proved the optional holds a value. |
| `Test IsPresent`, `Test IsAbsent` | Asks whether an optional holds a value, or holds none. |

How each construct is written with them:

- **Absent value.** `Constant Absent`.
- **A value entering an optional or a union.** One `Present` or `Enter` step, after any step that first makes the value
  the constituent's type. A `Dog` entering `Animal | string` is `Upcast` and then `Enter`.
- **`is` and `switch` over an optional.** `IsPresent` or `IsAbsent`, then `Unwrap` inside the branch where the test
  held, then whatever the rest of the pattern asks of the opened value.
- **`is` and `switch` over a union.** `Holds` for the constituent, then `Take` inside the branch. A test for a type below
  a constituent asks `Holds` first and then an ordinary type test of the taken value.
- **`??`.** A result temporary, `IsPresent` of the left side, and a branch: `Unwrap` on one side, the right side
  evaluated on the other. The right side runs only when the left is absent.
- **`??=`.** Reads the target, asks `IsAbsent`, and stores only in that branch.
- **`?.` on a member read or a call.** `IsPresent` of the receiver and a branch. The present side opens the receiver,
  reads or calls, and enters the result into the optional result; the other side stores `Constant Absent`. A struct
  receiver is reached through `PayloadPlace`, a class receiver through `Unwrap` into a temporary.
- **A local read after `??=` proved it present.** `Unwrap`, or `PayloadPlace` when a member of a struct is reached.
- **Text of an optional.** A branch: the text of the opened value, or the text `Void`.

Three answers are taken from the closed type and not from the bound node:

- The class of a type is asked after the copy's type arguments are applied, so `T | void` in a copy for `int` is an
  optional of a primitive.
- A `??` whose left side is an optional only in the generic body is lowered as the left side alone, and the report
  records the decision.
- A type test through a union that a copy collapses to one type (`T | R` with both arguments `int`) is lowered as a
  plain type test.

## Lines added

Counted with `git diff --numstat 96745476f` over the commits of this task.

| Part | Files | Added | Removed |
|---|---|---|---|
| Lowering | `Source/Mist/Lowering/` (3 new files, 8 changed) | 576 | 43 |
| Printer | `LoweredBodyPrinter.Optionals.cs` (new), `LoweredBodyPrinter.Operations.cs` | 92 | 2 |
| Gate | `LoweredBodyPath.cs` | 5 | 0 |
| Tests | `Test/Mist.Tests/Lowering/OptionalAndUnionLoweringTests.cs`, `Test/Mist.Tests/Helpers/LoweredSteps.cs` (both new) | 495 | 0 |

The additions are in new files where that was natural: `BodyLowering.Optionals.cs` (394 lines),
`TypeClasses.Composite.cs`, `Operands.Payload.cs` and `LoweredBodyPrinter.Optionals.cs`. The changed files gain
dispatch cases and optional parameters. The measuring script and the probes in this folder are not counted.

The tests are Tier 1. Each builds a bound body by hand, lowers it, and compares the lowered steps written as text. They
compile no program. There are 15: the absent value, entering an optional, entering a union (two), a type test over an
optional (two), over a union (two), a switch over a union, `??`, `??=`, `?.` on a read and on a call, a narrowed read,
and one refusal.

## Routines of the existing emitter a lowered body no longer goes through

A lowered body goes through none of `BodyEmitter`. These are the routines the existing path has for the constructs of
this task. They were found by reading its dispatch; the path of each lowered body was not traced one by one.

| Construct | Routines | File (`Source/Mist/Backends/CSharpTranspiler/Emitter/`) |
|---|---|---|
| Absent value, `??`, `??=` dispatch | the `VoidLiteralExpression`, `CoalesceExpression` and coalescing `AssignmentExpression` cases of `EmitDirectValue` | `BodyEmitter.cs` |
| `??` | `EmitCoalesce`, `EmitCoalescedView`, `EmitCoalesceTest`, `EmitFallback` | `BodyEmitter.Coalescing.cs` |
| `??`, `??=` and `?.` whose skipped side is a call that yields nothing, run as statements | `EmitCoalesce`, `EmitCoalescingAssignment`, `EmitConditionalCoalescingAssignment`, `EmitConditionalReceiver` | `ConditionalLowering.cs` |
| `?.` on a call | `EmitConditionalBranch`, `EmitConditionalValue`, `EmitAbsentCall`, `BindPresentCall` | `BodyEmitter.ConditionalCalls.cs` |
| `?.` on a property | `EmitConditionalPropertyGetter` | `BodyEmitter.ConstructionConditional.cs` |
| A value entering an optional or a union | `EmitEntering`, `EmitAbsentEntry`, `EmitOptionalUnionEntry`, `EmitNullableCarrierEntry`, `RenderExplicitUnionEntry` | `BodyEmitter.Conversions.cs` |
| `is` and type tests | `EmitIsPattern`, `EmitTypeTest` | `BodyEmitter.cs` |
| Patterns over a union | `EmitUnionNarrowing`, `EmitUnionArmPattern`, `RenderUnionCondition`, `EmitUnionConjunction`, `OpenUnionPattern` | `BodyEmitter.UnionPatterns.cs` |
| Text of an optional | `Hole` | `InterpolationEmitter.cs` |

The printer still asks the emitter's helpers how the target spells a thing: `BodyEmitter.TestedEntry`,
`UnionCarriers.Entering`, `UnionEntry.NeedsFactory`, `UnknownUnions.Carrier`, `NullableLocations.Value` and
`TypeNameEmitter`. It also asks four of them whether it can print at all: `BorrowedCarrier.PassesLoan`,
`UnionStorage.Members`, `StoredLocations.InCarrier` and `UnionCarrierEmitter.IsDeclarable`.

## What the steps could not express

1. **A parameter or an argument that is the lent storage of an optional or a union.** For a borrowed parameter whose
   optional or union holds a struct that can be lent, the existing path passes a loan of the caller's storage and not a
   value. The body then reads and writes through that loan. The form has no such parameter and no such argument, so the
   gate refuses the body (`backend: parameter that is the lent storage of an optional or a union`, 9 bodies, 4 kept out
   by it alone) and the printer refuses a call that would pass one. It needs a rule in Mist terms for when such a
   parameter is lent, a kind of parameter for it, and an argument kind that passes a place. Today that rule lives in the
   backend (`BorrowedCarrier.PassesLoan`), so the lowering cannot ask it.
2. **A union that keeps a constituent in its own storage.** `Holds` and `Take` say the right thing for it, but a member
   of the held struct must run in place, and the form has a place for what an optional holds and none for what a union
   holds. The printer refuses these unions, together with unions whose carrier shares an entry between constituents or
   asks the held object for its type (2 bodies, both kept out by it alone). It needs a place for the constituent a union
   holds, and a printer that spells `Holds` and `Take` from the carrier's entries.
3. **What an optional holds, when the optional is an automatic property.** The printer refuses `PayloadPlace` over a
   property, because the target gives no storage to run in. It needs the lowering to write the steps itself: read, open,
   call, store back. No body in the sample is kept out by this alone.

## What still keeps bodies out, and why

Eleven bodies are kept out by an optional or a union and nothing else.

| Body | Statements | Reason |
|---|---|---|
| `LendableComposites.Program.Spin`, `Read`, `Nudge`, `Twice` | 2, 3, 2, 3 | Lent storage as a parameter. Item 1 above. |
| `LendableComposites.Holder` constructor, `LendableComposites.Program.Peek` | 1, 3 | Union with a constituent in its own storage. Item 2 above. |
| `AsyncDropChaining.Countdown.Drop` | 4 | Optional of a linear or relevant value. Owned values are the other task's part of the stage. |
| `Ownership.Node` constructor | 2 | Optional of an owned value. The same. |
| `ResultFoundation.Resources.Make` | 1 | Union of a linear or relevant value. The same. |
| `ResultFoundation.Payloads.DescribeOptional`, `DescribeUnion` | 7, 1 | A type test for a whole optional or union held inside a wider union. Not reached; see below. |

The other 128 bodies that an optional or a union keeps out are also kept out by something else. Over all 139, these
are the reasons that name an optional or a union, by number of distinct bodies. One body can have several.

| Bodies | Reason |
|---|---|
| 65 | Optional or union of an owned, linear, relevant or ownership-qualified value |
| 29 | Optional or union of a generic type that stays shared, that the target supplies, or with an open argument |
| 16 | Optional of an array or span |
| 11 | Optional or union of an enum |
| 9 | Lent storage as a parameter |
| 8 | Optional or union of a function |
| 5 | Optional or union of a tuple |
| 3 | Conversion from an optional to an optional or to a type that is not known |
| 2 | `?.` through a receiver the target supplies |
| 2 | Union with a constituent in its own storage |
| 2 | A type test for a whole optional or union held inside a wider union |
| 1 each | Union of a refined type; `??` over a constructed generic; the absent value in a union wider than an optional; an optional widened into a union; a struct entering an optional in a copy closed over the unit type |

## Ranking of the remaining blockers

Over all emissions with both switches on: bodies blocked, statements in them, bodies where it is the only blocker.

```
    204   1905     9  operator: built-in operator over a non-primitive
    200   1929    17  type: refined
    183   2812    10  type: array or span
    144   2690     0  conversion: constructed generic to constructed generic
    133   1859    11  type: constructed generic the target supplies
    127   2387     4  expression: IndexExpression
    112   1564     1  type: function
     97    867     0  access: TypeResult
     94   1078     9  type: constructed generic that stays shared
     91    173     7  member: declared in a generic type that stays shared
     89   1329    17  backend: member emitted async
     89   1666     7  call: parameters of a generic without the types they were bound against
     88   1229     2  call: closing, spread or catch machinery
     86    502    15  type: linear or relevant value
     80    769    14  release: an owned value that is neither a local, an initializer nor a result
     71    404    42  expression: ResultConstructionExpression
     65   1062     0  call: function value
     64    349    27  type: relevant value
     61    884     0  type: tuple
     60   1266     0  expression: ArrayLiteralExpression
```

Before this change `type: optional` was first (266 bodies, 2525 statements, 34 as the only blocker), the type test
through a union was eighth (124 bodies) and `type: union` was tenth (97 bodies). No reason that names an optional or a
union is in the first 45 now. The largest one left is `type: optional of linear or relevant value` with 25 bodies.

## Not reached

- A type test for a whole optional or union held inside a wider union (2 bodies). The existing steps can express it: a
  `Holds` for each constituent of the tested type, and the binding rebuilt in each branch.
- The absent value in a union wider than an optional, and an optional widened into a union. `Spread` is printed only
  when both sides are unions with a carrier.
- A conversion from one optional to another, and `?.` through a receiver the target supplies.
- A binding of the unit value a union holds.
- Tests for `Spread`, for the text of an optional, and for the three answers taken from the closed type. Those are
  covered only by the probes and the sample.
- Tests of the printer. It needs the emitter's state for a compilation, so the probes and the sample are its only check.

## Defects in the existing emitter

None found in passing.
