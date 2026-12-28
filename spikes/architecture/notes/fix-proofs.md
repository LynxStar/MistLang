# MIST-4715 Proof replay and its readers

## Restoring the declaration request

At `ee9e304c2`, `RefinementAnalyzer.Requests.cs:81` used
`SourceBinding.Of` (`Content/SourceBinding.cs:15`), which needs a source.
The same planner now distinguishes an absent request from a replay-only
request. A refined local without an initializer makes the solver determine
which nested bodies were launched. It has no value to check. Local functions
keep their own entry rule.

Three new Tier 2 rows in `RefinedPositionProofTests` build the bodies by hand.
Before the correction only the uninitialized row failed. No tests were removed.
The CLI produced empty stdout throughout. Success also had empty stderr.
Both diagnostics read `Value '0' does not satisfy refinement '>= 1' on type 'Pos'.`

| Program | Before | After |
| --- | --- | --- |
| [DeadLocal](../programs/DeadLocal/Program.mist) | 1, MIST0271 at 12:33 | 0 |
| [DeadOnly](../programs/DeadOnly/Program.mist) | 1, MIST0271 at 11:33 | 1, MIST0271 at 11:33 |
| [DeadInitialized](../programs/DeadInitialized/Program.mist) | 0 | 0 |

## Review findings

All nine reproduced by inspection at `014ae1ad6`. Line references below
use that revision. Analysis paths start in `Source/Mist/ProgramAnalysis`,
model paths in `Source/Mist/ProgramModel` and tests in
`Test/Mist.Tests/ProgramAnalysis`.

### What the tests prove

1. `RefinementIndexAdmissionTests.cs:163–173` supplied the length in the
   return type. The intrinsic method now belongs to the intrinsic receiver
   definition and returns the same unsized span type as
   `Source/Standard/Bootstrap/Span.mist:11`. With a four-element receiver,
   `Slice(1, 2)` admits index 1 and reports MIST0274 on index 2 at column
   25. The count must come from the call.
2. `RangeProofDecisionTests.cs:14–28,143–206` shared the reading fixture
   with a direct snapshot check. The eleven validation rows run
   `AfterEvaluation` and `Judge` at Tier 2. The other seventeen judgment
   rows also use real `FactReading` and `LiftedReturns` backed by
   `FlowGraphs`, so the whole fixture is Tier 2. The single Tier 1
   `RangeKnowledgeTests` case supplies its own types and terms to
   `Index` without any of those collaborators.

### Shared decisions

3. `ValueFlow.cs:45–65,149–155,211–219` and `Flow/NestedBodies.cs:21–49`
   had two closure inventories. Only `NestedBodies` describes them now.
   `ValueFlow` reads `Scopes`, indexes references from `Inside` and projects
   `Own` through `ValueNames.KeyOf`. Two declaration indexes became one
   in `Flow/NestedCalls.cs:62–74`. `DeclarationAt` uses the selected or
   converted declaration and direct closure expressions. A local function
   declaration or bare method reference does not enter the body. The work
   stack carries the introducer alongside its graph. `LaunchAt` still
   uses the exact method and the caller's descendants.
4. `Rules/RefinementAnalyzer.Requests.cs:121` repeated the initializer
   count decision in `Flow/FlowContent.cs:198,218`. Only flow schedules
   construction now. Both proof requests and `FactFlow.StepChanges` ask
   `FlowStep.RunsConstructor` about the step's `RunKind.Construct`.
5. `Rules/FactFlow.cs:97–100` and `Rules/RefinementAnalyzer.Facts.cs:63–68`
   selected and combined compound operands twice. `FactReading.Compound`
   returns the saved input (or fallback read) and the operation result
   using the evaluated right side. Transfer consumes the saved input,
   writes the destination and chooses the yielded value. The pre-store
   check binds both terms for its own proof.
6. `Content/ValueDestination.cs:49–52`, `Ownership/SignaturePass.Bodies.cs:100–103`
   and `Flow/EndedValues.cs:213–216` each unwrapped the chosen return type.
   `TaskResult.Yielded` owns that projection for these three and six more
   identical readers. `LambdaBinder` and `LambdaTrials` obtain body targets,
   `EmittedArgument` checks conversion targets, and `BodyBinder`,
   `LocalFunctionBinder` and `DeclarationSites` project method signatures.
   Each reader still selects the type, recovers missing types and decides
   how to handle void.

### Evidence at a step

7. `Rules/RefinementAnalyzer.Slots.cs:24–26,56–63`,
   `RefinementAnalyzer.Replay.cs:96` and `RefinementAnalyzer.Requests.cs:60`
   shared two growing collections. There are now zero such prover fields.
   Each body starts a `ProofReplay` over reached evaluations. A transfer
   records a new immutable snapshot for selected operands and tuples.
   Checks pass the updated context along in order, including any refused
   expressions. Each `SlotMeeting` keeps the version it received. Written
   closing refusals are immutable snapshots too. `SlotIdentity` skips
   refused arms and its tuple reader checks the saved result identity.
   At `SlotMeeting.cs:62–74`, an operand with no reached evaluation can
   still use the enclosing facts. A missing required evaluation is now
   an explicit invariant failure. Replacement checks keep their separate
   continuation to the write.
8. `Rules/FactFlow.OptionalReads.cs:35–39,66–78` and
   `Rules/ResultTagFlow.cs:33–51` saved a state across callbacks. Both
   now receive the exact before and after pair from `FlowSolution.Replay`
   (`Flow/FlowSolution.cs:240–257`). Optional reads compare presence,
   and result tags compare local bindings. Proof replay consumes just
   the after state. There are no saved callback variables.

### Sequence identities

9. `Model/Members/SequenceOperation.cs:50,68,103–106` and
   `Construction/Binding/RunTimeClosings.cs:99–103` each identified spans.
   The single predicate `WellKnownTypes.IsSpan` also replaces the same
   pair in `ParamsCollection`, `TypeDisplay`, `FrameScopes` and emitter
   `TypeClasses`. `RefinementClosings`, `StorageTypeValidation` and
   `EmittedArgument` use it directly. The array-plus-spans test in
   `Refinements/Lengths.cs:14–17`, `ArraySizes`, `SourcePlace` and
   `ForeignMembers` now uses `WellKnownTypes.HasErasedLength`
   (`WellKnownTypes.cs:60–64`), bringing five copies to one.
   Intrinsic, arity, receiver and result guards remain separate. Readers
   that distinguish mutable spans from readonly spans still do so.

## Verification

Five Tier 2 cases were added across the two deliveries, counting the
second slice row and the missing-snapshot case. No case was deleted.
The direct index case moved within Tier 1. The 28 range judgments and
seven `RuntimeDependentValues/OperandSlotDecisionTests` cases moved from
Tier 1 to Tier 2 because their fixtures use the real fact reader. The
latter now supplies the evaluated arm and refusal via replay. Existing
Tier 2 `NestedCallsTests` also check declaration lookup beside exact
launch. No cases changed tiers above Tier 2.

No new field or property has a writer after initialization. Replay
updates create new records. The readonly written-refusal builder is
owned by `WrittenClosings.Judge`. No checked-in compiler field uses
thread-static, thread-local or async-local state. The emitter names
`AsyncLocal` for generated code. No front-end file names the backend.
Owner documents, Storm, diagnostics and the sample baseline are unchanged.

The first delivery, `014ae1ad6`, passed 29,123 tests after rebasing.
The review batch passed 2,570 focused cases and 29,129 tests in the
full suite on `5ae77d230`. SDK 10.0.113 built the solution with zero
warnings or errors and the full format check was clean.

### CLI comparisons

I ran executables with `mist run --quiet` and built the three libraries
with `mist build --quiet`. The CLI was also on the child build path
for the C# bridge and EF migrations apps. The host has runtime 10.0.13
so the runs allowed major roll-forward for generated apps.

* Comparing `ee9e304c2` with the declaration correction on that base,
  only DeadLocal differed among 488 projects, including the three
  declarations, the additional review probes and GuardedDrops. Both
  `mist test samples/Testing --quiet` runs passed all five tests.
  The external runner's restore and execution times varied.
* Comparing the published correction `014ae1ad6` with the review
  changes on that same base, all 501 projects matched byte for byte
  on exit status, stdout and stderr. AllFeaturesV2 printed the
  baseline's 112,314 bytes with empty stderr. The four standalone
  refusals were ClrRefReadonly, Tuples, TypeAliases and TypeUnions,
  all MIST0108 for no standalone entry point.
* The rebase onto `5ae77d230` added ValueSlot. I reran all 34
  architecture programs and the 11 additional review probes. The
  44 shared results matched and ValueSlot printed `value` with exit
  0 and empty stderr, as its binding correction specifies.

| Paired projects after the first push | Exit 0 | Exit 1 | Other |
| --- | ---: | ---: | --- |
| 125 samples | 121 | 4 | |
| 293 staged | 250 | 41 | ChosenExit 7, ConstructorThatThrows 134 |
| 39 staged facts | 14 | 25 | |
| 33 architecture | 16 | 17 | |
| 11 additional review programs | 3 | 7 | GuardedPair 134 |

## For the owner

Should a lambda that can never be launched still have its result checked?
[Refinement types §8.4](../../../specs/refinement-types/requirements.md)
requires checking a refined return “using the same rules as variable assignment”.
[Flow-sensitive inference §2](../../../specs/flow-sensitive-refinement-inference/requirements.md)
takes facts from “a condition on the current path”. Neither says whether a
lambda in an unreachable branch gets an independent entry. With
`type Pos = int > 0;`, the three programs above differ only here.

```mist
if (false) { Pos x;     func<Pos> f = () => 0; }
if (false) {            func<Pos> f = () => 0; }
if (false) { Pos x = 1; func<Pos> f = () => 0; }
```

Only the middle one is refused. Without another proof request, the enclosing
body skips replay and the nested lambda is checked. This preserves the
existing distinction pending a language decision.
