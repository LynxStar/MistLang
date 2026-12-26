# Lowered method bodies (MIST-4560)

A spike. Nothing here is meant for main. It tests one claim: if a step between analysis and emission rewrites each body
so that evaluation order, temporaries, storage, releases and suspension are written out, then printing a body as C# is a
small direct job with no side channels and no cases by position, and that step needs to know nothing about C#.

All three milestones were reached for a subset of the language. The numbers below say how large that subset is in
`samples/AllFeaturesV2`, and the last section says what the claim looks like after trying it.

## Where things are

| Path | What |
|---|---|
| `Source/Mist/Lowering/` | The lowered form and the lowering. No reference to `Mist.Backends`, no C# wording. |
| `Source/Mist/Backends/CSharpTranspiler/LoweredBodies/` | The C# printer, and `LoweredBodyPath`, which gates and measures. |
| `Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs` | One added `if` at the top of `EmitMethodBody`. |
| `Source/Mist/ProgramAnalysis/Flow/FlowGraphs.cs` | One added accessor, `WellKnown`, see "Design decisions". |
| `spikes/backend/lowered-bodies/measure.py` | Summarises a report file: shares and ranked blockers. |
| `spikes/backend/lowered-bodies/linecount.py` | Lines of code by construct group, new path beside the existing one. |
| `spikes/backend/lowered-bodies/probes/m2`, `m3` | Two small programs for the pattern and release forms, each with its expected output. |

## How to run it

The path is off unless `MIST_SPIKE_LOWERED_BODIES=1`. With it off the compiler behaves as before.

| Variable | Meaning |
|---|---|
| `MIST_SPIKE_LOWERED_BODIES=1` | Lower and print every eligible body. Every other body goes to `BodyEmitter` whole. |
| `MIST_SPIKE_LOWERED_MILESTONE=1\|2\|3` | The last milestone to apply. Default 3. |
| `MIST_SPIKE_LOWERED_REPORT=<file>` | One tab-separated line per emitted body: type, member, body offset, kind, statements, outcome, number, reasons, release statements. |
| `MIST_SPIKE_LOWERED_RANGE=<from>-<to>` | Lower only the eligible bodies numbered in that range. For bisecting an output difference. |

```sh
MIST_SPIKE_LOWERED_BODIES=1 MIST_SPIKE_LOWERED_REPORT=/abs/report.tsv \
  dotnet Source/Mist.CLI/bin/Debug/net10.0/<rid>/mist.dll run samples/AllFeaturesV2 --quiet
python3 spikes/backend/lowered-bodies/measure.py /abs/report.tsv 30
python3 spikes/backend/lowered-bodies/linecount.py
```

## The node set

Three kinds of thing: operands, operations and statements. Every node keeps the bound node it came from (`Origin`).

**Operands** are already evaluated. Using one runs nothing.

| Node | Meaning |
|---|---|
| `Constant` | A literal value, source text of a string, the unit value, or absence. |
| `LocalValue` | The value a local holds now. |
| `Place` | Storage, not a value: `LocalPlace`, `MemberPlace` (field or automatic property of a holder), `StaticPlace`, `ElementPlace` (holder and an evaluated index). |

A `MemberPlace` on a value type has a place as its holder, so it is the same storage. On a reference type its holder is
the evaluated reference. `ElementPlace` is defined but no lowering produces it yet.

**Operations** compute one value from operands. Each appears only as the initial value of a `Declare` or in an
`Evaluate`.

| Node | Meaning |
|---|---|
| `Copy` | The operand itself. |
| `Read` | The value in a place. |
| `UnaryOperation`, `BinaryOperation` | A built-in operator over primitives. `Concatenate` joins two texts. |
| `Call` | A resolved method, an optional receiver operand, and arguments that each state how they are passed (`Value`, `Reference`, `Output`, `ReadonlyReference`). |
| `GetProperty` | A run of a getter. |
| `Construct` | A new instance from a resolved constructor. |
| `Convert` | `Widen`, `Upcast`, `Narrow`, `Present`, `Unwrap`, `Retype`, `Number`, `Text`. |
| `Clone` | An independent copy of an owned value. Defined, not produced yet. |
| `Test` | `IsType`, `IsPresent`, `IsAbsent`. Answers a boolean. |

**Statements**

| Node | Meaning |
|---|---|
| `LoweredBlock` | Statements in order. Bounds the life of what it declares. |
| `Declare` | A new local, with its value or without. A temporary is a `Declare` like any other. |
| `Store` | Write an operand to a place. |
| `Evaluate` | Run an operation for what it does. |
| `Branch` | Condition operand, then-block, optional else-block. |
| `Loop` | Runs its block until a `Break`. |
| `Break`, `Continue`, `Return` | As named. |
| `Release` | End the life of what a local holds. |
| `Suspend` | Wait for started work. Defined, not produced: async bodies are not eligible. |
| `Unreachable` | Control never arrives here. Added in M2 for the end of a switch whose arms the analysis proved complete. |

How the surface forms map onto these:

| Source form | Lowered as |
|---|---|
| `a and b`, `a or b` | A boolean temporary declared empty, a `Branch` on `a`, one `Store` to the temporary in each arm. `b` is lowered inside its arm. |
| `while`, `for` | `Loop` whose block starts with `Branch(condition, {}, {Break})`. A `for` step is the last statement of the loop block. |
| `x op= y`, increments | The target's place found once, `Read`, `BinaryOperation`, `Store`. |
| `$"a{x}b"` | `Convert(Text)` per hole, then `BinaryOperation(Concatenate)` folded left to right. |
| `x is P` | The tests and stores of P, giving a boolean operand. |
| `x switch { ... }` | A result temporary, then nested `Branch`es, one per arm in order, and `Unreachable` after the last. |
| Owned local leaving scope | `Release` statements at the end of its block and before each `Return` or `Break` that leaves the block. |

Conditional expressions, coalescing, conditional access, foreach, with blocks and result propagation have a known mapping
onto the same forms but were not written; bodies that use them are refused and counted.

## Design decisions and the reasons

1. **Field reads always go to a temporary.** A local read stays an operand, a field read becomes
   `Declare t = Read(place)`. Something evaluated later may write the field, and a temporary fixes the value at the point
   of evaluation without the lowering having to prove anything about aliasing.

2. **A local read is copied only when it has to be.** `f(x, x = 3)` must pass the old `x`. The lowering keeps a clock
   and the time of the last write to each local. When the operands of one operation are settled, an operand that reads a
   local written since it was evaluated gets a temporary inserted at the point where it was evaluated (`Mark`, `Settle`
   in `BodyLowering.cs`). The alternative, a temporary for every local read, doubles the size of the output for no gain.

3. **Refusals are collected, not thrown.** The lowering walks the whole body and names every construct it does not
   handle. That is what makes the blocker ranking possible: a body with six blockers shows all six.

4. **Types the lowering does not class are refused by kind.** `TypeClasses` gives each type one of unit, primitive,
   reference, value, or a refusal such as `type: optional`. Anything a body mentions, as a local, a parameter, a
   receiver, a result or a value in between, must be classed.

5. **A parameter the body never mentions is not checked** when it is an array or span that owns nothing. This lets
   `Main(string[] args)` through. The lowering has nothing to do for such a parameter, and the signature is printed by
   existing code.

6. **Pattern bindings are declared just before the statement that contains the pattern.** The test that fills a binding
   may sit inside a branch that short-circuit lowering made, and the statement's own branches read the binding. One
   declaration ahead of the statement is visible to all of them. It is inserted after the statement has been lowered,
   when no operand still counts positions in that block.

7. **A switch subject and an `is` subject are fixed in a temporary** when they are a read of a declared local. A guard
   between two arms may write that local, and the later arms must still test the first value.

8. **A tuple written in place as a subject never becomes a tuple.** `(a, b) switch { (0, var s) => ... }` lowers each
   element once and matches each element pattern against its element. This reaches the common positional form without
   tuple types. A tuple held in a variable still needs them.

9. **The type of a test's answer has to be handed in.** No bound node of `x switch { 1 => "a", var _ => "b" }` carries
   the boolean type, and after binding nothing resolves a well-known type without the resolver. `LoweringFacts.Truth`
   carries it, read through a new accessor `FlowGraphs.WellKnown`. A real implementation needs a table of well-known
   types that is available after binding.

10. **`Unreachable` exists** because structured control flow needs something at the end of a switch whose arms are
    complete. Without it the result temporary has a path on which it is never assigned.

11. **Releases are placed by the lowering, decided by Stage 5.** For each owned local the lowering asks
    `LifetimePlan.ReleaseOf(declaration)`. `None` means nothing to do: the local gives its value away on every path, or
    its type is not released at scope exit. `AtExit` means the block that declares it releases it on every way out.
    `Guarded` is refused. The lowering keeps a stack of blocks being filled with the locals each must release.

12. **An owned value may only be a local, an initializer or a returned value.** Anything else, such as an owned
    temporary passed straight to a call, is refused, because nothing in the lowered body would say who releases it.

13. **The fallback is all or nothing per body.** The printer writes into a fork of the writer and the text is appended
    only when neither the lowering nor the printer refused anything.

14. **The printer may refuse too.** The existing backend diverts many calls, constructions and member accesses to
    another spelling. The printer asks the same predicates the existing emitter asks and refuses when one applies. See
    "What the new path read".

## Eligibility

A body takes the lowered path when all of these hold.

- The member is not async, not generic, not in a generic type, not an extension-block member, not a local function, not
  declared on an abstract, not a static constructor, does not return a reference, has no context clause, no by-reference
  or variadic parameter.
- Every type it mentions is classed: primitives except regular expressions, and non-generic classes, structs and
  abstracts. At M3 also linear and other owned classes and structs in the positions decision 12 allows.
- Every statement and expression is one of the supported forms.
- The backend gate finds none of: a body absorbed into another type, a per-width or per-closing copy, a member emitted
  async, construction tracking, a respelled or carried receiver, an owned receiver released by the member, a derived
  struct, and none of the per-call diversions the printer checks.

## Measurements

All from `samples/AllFeaturesV2`, which compiles 119 referenced sample projects and the standard library sources (260 of
the emitted bodies are in `Standard`). The existing emitter emits some bodies more than once, for example one copy per
closing. Counts are given both ways: emissions, and distinct bodies (type, member and source offset). Statement counts
exclude blocks. With the switch off and with it on at each milestone, the program's output is identical to
`samples/__baselines__/AllFeaturesV2.out`.

### Share of bodies on the lowered path

| Milestone | Emissions lowered (of 3187) | Distinct bodies lowered (of 2605) | Statements lowered (of 11544) |
|---|---|---|---|
| M1 | 782 (24.5%) | 777 (29.8%) | 1066 (9.2%) |
| M2 | 782 (24.5%) | 777 (29.8%) | 1066 (9.2%) |
| M3 | 862 (27.0%) | 857 (32.9%) | 1205 (10.4%) |

By member kind at M3: methods 591 of 2040, constructors 249 of 469, operators 17 of 38, local functions 0 of 58.

The share by statements is a third of the share by bodies because the fallback is per body and the large bodies each
touch several unsupported things. 110 bodies of 20 statements or more hold 5347 statements, and 3 of them are lowered.
Of the 862 lowered emissions, 25 have five statements or more, and the largest has 26.

**M2 adds no body in this sample.** 235 bodies contain an `is` pattern or a switch expression. With M2 on, none of them
becomes eligible, and none is blocked by patterns alone. The patterns in this corpus test optionals, unions, `unknown`
and generic types (121 bodies have a type test through a union, a refinement or dependent captures), and the bodies
around them use constructed generic types (139 of the 235), optionals (104) and unions (70). The M2 forms themselves
work: `probes/m2` exercises constant, relational, type-test, property, tuple-positional, `var`, discard, `and`, `or`,
`not` and guards over primitive, class and struct subjects, every body in it is lowered, and its output is the same on
both paths.

**M3 adds 80 bodies**, most of them methods of owned types that only read their receiver. Three bodies in the sample get
explicit release statements. `probes/m3` exercises releases at scope ends, early returns, breaks, loops and reverse
order; all its bodies are lowered, 17 release statements are written, and its output is the same on both paths.

### Ranked blocking constructs

Columns: bodies blocked, statements in those bodies, bodies where it is the only blocker. A body counts once for each
distinct blocker it has.

At M1:

| Blocker | Bodies | Statements | Sole |
|---|---|---|---|
| type: constructed generic | 765 | 6086 | 14 |
| member: declared in a generic type | 601 | 1354 | 34 |
| call: member of a generic type | 361 | 4715 | 0 |
| type: type parameter | 360 | 737 | 0 |
| construction: not a class or struct | 268 | 3987 | 0 |
| operator: built-in operator over a non-primitive | 200 | 1895 | 7 |
| type: refined | 197 | 1923 | 15 |
| type: optional | 190 | 2207 | 11 |
| expression: IsPatternExpression | 187 | 2902 | 1 |
| type: linear or relevant value | 187 | 1087 | 107 |
| type: array or span | 171 | 2768 | 6 |
| member: generic method | 168 | 298 | 2 |
| conversion: constructed generic to constructed generic | 160 | 3158 | 0 |
| pattern: binding in a condition | 126 | 2258 | 0 |
| call: generic method | 121 | 2365 | 0 |
| type: function | 107 | 1535 | 1 |

178 distinct blockers. Blocked bodies by number of blockers: one 395, two 381, three 276, four 238, five 152, six or
more 386.

At M2 the two pattern rows above are replaced by what stands behind them:

| Blocker | Bodies | Statements | Sole |
|---|---|---|---|
| pattern: type test through a union, a refinement or dependent captures | 121 | 1826 | 0 |
| pattern: type test from optional to class | 21 | 278 | 0 |
| pattern: type test from unknown to constructed generic | 18 | 457 | 0 |
| pattern: type test from optional to type parameter | 17 | 64 | 0 |
| pattern: type test from optional to constructed generic | 15 | 387 | 0 |
| pattern: type test from constructed generic to constructed generic | 12 | 164 | 0 |
| pattern: comparison of enum with enum | 8 | 370 | 0 |
| pattern: member outside the supported places | 8 | 197 | 0 |

At M3:

| Blocker | Bodies | Statements | Sole |
|---|---|---|---|
| type: constructed generic | 789 | 6140 | 15 |
| member: declared in a generic type | 601 | 1354 | 34 |
| call: member of a generic type | 363 | 4727 | 0 |
| type: type parameter | 362 | 741 | 0 |
| construction: not a class or struct | 268 | 3987 | 0 |
| type: optional | 240 | 2466 | 12 |
| operator: built-in operator over a non-primitive | 204 | 1905 | 7 |
| type: refined | 198 | 1924 | 15 |
| type: array or span | 173 | 2772 | 6 |
| member: generic method | 168 | 298 | 2 |
| conversion: constructed generic to constructed generic | 160 | 3158 | 0 |
| call: generic method | 130 | 2391 | 0 |
| expression: IndexExpression | 127 | 2387 | 1 |
| pattern: type test through a union, a refinement or dependent captures | 121 | 1826 | 0 |
| type: function | 107 | 1535 | 1 |
| access: TypeResult | 97 | 867 | 0 |
| backend: member emitted async | 89 | 1329 | 16 |
| call: closing, spread or catch machinery | 88 | 1229 | 0 |
| type: union | 84 | 999 | 0 |
| release: an owned value that is neither a local, an initializer nor a result | 72 | 688 | 9 |
| type: linear or relevant value (remaining positions) | 46 | 332 | 15 |
| type: relevant value | 40 | 277 | 25 |
| type: owned value (remaining positions) | 32 | 94 | 7 |
| release: guarded | 18 | 263 | 3 |

211 distinct blockers. Blocked bodies by number of blockers: one 298, two 380, three 275, four 234, five 178, six or
more 383.

Reading the ranking: generics in one form or another are the first four rows and are excluded by the task's own
terms. After them, the order in which support would pay is optionals, operators over non-primitives (mostly comparisons
and arithmetic on refined, enum and optional values), refinements, arrays with indexing, then function values.

### Lines of code

`linecount.py` cuts every file into members and gives each member to the first group whose keywords occur in its name,
or else in its file name. Blank and comment lines are not counted. It is an attribution by name and so an estimate. The
columns for the existing backend are an upper bound for the comparison: that code also handles each construct over
optionals, unions, generics, owned values and async, all of which the lowered path refuses.

| Group | Lowering | Printer | `BodyEmitter*` | Rest of `Emitter/` | Backend `Lowering/` |
|---|---|---|---|---|---|
| patterns and switch expressions | 364 | 0 | 6339 | 887 | 1464 |
| releases and lifetimes | 28 | 31 | 2661 | 1218 | 2731 |
| async and suspension | 0 | 0 | 1827 | 1147 | 1509 |
| generics machinery | 0 | 0 | 3199 | 5978 | 11123 |
| optionals, unions, refinements | 4 | 0 | 1627 | 606 | 4275 |
| calls, arguments, construction | 177 | 83 | 4496 | 3496 | 5046 |
| operators and conversions | 128 | 63 | 1155 | 1974 | 1292 |
| places, assignment, storage | 169 | 63 | 4136 | 4073 | 3542 |
| statements and control flow | 311 | 97 | 1441 | 2333 | 1772 |
| shared plumbing and other | 670 | 269 | 2443 | 8066 | 5242 |
| total | 1851 | 606 | 29324 | 29778 | 37996 |

Per milestone, as lines added in the commits (comments and blank lines included): M1 is 1994 lines of lowering and 705
of printer and gate. M2 added 500 lines of lowering and 12 of printer (the type test, the narrowing cast and
`Unreachable`). M3 added 186 lines of lowering, which includes the unmentioned-parameter rule of decision 5, and 61 of
printer and gate, of which the printer's share is the two lines that write a release.

The printer column contains no pattern code at all. Patterns are entirely the lowering's, and the printer sees only
`Test`, `Convert`, `Store` and `Branch`. The printer column's 606 lines are 167 of gate and measurement
(`LoweredBodyPath`) and about 440 of printer, of which about 80 are refusal checks against backend predicates. What
actually writes C# is about 350 lines.

A fair comparison for the supported subset alone is not available from line counts, because the existing emitter has no
code path for "a plain call" separate from the other kinds of call. That is itself the observation: in the existing
emitter the plain case is what is left after every special case has declined.

### What the new path read

Ambient scopes and Stage 5 facts:

| Fact | Read by | Keyed by | Scope | Could the lowering consume it |
|---|---|---|---|---|
| `FlowGraphs.Shared.Clones` (`CloneDerivation`) | `LoweredBodyPath`, passed to the lowering | type | thread-ambient, entered per compile | Yes. It is already handed in as a plain argument. |
| `FlowGraphs.Shared.WellKnown(Boolean)` (new) | `LoweredBodyPath`, passed to the lowering | well-known name | thread-ambient | Yes, handed in. |
| `LocalLifetimes.Plan(body, method, holder)` | lowering, lazily, only when the body holds something owned | declaration node or owner object, by reference | computed per body, no ambient state | Yes. The lowering is the only reader on this path. |
| `OwnedTypes`, `TaskResult`, `ConversionRelation`, `TypeIdentity` | lowering | type | static, no state | Already in the lowering. |
| `OwnedReceivers.Of(method)` | gate | method | static | Yes. It is a Stage 5 fact and could decide a `Release` of the receiver. |
| `DropInsertion.ReleaseOf`, `ReleasedParameters`, `ReleasedStorage`, `StorageOwner` | gate | declaration, method, plan | static, reads the plan | These are backend revisions of the plan. See below. |
| `Monomorph.InScope()` | gate | none | thread-ambient | No. It says which per-closing copy is being printed, which is a printing-time fact by construction. |
| `ReceiverSpelling.Carries`, `ReceiverSpelling.This` | gate | none | thread-ambient | Same: set by the emitter around a body it prints for another receiver. |
| `UnionSpecialization.CopyOf(method)` | gate | method | static | Not a body fact. |

The printer reads no thread-static that carries something from an inner expression to an enclosing statement, does not
call `UnitHoisting`, and does not call `BodyEmitter`'s expression printing. It runs before `LifetimeLowering.Enter`,
`LocalNames.Enter` and `UnitHoisting.Enter`, so none of those scopes is even open while it prints.

Backend routines the printer calls to spell things: `TypeNameEmitter.Emit` and `EmitNamed`, `TypeNames.Of`,
`IdentifierSpelling.Of`, `OverloadNames.Of`, `StoredField.Name`, `NarrowArithmetic.Promotes` and `Spell`,
`InvariantCulture.Fixes`, `Text`, `Writes`, `WritesText` and `Written`, `DropInsertion.EndChain`.

Backend predicates the printer and gate call only to refuse, each a place where the existing backend spells a plain
looking construct another way: `IntrinsicCalls.Respells` and `RespellsProperty`, `IntrinsicSupply.Supplies`,
`InvariantCulture.FormatsItself`, `StoredLists.IsMember`, `ClrCatch.Is`, `ConstructionLowering.TracksCall`,
`TracksAbstractDispatch`, `TracksConstructor`, `TracksStructFields`, `TracksPropertyStorage`, `PassesAliases`, `Carries`
and `ReceivesFromClr`, `AsyncPromotion.IsPromoted` and `EmitsAsync`, `AsyncStructReceiver.NeedsCell` and
`HasStorageForm`, `AsyncConstruction.Applies`, `AsyncAccessors.IsUse`, `HiddenBaseCall.ReceiverType`,
`NativeDefaultCall.ReceiverType`, `QualifiedCall.Name`, `Through` and `ThroughConstraint`, `ExtensionCalls.Carrier`,
`ArgumentKeywords.Prefix`, `ChainGuards.Factory`, `OverloadNames.Marker`, `ContextKeyWitnesses.Keys`,
`RegexLowering.Is`, `DefaultSynthesis.UnwrittenDefault`, `Defaultability.DeclarationOf`,
`DefaultWitnesses.ConstructionArguments`, `StaticHolders.IsHeld`, `AbsorbedStorage.Place`, `ClosingProperties.IsKeyed`.
All are static functions of the member, type or parameter. None is ambient. Each could be asked during lowering instead,
but only if the fact it reports is restated without C# in it, for example "this call passes a construction tracker" as
an explicit extra argument in the lowered `Call`.

### Where C# forced the printer to restructure

The printer writes one C# statement per lowered statement and one expression per operation. These are the places where
that was not enough.

1. **Definite assignment.** The lowering assigns a temporary once on each path, in arms C# does not connect. A `Declare`
   without a value is printed with the zero value.
   `bool __t3 = default!; if (a) { ...; __t3 = __t5; } else { __t3 = false; }`
   The same applies to pattern bindings: `Circle c = default!;` ahead of the statement.

2. **Reachability of the end of a member.** C# decides by its own rules whether a value-returning member can run off its
   end, and does not see what the analysis proved. The printer mirrors those rules (`Completes`, `Leaves`) and writes a
   trailing `throw new System.Diagnostics.UnreachableException();` where C# would think the end reachable. A constructor
   is exempt.

3. **One name per member.** C# does not allow a name declared in one block to be declared again in an enclosing or
   later sibling scope that overlaps. Lowered locals are distinct objects that may share a name, so the printer gives
   each a unique name: `Square s` and `Square s_1` for two arms that each bind `s`.

4. **Constant folding.** C# folds an operation over two constants at compile time and rejects a fold that overflows.
   Mist wraps. `unchecked(2147483647 + 1)`.

5. **Small integer promotion.** C# computes `byte + byte` as `int`. The printer casts the result back to the type the
   operation has, through `NarrowArithmetic.Spell`.

6. **Integer division by a constant zero** is a compile error in C#. The printer refuses the body. The existing emitter
   hides the constant.

7. **`Unreachable` needs a statement.** C# has no "cannot happen", so it prints as
   `throw new System.Runtime.CompilerServices.SwitchExpressionException();`, the same exception the existing emitter
   uses for a switch with no matching arm.

8. **Text of a value.** `Convert(Text)` has three C# spellings depending on the type: `$"{x}"`, `x.ToString(
   CultureInfo.InvariantCulture)`, or a runtime helper for composites. The choice is made by the existing
   `InvariantCulture` routines. Likewise an argument typed `unknown` to console output is printed through
   `InvariantCulture.Written`. This is a decision by type at the use site, not a restructuring of statements.

None of these needed a side channel or a case by position. Each is local to one node.

## What was not reached, and what it would need

**M1**

- Conditional expressions, coalescing, conditional access, foreach, with blocks, result propagation: mapping known (a
  temporary and a `Branch`, or a `Loop` over an enumerator), not written. Each needs optionals or results first to be
  worth anything in this corpus.
- Calls with by-reference arguments and mutating struct receivers: the form carries places and `ArgumentPassing`, the
  lowering refuses them. Needed: `PlaceOf` for every expression the frontend accepts as storage, and a decision for the
  cases the existing backend handles with leases and private copies.
- Indexing and arrays: `ElementPlace` exists. Needed: the proven-bound and fallible forms of indexing, array creation
  and literals, and the erased-length types.
- Operators the program declares, bitwise operators, fallible division: each is a `Call` or a `BinaryOperation` once the
  result-typed forms exist.
- Function values, lambdas and local functions: need captured storage to be explicit in the form.

**M2**

- Patterns over optionals, unions and `unknown`. This is where the corpus's patterns are. Needed in the form: nothing
  new, `Test(IsPresent)`, `Test(IsType)` and `Convert(Unwrap)` are there. Needed in the lowering: optional and union
  types as classed types, with the constituent a type test goes through. Needed in the printer: one answer to "how is
  this optional or union represented and how is it tested and opened", which the existing backend answers in several
  places by position.
- Tuple patterns over a tuple held in a variable, list patterns, regular-expression patterns, enum comparisons.
- Getter reads inside a property pattern on a value-type subject are refused: the subject is a copy, and a getter that
  writes its receiver would write the copy.
- A type test whose target is an abstract is refused; the existing emitter has a separate path for ancestor tests that
  was not studied.

**M3**

- **Exceptional exits.** The existing emitter wraps the rest of the block in `try`/`finally`, so a release also runs
  when something called in between throws. The lowered form has explicit `Release` statements on the normal exits only.
  Mist has no `throw`, but a .NET call can throw and `ClrCatch` can turn that into a result further up, and on that path
  the lowered body does not release. The sample output does not show the difference. To close it the form needs a
  statement that says "this block, and on any exit from it, this release", which is one more structured statement, or
  the lowering needs a Stage 5 fact that nothing held across can throw.
- **Guarded releases** (18 bodies). The plan says the local gives its value away on some paths only. The existing
  emitter keeps a flag and clears it inside the handing expression. In the lowered form this is an ordinary boolean
  local, a `Store` of false after the operation that hands the value on, and a `Branch` around each `Release`. The
  positions come from `LifetimePlan.MarksAfter`. Not written.
- **Owned temporaries** (72 bodies): an owned value passed straight to a call or read out of a field. Needs the plan's
  `Discarded`, `HoldsOperand` and `EndsAtStatement` consumed, which key by expression node.
- **Relevant values** (40 bodies) are refused: the plan treats them as still owed after a return or an argument, and
  the rule for that was not studied.
- **Owned parameters and receivers the member releases, storage a `Drop` releases, replaced values, pattern bindings of
  owned values, struct leases**: all refused. Each has a plan fact (`ReleaseOf(parameter)`, `OwnedReceivers.Of`,
  `Replaces`, `Bound`, `Tiers`) that would become a `Release` at a known place.
- The gate compares `DropInsertion.ReleaseOf` with the plan's own answer and refuses a body where they differ, because
  the existing backend revises the plan for stack-only values and lease copies. A lowering that owned releases would
  need those revisions moved into Stage 5 or restated without the backend.

## What the spike says about the claim

1. **The printer is small and has no side channels, for what it covers.** About 350 lines write C#. It needs no
   hoisting, no ambient scope and no knowledge of where an expression sits. Patterns cost the printer two lines. Owned
   locals cost it one call. The eight C#-forced cases above are each local to one node.

2. **The lowering knows nothing about C#** and did not need to. The one place it wanted something it could not get from
   the bound tree was the boolean type.

3. **The printer is small because the gate is large.** About 45 backend predicates are asked only to refuse. Each marks
   a decision the existing backend makes while printing: a renamed call, a tracker argument, a factory, an async
   promotion, a hidden base receiver. For the lowered path to grow past a third of bodies, each of those decisions has
   to move to before printing and be restated as something a lowered node says. That work is the real size of the
   restructure, and this spike did none of it.

4. **Coverage is bounded by types, not by statements or expressions.** Five of the ten highest blockers are kinds of
   type, and three more are generic members and calls. The supported statement and expression forms are enough for most small bodies; what keeps bodies out is that
   they mention a generic, an optional, a refinement or an array. All-or-nothing fallback per body then removes the
   large bodies entirely, which is why a third of bodies is a tenth of statements.

5. **Patterns are a good fit and a poor test in this corpus.** The lowering of patterns to tests, stores and branches
   was the cleanest part and deleted a whole category from the printer. It moved no body in the sample, because the
   language uses patterns to open optionals and unions. A second spike aimed at coverage should do optionals before
   anything else.

6. **Stage 5's plan was directly usable for the simple case.** `ReleaseOf` per declaration plus a stack of open blocks
   was enough to place releases at scope ends and early exits. The plan's finer facts key by expression node, which the
   lowering can still use, since every lowered node keeps its origin.

## Noticed in passing

- `NewExpression.IsLeftToCSharp` is a flag on a bound node whose name and meaning belong to the backend.
- After binding there is no way to obtain the type for a well-known name without the resolver. `FlowGraphs` holds the
  model privately; the spike added `FlowGraphs.WellKnown` to reach it.
- No wrong output from the existing compiler was found.
