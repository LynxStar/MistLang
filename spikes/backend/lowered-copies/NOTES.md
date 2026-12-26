# Lowered bodies of per-closing copies (MIST-4566)

A spike. Nothing here is meant for main. It sits on top of two earlier spikes: copy everything known
(`MIST_SPIKE_SPECIALIZE_ALL=1`, report in `spikes/backend/copy-complete/RESULTS.md`) and lowered bodies
(`MIST_SPIKE_LOWERED_BODIES=1`, report in `spikes/backend/lowered-bodies/NOTES.md`). Before this change the two did not
meet: the lowering refused every body declared in a generic type and every generic method, so no body of a copy was
lowered.

The claim tested: if the lowering is handed the type arguments of the copy whose body it lowers, the body of a copy is
an ordinary closed body, and the printer can spell it without the emitter's record of which copy is being printed.

**Result.** The claim holds for the subset the lowering already covered. With both switches on, 463 of the 1403 copy
emissions in `samples/AllFeaturesV2` are now lowered, and the program prints the same output as before the change. The
printer runs with the emitter's copy scopes taken away and still compiles and runs the whole sample. Three things did
not come for free, and each is described below: releases, members chosen for a constraint, and bodies the emitter
re-prints inside another type.

All numbers below were measured at commit `2a00d482d` with .NET SDK 10.0.113 on macOS arm64.

## How to run it

| Variable | Meaning |
|---|---|
| `MIST_SPIKE_SPECIALIZE_ALL=1` | Copy every generic declaration whose arguments are known (earlier spike). |
| `MIST_SPIKE_LOWERED_BODIES=1` | Lower and print every eligible body (earlier spike). |
| `MIST_SPIKE_LOWERED_COPIES=0` | New. Turns this change off: the gate refuses copies and hands the lowering no type arguments, as before. On unless set to `0`. |
| `MIST_SPIKE_LOWERED_REPORT=<file>` | One tab-separated line per emitted body. Two columns are new: the copy the body was emitted for, and what the type arguments decided. |

```sh
MIST_SPIKE_SPECIALIZE_ALL=1 MIST_SPIKE_LOWERED_BODIES=1 MIST_SPIKE_LOWERED_REPORT=/abs/report.tsv \
  dotnet Source/Mist.CLI/bin/Debug/net10.0/<rid>/mist.dll run samples/AllFeaturesV2 --quiet
python3 spikes/backend/lowered-copies/measure.py /abs/report.tsv 40          # everything
python3 spikes/backend/lowered-copies/measure.py /abs/report.tsv 40 copies   # blockers over copy emissions only
```

`spikes/backend/lowered-copies/probes/copies` is a small program for the forms this spike adds, with its expected
output. It prints the same text in all four switch settings.

## Coverage

"Before" is commit `8c2110d81`, the merge of the two earlier spikes. An emission is one body written to the output. A
copied declaration has one emission per copy, so a distinct body is counted as lowered only when every emission of it
was.

| | Lowered bodies alone, before | Both switches, before | Both switches, after |
|---|---|---|---|
| Emissions lowered | 862 of 3187 (27.0%) | 862 of 3401 (25.3%) | 1355 of 3401 (39.8%) |
| Distinct bodies, every emission lowered | 857 of 2605 (32.9%) | 857 of 2602 (32.9%) | 1092 of 2602 (42.0%) |
| Distinct bodies, some emission lowered | 862 of 2605 (33.1%) | 862 of 2602 (33.1%) | 1131 of 2602 (43.5%) |
| Statements lowered, by emission | 1213 of 13137 (9.2%) | 1213 of 13452 (9.0%) | 2087 of 13452 (15.5%) |
| Statements in distinct bodies lowered | 1205 of 11544 (10.4%) | 1205 of 11541 (10.4%) | 1703 of 11541 (14.8%) |
| Methods | 591 of 2040 | 591 of 2037 | 747 of 2037 |
| Constructors | 249 of 469 | 249 of 469 | 318 of 469 |
| Operators | 17 of 38 | 17 of 38 | 27 of 38 |
| Local functions | 0 of 58 | 0 of 58 | 0 of 58 |

Lowered bodies alone, after the change: 1015 of 3187 emissions, 894 of 2605 distinct bodies, 1447 of 13137 statements by
emission. That run moves too because the compiler makes some copies without the copy-everything switch (759 copy
emissions, 137 of them lowered now).

Both switches after the change, split by whether the emission is a copy:

| | Copy emissions | Other emissions |
|---|---|---|
| Emissions lowered | 463 of 1403 (33.0%) | 892 of 1998 (44.6%) |
| Distinct bodies, every emission lowered | 205 of 646 (31.7%) | 887 of 1967 (45.1%) |
| Distinct bodies, some emission lowered | 239 of 646 (37.0%) | 892 of 1967 (45.3%) |
| Statements lowered, by emission | 629 of 3272 (19.2%) | 1458 of 10180 (14.3%) |

Of the 463 lowered copy emissions, 433 are members of a copied type, 23 are copies of a generic method, and 7 are both.
The other emissions gained 30 because bodies outside any copy that use a closed generic type or call a generic method
are no longer refused for it.

### Checks

| Run | Result |
|---|---|
| Both switches off | Exit 0, 3863 lines, identical to `samples/__baselines__/AllFeaturesV2.out`. |
| Lowered bodies alone | Exit 0, identical to the same baseline. |
| Copy everything alone | Exit 0, identical to the same run before the change. |
| Both switches on | Exit 0, identical to both switches on before the change. That output differs from the baseline in four lines (2307 to 2310, the type names `GenericExtensionMethods` prints), which the copy-everything spike already reported. |
| Both on with `MIST_SPIKE_LOWERED_COPIES=0` | Same output, and the same counts as before the change (862 of 3401). |
| `probes/copies`, and `m2` and `m3` of the earlier spike | Same output in all four settings, equal to each `expected.out`. |
| `dotnet build Mist.slnx` | 0 warnings, 0 errors. |
| `dotnet format Mist.slnx --verify-no-changes` | Clean. |
| `Source/Mist/Lowering/` | No reference to `Mist.Backends`, no C# wording. |

No unit tests were run and none were added, as the task says.

## What changed, in lines

Counted with `git diff --numstat 8c2110d81 HEAD -- Source/`.

| Part | Added | Removed | Where |
|---|---|---|---|
| Lowering | 606 | 203 | `Source/Mist/Lowering/`, 11 files. One is new: `BodyLowering.Closed.cs` (163 lines), the walk that refuses a body where a type stayed open. |
| Printer | 43 | 17 | `LoweredBodyPrinter.cs`, `LoweredBodyPrinter.Operations.cs` |
| Gate | 160 | 13 | `LoweredBodyPath.cs` (64 added), and the new `ActiveCopy.cs` (96 lines) |
| Existing emitter | 7 | 0 | `UnionSpecialization.Spike.cs`: one method, `Outside`, that hides the current copy while the lowered body prints |

Part of both the lowering and the printer counts is the change of release form (decision 8), which is not about
generics: the scope frames removed from `BodyLowering.cs`, and the 14 lines added to `LoweredBodyPrinter.cs`.

## Design decisions and the reasons

1. **The type arguments arrive as one substitution.** `LoweringFacts.Closing` is a `TypeSubstitution`, the front end's
   own type, built by the gate from the copy's constructed type and the copy's method arguments. Empty means the body is
   no copy, and the lowering then behaves as it did. No new type was needed and the lowering still names nothing from
   the backend.

2. **A type is closed where it is read, not in a pass afterwards.** Every read of a bound node's type goes through
   `Close`, `TypeOf` or `Holder`. The lowering decides by type class as it goes: whether a field read needs a temporary,
   whether a value is owned, how a value becomes text. Those decisions have to see the closed type. A pass that
   substituted types on a finished tree would be closing a tree built for the wrong classes.

3. **A separate walk proves the result is closed.** `CheckBody` visits every local, operand, operation and statement of
   the finished body and refuses it if any type still mentions a type parameter or is a generic definition. The
   guarantee then does not rest on every reading site having been converted. It refused 0 bodies in both runs: every
   body with a type left open was already refused by an eligibility rule.

4. **A constructed generic is an ordinary type only when it has its own declaration.** The gate passes a predicate,
   `Copied`, that answers this from the copy plan. A closed class or struct that passes is classed like a non-generic
   one. One that does not is refused under one of four names: an argument is open, an argument is `unknown`, the target
   supplies the type, or the declaration stays shared.

5. **The lowered nodes carry what the printer used to read from the declaration.** `Call.Holder`,
   `Call.TypeArguments`, `GetProperty.Holder`, `StaticPlace.Holder` and `LoweredArgument.Slot` are closed types. The
   printer spells a static holder, a copied method's name and the passing of an argument from them.

6. **The printer runs with the emitter's copy scopes hidden.** `ActiveCopy.Hidden` removes the type-name substitution
   frames and the current copy for the duration of the print. A printer that still leaned on them would spell the
   shared declaration and the generated C# would not compile. That makes the acceptance run a test of the claim and not
   only of the output.

7. **The gate reads the copy once and checks it against the emitter.** `ActiveCopy.Read` takes the current copy and
   compares, for every type parameter in scope of the body, what the copy's own arguments give with what the emitter's
   frames give. A difference is a counted refusal. This is how the notes below can say when the arguments are a plain
   fact.

8. **A release is a statement that holds the rest of the block.** `Held(local, during)` releases the local on every
   way out of `during`, including an exception. It replaces the earlier form, which put a `Release` at the end of the
   block and before each `Return` and `Break`. The earlier form was wrong and no body showed it until copies became
   eligible: `List<Faulty>.Clear()` throws, and the releases after it did not run. The lowering lost its scope frames
   and the printer gained a `try`/`finally`.

9. **A release owed only for some type arguments is decided by the closed type.** See "Facts that depend on the type
   arguments".

10. **A test the type arguments decide is folded.** `value is int n` on a `T` closed with `string` cannot hold. The
    lowering answers false, leaves the arm out, and lowers only the live side of an `if` whose condition was decided.
    The target language rejects a type test the static types rule out, so leaving it in is not an option.

11. **A value parameter read is a constant.** In `Fixed<T, N:int>` closed with 3, a read of `N` lowers to the
    constant 3.

12. **Unit as a type argument is refused.** A local of type `T` closed with the unit type is a variable of nothing.
    The first full run produced two C# errors from exactly this.

## What the lowering had to be told about a copy

Two things, and both are facts the gate could state without the emitter's scopes.

1. **The copy's type arguments.** For a copy the emitter enters through `TypeEmitter.Specializing`, they are held as
   values: the constructed type of the copy and the argument list of the method copy. The check in decision 7 agreed
   for every parameter in scope in every copy emission but the ones below.

2. **Which closed constructions are their own declarations.** This comes from the copy plan, which is a fact about the
   whole program and does not change while printing.

The lifetime plan, the clone set and the boolean type were already inputs.

**Where the arguments exist only as ambient state.** The emitter also closes type parameters by pushing a substitution
frame alone, at about ninety call sites (`TypeNameEmitter.Substituting`): an inherited generic body printed inside a
derived type, a default member of a generic abstract printed inside an implementer, relays and bridges. No copy is
current there, or a different one is. The gate refuses these and counts them:

| Refusal | Both switches | Lowered alone |
|---|---|---|
| The emitter closes a type parameter differently from the copy's own type arguments | 3 emissions, 1 body | 33 emissions, 21 bodies |
| Body printed inside the copy of another type | 9 emissions, 9 bodies | 3 emissions |
| Body printed inside the copy of another method | 0 | 0 |
| Per-width copy | 0 | 70 emissions |

To lower these, the call sites that enclose a body would have to hand their substitution to the body gate as a value.
The substitution exists at every site; it is only passed by scope today.

**What still runs under the emitter's scopes.** Only the printing is done with the scopes hidden. The gate's own checks
(`CheckBackend`, `CheckReleases`) call into `DropInsertion`, `AsyncPromotion`, `ReceiverSpelling` and
`OwnedReceivers`, which read the ambient closing. They decide whether a body is taken, not what is printed.

**The naming routines.** The printer asks `TypeNameEmitter.EmitNamed` about a closed holder type,
`TypeNameEmitter.SpecializedCallName` about a call's closed type arguments, and `OverloadNames.Of` about the callee.
All three gave the right name with no scope around them. If `SpecializedCallName` cannot name one copy for all the
arguments the printer refuses the body. That happened 0 times with both switches on, and in 5 emissions with lowered
bodies alone, where not every generic method is copied.

## Facts that depend on the type arguments

| Fact | How the closed body got it |
|---|---|
| Type class: primitive, struct, class, owned | From the closed type at the point of reading (decision 2). `GenericBox<T>.Describe` converts an `int` to text with the invariant culture and passes a `string` through. |
| Name of a copied type or method | The printer asks the naming routines about the closed type on the node. |
| How an argument is passed | From the closed slot type on the argument. |
| Value of a value parameter | From the substitution, as a constant. 87 reads in 79 copy emissions of 42 bodies; 72 of the reads are in emissions that were lowered. |
| Whether a type test can hold | Folded. In the sample 8 tests always hold (1 in a lowered emission) and none is impossible. The probe has both. |
| Whether a local is released | See below. |
| Which member a constraint call reaches, which constructor `new T(...)` runs | Not available. See below. |

**Releases.** The lifetime plan is computed once, for the generic body, and is found from the lowered declaration by
its link to the original node. The link is enough to find the answer. The answer is not per closing. For a local whose
type is a type parameter the plan says "release at exit" whatever the parameter will be: in the probe, `Booth.Forget<T>`
with an affine `T` gets "at exit" from the plan, and the same local written with the affine type itself in a
non-generic body gets "none". The existing emitter narrows the plan while printing, by asking whether the type closed
by the ambient scope releases anything.

The lowering now does the narrowing itself. For a local whose written type mentions a type parameter, a release the
plan owes is kept only when the closed type is linear or relevant, which are the disciplines that may not be forgotten.
The gate then compares the result with the backend's own answer for the closed type and refuses the body when they
differ. That refusal fired 0 times.

In `samples/AllFeaturesV2` no lowered copy contains a release, so the sample does not exercise this. The probe does:
`Forget<Ticket>` and `Forget<Plain>` drop nothing, `Keep<Seal>` and `Keep<Bond>` drop in the right order including on
an early return, and all four are lowered.

What is still missing is a plan that states the dependence. Today the lowering infers "owed for some type arguments"
from the written type of the local. A guarded release of such a local, and releases of parameters, of the receiver and
of storage, are refused as before.

**Every fact stored on a bound node is an answer for the generic body.** That is the general form of the finding.
Three such facts were consulted. The clone set is asked with a closed type and is right. The lifetime plan is an upper
bound and had to be narrowed. The resolved member is wrong when it was resolved against a constraint.

## Bodies valid as generic and invalid as a copy

| Case | In the sample | What the lowering does |
|---|---|---|
| A type parameter closed with the unit type | 28 emissions, 20 bodies | Refuses the body. Sole blocker in 6 emissions. |
| `new T(...)`: the constructor was chosen for the constraint | 27 emissions, 23 bodies | Refuses. Sole blocker in 7 emissions. |
| A call to a constraint's member through a type parameter | 11 emissions, 10 bodies | Refuses. Sole blocker in 5 emissions. |
| A type test the closing makes impossible | 0 (3 tests in 2 emissions of the probe) | Answers false and leaves the arm out. |
| A branch whose condition the closing decides | 4 emissions, all refused for other reasons | Lowers the live side only. |
| A release owed by other closings | 0 (2 emissions of the probe) | Leaves the release out. |
| A type still open after the arguments are applied | 0 | Would refuse. Such bodies are refused earlier, as a type parameter: 9 bodies, all of them printed inside another type or over a pack. |

The second and third rows are not invalid C# as written. They are wrong: the bound node names the constraint's member,
and the copy must run the closed type's own.

## What still keeps the bodies of copies out

441 of the 646 distinct copy bodies are blocked; 91 of them by one construct only. Ranked by bodies blocked, with the
statements in those bodies and the number of bodies where the construct is the only blocker. The table is the top of the
ranking with the copy-specific entries below it kept in; `measure.py <report> 60 copies` prints all of it.

| Bodies | Statements | Only blocker | Construct |
|---|---|---|---|
| 143 | 443 | 22 | type: optional |
| 115 | 581 | 2 | operator: built-in operator over a non-primitive |
| 51 | 205 | 0 | type: array or span |
| 40 | 170 | 0 | type: linear or relevant value |
| 39 | 109 | 2 | type: refined |
| 34 | 162 | 1 | expression: IndexExpression |
| 34 | 93 | 0 | access: TypeResult |
| 34 | 133 | 0 | expression: ReplaceExpression |
| 33 | 216 | 0 | expression: SwapExpression |
| 31 | 130 | 0 | conversion: constructed generic to constructed generic |
| 31 | 152 | 0 | pattern: type test through a union, a refinement or dependent captures |
| 29 | 49 | 0 | type: tuple |
| 28 | 42 | 0 | parameter: variadic |
| 26 | 66 | 2 | type: union |
| 24 | 72 | 2 | type: relevant value |
| 24 | 71 | 0 | type: function |
| 23 | 25 | 7 | construction: of a type parameter |
| 21 | 67 | 0 | expression: ArrayLiteralExpression |
| 20 | 27 | 4 | type: a type parameter closed with the unit type |
| 19 | 80 | 0 | call: closing, spread or catch machinery |
| 17 | 64 | 0 | pattern: type test from optional to primitive |
| 16 | 45 | 5 | type: constructed generic closed with unknown |
| 12 | 42 | 0 | type: constructed generic the target supplies |
| 12 | 19 | 5 | member: declared on an abstract |
| 10 | 38 | 0 | type: constructed generic that stays shared |
| 10 | 12 | 5 | call: member of a constraint through a type parameter |
| 10 | 14 | 0 | member: declared in a generic type that stays shared |
| 9 | 10 | 0 | backend: body printed inside the copy of another type |
| 8 | 12 | 2 | call: parameters of a generic without the types they were bound against |

Most of the list is the MIST-4560 eligibility rules, which were kept: optionals, operators over non-primitives, arrays,
refinements, unions, tuples. They block copies for the same reason they block other bodies. The entries that belong to
copies are the conversion between closed generics, construction of a type parameter, the unit type, `unknown`, the
constraint call, and the three kinds of declaration that stay shared.

Over all bodies with both switches on, the six rules that led the list before the change are gone from the top:
`type: constructed generic` (788 bodies), `member: declared in a generic type` (601), `call: member of a generic type`
(362), `type: type parameter` (359), `member: generic method` (165) and `call: generic method` (130). What they left
behind is `type: constructed generic the target supplies` (133 bodies), `type: constructed generic that stays shared`
(94), `member: declared in a generic type that stays shared` (91), `call: parameters of a generic without the types
they were bound against` (88), `type: constructed generic with an open argument` (57) and `member: generic method that
stays shared` (53). The list is now led by `type: optional` (266 bodies), the non-primitive operators (204),
`type: refined` (200) and `type: array or span` (183). `measure.py` prints the full ranking.

Declarations that stay shared are refused as the task asks. They are closings with a run-time value, views through
`unknown`, and types the target supplies. An instrumented run at the first commit of this spike, with instrumentation
that is no longer in the code, found the types behind those refusals to be mostly `Standard.Task<>`, the list variants
of the standard library, the `RuntimeDependentValues` declarations, and a few .NET generics.

## Not reached, and what each would need

| Not done | What it would need |
|---|---|
| `new T(...)` and calls to a constraint's member in a copy | The member chosen again for the closed type. The bound node holds the constraint's member. Either the front end answers "which member of this closed type implements that one", or the copy plan records it per copy. 33 bodies, 12 of them blocked by nothing else. |
| Unit as a type argument | A rule for what a local, parameter, field and result of unit type are in a closed body. It touches declarations and calls as well as bodies, so it is not a lowering change alone. |
| Conversion from one closed generic to another | The base chain of a closed type with the arguments applied, so the upcast from `Child<string>` to `Base<string>` can be classed. 31 bodies, none blocked by it alone. |
| Members inherited from a generic base, reached through a derived copy | The same closed base chain, to name the holder. Refused as `access: member of a generic type reached through a base`; 0 in the sample. |
| Bodies printed under a substitution frame only | Each call site that leads to a body passing its substitution to the gate as a value. There are about ninety call sites of `TypeNameEmitter.Substituting`; how many of them enclose a body was not counted. |
| Per-width copies | Not looked at. 70 emissions with lowered bodies alone, none with both switches. |
| Arguments bound against a generic's parameters without the closed types | The call's slot types after substitution for defaulted and spread arguments. 88 bodies over all, 8 in copies. |
| A lifetime plan that knows about closings | The plan answering "owed if the type owes" for a local typed by a parameter, or computed per closing. Today the lowering infers it. |
| Releases of parameters, the receiver and storage in a copy | Unchanged from MIST-4560. `backend: storage released by the member` is the only blocker of 5 copy emissions. |
| The gate's checks without the emitter's scopes | `DropInsertion`, `AsyncPromotion`, `ReceiverSpelling` and `OwnedReceivers` taking the closing as an argument. |
| Optionals, unions, refinements, arrays | Not added. None was nearly free. |
| `spikes/backend/lowered-bodies/linecount.py` | Not run again. |

## Found in passing

1. **The earlier spike's releases did not run when a call threw.** MIST-4560 lowered a release as a statement at the
   end of the block and before each return and break. A body that throws between the declaration and the end skipped
   the release. No eligible body showed it then. It is fixed on this branch by decision 8, and it is also a note for
   whoever takes the lowered form further: a release is not a statement at a point.

2. **The lifetime plan cannot be read per closing.** Described above. It is not a defect of the plan as the existing
   emitter uses it, because that emitter narrows the answer while printing. It is a fact that lives in two places.

3. **The build host defaults to .NET SDK 11.** The runs here used SDK 10.0.113 through a temporary `global.json` that
   is not committed.
