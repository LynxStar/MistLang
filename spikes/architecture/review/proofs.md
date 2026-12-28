# Proofs and switch coverage after the design changes

Of 14 programs, **one newly fails without a correction in the notes**. Two reproduce the getter corrections in `proofs-changes`. The other eleven agree on exit status and both output streams.

I compared `b077693296dbe6b630bd7bd646b11ba6d37d68d8` with `main` at `b4058233564a76af9713337e6724aa5809be129d`. Line references are to that main revision. Paths beginning with `Rules/`, `Flow/`, `Ownership/`, `Content/` or `Refinements/` are under `Source/Mist/ProgramAnalysis/`.

## A changed decision

### An unused declaration changes whether a dead lambda is checked

**Confirmed by running [DeadLocal](programs/proofs/DeadLocal/Program.mist) and reading the planner.** In `if (false) { Pos x; func<Pos> f = () => 0; }`, where `Pos` requires a positive integer, the old CLI succeeds silently and main reports `MIST0271` at the zero. Both reject [DeadOnly](programs/proofs/DeadOnly/Program.mist) with the declaration removed, and both accept [DeadInitialized](programs/proofs/DeadInitialized/Program.mist) with `Pos x = 1;`.

At `Rules/RefinementAnalyzer.Requests.cs:81–85`, `Content/SourceBinding.cs:15` requires an initializer. The old `RefinementAnalyzer.Sites.cs:33` counted the refined declaration itself. Without a request, `Rules/RefinementAnalyzer.Replay.cs:70–78,105–111` skips recording reachable launches and enters every nested lambda. The change contradicts the preservation claim in `proofs-needs`. The dead-branch test at `Test/Mist.Tests/ProgramAnalysis/RefinedPositionProofTests.cs:132–140` always supplies a request.

**Smallest compatibility fix.** Let the declaration case in the existing plan record a reason to replay for an uninitialized refined local, without checking a nonexistent value. Add the three variants to the Tier 2 test. Whether unreachable lambdas should *always* be skipped is a separate language decision. That would change `DeadOnly` too. Keep the separate rule for local functions.

## A lost proof

- **A migrated slice case supplies its answer.** Confirmed by reading `Test/Mist.Tests/ProgramAnalysis/RefinementIndexAdmissionTests.cs:163–173`. The replacement for `RefinementDecisionTests.cs:253` on the old revision gives a hostless method a result of length two, so it can pass without inferring the count from `Slice(1, 2)`. The actual return at `Source/Standard/Bootstrap/Span.mist:11` has unknown length. **Fix** the Tier 2 fixture by binding the intrinsic method to the receiver definition with an erased return, then check admission at 1 and refusal at 2. Other coverage survives in `SequenceLengthDecisionTests.cs:189–194` and `SpanLengthDecisionTests.cs:173–191` in the same test directory.
- **A Tier 1 class exercises a chain.** Confirmed by reading `Test/Mist.Tests/ProgramAnalysis/RangeProofDecisionTests.cs:14–28,143–206`. Two theories run the real `RangeProof.AfterEvaluation` and then `RangeProof.Judge` with `FactReading` and `LiftedReturns` backed by `FlowGraphs`. The class trait predates this change and now also covers the direct `RangeKnowledge.Index` case at lines 35–57. **Fix** by moving the validation-to-judgment theories and their collaborators to a Tier 2 fixture. Keep the direct snapshot check independent of those collaborators.

## Two homes

- **Nested scopes and targets.** Confirmed by reading `Source/Mist/ProgramAnalysis/ValueFlow.cs:45–65,149–155,211–219`. Value flow enumerates closure kinds, rebuilds the names owned by each closure and indexes called or converted methods by declaration. `Flow/NestedBodies.cs:21–49,67–73,95–111` and `Flow/NestedCalls.cs:62–74` already describe those scopes, uses and bodies. **Fix** by projecting `Scopes`, `Inside` and `Own` through `ValueNames.KeyOf` where needed and exposing declaration lookup on the shared index. Keep `LaunchAt` for callers that need the exact method.
- **Constructor timing.** Confirmed by reading `Rules/RefinementAnalyzer.Requests.cs:117–120`. It picks `Run` or `Evaluate` from the initializer count, duplicating the scheduling decision at `Flow/FlowContent.cs:198,218`. **Fix** by asking whether the step runs `RunKind.Construct`, as `Rules/FactFlow.StepChanges.cs:133–135` does.
- **Compound operands.** Confirmed by reading `Rules/FactFlow.cs:97–100` and `Rules/RefinementAnalyzer.Facts.cs:63–68`. Transfer and the pre-store check independently select the saved input or a fallback read and combine it with the evaluated right operand. **Fix** by extracting that operation into `FactReading` and returning the old and computed terms. Leave the binding updates with their respective callers.
- **Async lambda results.** Confirmed by reading `Content/ValueDestination.cs:42–52`, `Ownership/SignaturePass.Bodies.cs:100–103` and `Flow/EndedValues.cs:213–216`. All three unwrap the async return, with different fallbacks for missing function types and different uses for void. **Fix** by sharing the projection from an already chosen return type to the yielded type. Leave missing-type recovery and void handling with each reader.

## A back door

- **Later checks see a partially filled table.** Confirmed by reading `Rules/RefinementAnalyzer.Slots.cs:24–26,56–63`, `Rules/RefinementAnalyzer.Replay.cs:92–99` and `Rules/RefinementAnalyzer.Requests.cs:60`. The prover passes live collections of operand states and refusals to checks as replay fills them. A missing operand snapshot silently selects the current state at `Rules/SlotMeeting.cs:62–74`. **Fix** by passing an explicit replay context into the checks, with a snapshot recorded at each required operand and an explicit distinction between an absent required snapshot and an operand that needs no snapshot.
- **Optional reads depend on callback pairing.** Confirmed by reading `Rules/FactFlow.OptionalReads.cs:35–39,66–78`. The first callback overwrites a captured `before` variable and the second assumes it belongs to the same step. `Flow/FlowSolution.cs:240–257` currently guarantees that order. **Fix** by giving the after-transfer observer both states for its step.

Both dependencies are local to one analysis and predate the changes. I found no evidence that concurrent compilations share these values.

## A list of shapes

**Span identity is still spelled out twice.** Confirmed by reading `Source/Mist/ProgramModel/Model/Members/SequenceOperation.cs:50,68,103–106`. Its new string pair repeats `Source/Mist/ProgramModel/Construction/Binding/RunTimeClosings.cs:99–103`, while `Refinements/Lengths.cs:14–17` repeats the array-plus-spans set in `Source/Mist/ProgramModel/WellKnownTypes.cs:60–64`. **Fix** by placing the span predicate beside `WellKnownTypes.HasErasedLength`, sharing it between the two model readers and using the existing three-type predicate in `Lengths`. The separate intrinsic, signature and receiver checks still matter.

## Layers

No violation found. A search of both `Source/Mist/ProgramModel` and `Source/Mist/ProgramAnalysis` found no reference to `Mist.Backends`. I followed the conversion path through `Flow/FlowGraphs.cs:49` and `Refinements/MatchedValues.cs:40` to the model conversion contract. Under `Source/Mist/Backends/CSharpTranspiler/Emitter/Steps/`, `BodyLowering.Expressions.cs:53` consumes the chosen entry and `BodyLowering.Calls.cs:58–62` chooses C# syntax for the bound `AsSpan` operation.

## What held

- The two getter probes from main's `spikes/architecture/programs/` reproduce both named corrections. The getter invalidates the proof before the argument is read. `CompoundInput` still prints 3 when the right operand replaces the left variable.
- `GuardedCopy` keeps the guarded slot value after a possible reassignment of the source. `GuardedRedirect` loses the proof on the reassigned source. The unguarded pair checks a different question, whether the whole value can be narrowed to `Cell<1>`. Both revisions refuse both unguarded conversions.
- `Rules/RefinementDecision.cs:68–110` keeps candidate evidence with the choice. `StoredUnion` retains both diagnostics for an already stored tuple. `SavedIndex` keeps its earlier magnitude and `SliceCount` rejects the first index beyond the slice.
- In `Rules/ExhaustivenessAnalyzer.cs:61–89`, guarded arms contribute no coverage and both `Read` and `Unknown` continue into the witness search. The four changed expectations in `ConstituentVoidReachTests.cs:27–42` still check an explicit result. `GuardedPair` deliberately executes the missing pair. Both revisions warn about that exact pair and then throw.
- `Source/Mist/ProgramAnalysis/ValueNames.cs:31,57–73,283` passes a lookup with its caller. The temporary predicate swap is gone. I found no new mutable static handoff or thread-local state in the reviewed paths.

## Reproduction and outputs

I built `Source/Mist.CLI` separately at both revisions with SDK 10.0.113 and the recorded Storm submodule. Both builds had zero warnings and errors. On main, the focused ledger run `20261228-072908-1-i9z8F6` passed all 628 cases across 19 classes marked Tier 1 or 2. This was a focused review. I did not run the full suite.

From the repository root, with each built executable as `$cli`, I cleared the project's `out/` between runs and used the same relative path each time.

```sh
taskpolicy -a "$cli" run "spikes/architecture/review/programs/proofs/$name" --quiet
```

Each result is **exit / stdout / stderr**. A dash means zero bytes. Nonempty stdout is one line, including its final newline. The stderr keys refer to the complete streams below, each ending with a newline.

| Program | Before | Main |
| --- | --- | --- |
| [DeadLocal](programs/proofs/DeadLocal/Program.mist) | 0 / – / – | 1 / – / E1 |
| [DeadOnly](programs/proofs/DeadOnly/Program.mist) | 1 / – / E2 | 1 / – / E2 |
| [DeadInitialized](programs/proofs/DeadInitialized/Program.mist) | 0 / – / – | 0 / – / – |
| [CompoundGetter](programs/proofs/CompoundGetter/Program.mist) | 0 / 9 / – | 1 / – / E3 |
| [CompoundReceiver](programs/proofs/CompoundReceiver/Program.mist) | 0 / 9 / – | 1 / – / E4 |
| [CompoundInput](programs/proofs/CompoundInput/Program.mist) | 0 / 3 / – | 0 / 3 / – |
| [GuardedCopy](programs/proofs/GuardedCopy/Program.mist) | 0 / 1 / – | 0 / 1 / – |
| [GuardedRedirect](programs/proofs/GuardedRedirect/Program.mist) | 1 / – / E5 | 1 / – / E5 |
| [CopyJoin](programs/proofs/CopyJoin/Program.mist) | 1 / – / E6 | 1 / – / E6 |
| [Redirect](programs/proofs/Redirect/Program.mist) | 1 / – / E7 | 1 / – / E7 |
| [SavedIndex](programs/proofs/SavedIndex/Program.mist) | 0 / 5 / – | 0 / 5 / – |
| [SliceCount](programs/proofs/SliceCount/Program.mist) | 1 / – / E8 | 1 / – / E8 |
| [StoredUnion](programs/proofs/StoredUnion/Program.mist) | 1 / – / E9 | 1 / – / E9 |
| [GuardedPair](programs/proofs/GuardedPair/Program.mist) | 134 / – / E10 | 134 / – / E10 |

**E1**

```text
spikes/architecture/review/programs/proofs/DeadLocal/Program.mist(12,33): error MIST0271: Value '0' does not satisfy refinement '>= 1' on type 'Pos'.
```

**E2**

```text
spikes/architecture/review/programs/proofs/DeadOnly/Program.mist(11,33): error MIST0271: Value '0' does not satisfy refinement '>= 1' on type 'Pos'.
```

**E3**

```text
spikes/architecture/review/programs/proofs/CompoundGetter/Program.mist(15,19): error MIST0272: Cannot assign 'int' to 'Zero' without proving its refinement '== 0' (fails when x <= -1): narrow the value with a pattern first.
```

**E4**

```text
spikes/architecture/review/programs/proofs/CompoundReceiver/Program.mist(14,38): error MIST0272: Cannot assign 'int' to 'Zero' without proving its refinement '== 0' (fails when a.x <= -1): narrow the value with a pattern first.
```

**E5**

```text
spikes/architecture/review/programs/proofs/GuardedRedirect/Program.mist(14,26): error MIST0272: Cannot assign 'int' to 'One' without proving its refinement '== 1' (fails when x.N <= 0): narrow the value with a pattern first.
```

**E6**

```text
spikes/architecture/review/programs/proofs/CopyJoin/Program.mist(12,24): error MIST0640: 'Cell<unknown>' is not proven to be 'Cell<1>': 'y.N' and '1' are not proven identical (fails when y.N <= 0).
```

**E7**

```text
spikes/architecture/review/programs/proofs/Redirect/Program.mist(12,24): error MIST0640: 'Cell<unknown>' is not proven to be 'Cell<1>': 'x.N' and '1' are not proven identical (fails when x.N <= 0).
```

**E8**

```text
spikes/architecture/review/programs/proofs/SliceCount/Program.mist(9,29): error MIST0274: Index 2 is outside the bounds of 't', which needs >= 0 and <= 1 (fails when s.Slice(1, 2).Length == 2).
```

**E9**

```text
spikes/architecture/review/programs/proofs/StoredUnion/Program.mist(11,40): error MIST0157: Cannot implicitly convert type '(int, bool)' to '(Large | Small, bool)'.
spikes/architecture/review/programs/proofs/StoredUnion/Program.mist(11,40): error MIST0272: Cannot assign 'int' to 'Large | Small' without proving its refinement '>= 6' (fails when pair.Item1 <= 5): narrow the value with a pattern first.
```

**E10**

```text
spikes/architecture/review/programs/proofs/GuardedPair/Program.mist(8,19): warning MIST0148: Switch expression is not exhaustive. Missing cases: (true, false)
Unhandled exception. System.Diagnostics.UnreachableException: The program executed an instruction that was thought to be unreachable.
   at GuardedPair.Program.Main(String[] args)
```
