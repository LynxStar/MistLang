| What | Where | How many | What would replace it |
|---|---|---:|---|
| A property getter can change a field before the right operand uses an old proof. The program below prints **9** through a parameter that admits only **0**. | `FactFlow:102–128`, `FactFlow.Objects:45`, `Flow/FlowContent:199` | 1 reproduced wrong answer. 2 ways of deciding which writes matter, during a step and around a loop | Describe the possible changes at each step once. Apply them at that step and collect them for loops. |
| A new proof site must get past a filter and then be recognized again. | `RefinementAnalyzer.Sites:22`, `RefinementAnalyzer:136` | 17 filter arms, 19 judgement arms, 15 targeted history entries in S1 | Make the list of checks at a step serve as the filter. |
| A dependent value can be kept through a copy, lost at a join and recovered separately on a loop. | `FactFlow:296`, `FactFlow.Join:186,224`, `FactFlow.Widen:96` | 7 join and loop follow-ups in D7. 68 cases in that group | Give each saved member a path from the value that owns it. Share the rules for following that path. |
| Accepting a value and recording which union member takes it can repeat the same proof. | `RefinementAnalyzer.Requirements:34`, `RefinementDecision:26`, `RefinementAnalyzer.Slots:273` | 2 candidate filters. 14 rows in `RefinementValueRefusalTests` give the judge just 4 different inputs | Return the choice and its evidence together. |
| Nested bodies have separate ways to find the calls and captures that feed them. | `R/BodyHolders:324`, `FactFlow.OptionalBodies:103`, `RefinementAnalyzer.Nested:140` | 3 inventories, with different uses for the same local function | Share the call and capture information. Keep the different tests for presence, writes and entry facts. |

# What a proof depends on

Survey of the standard compiler at `0afa3276c87148052655caf60382d25e0a147c84`. Source references below are relative to
`Source/Mist/ProgramAnalysis`. Omit `.cs`. A bare file is in `Rules/`, `R/` means `Refinements/`, `F/` means `Facts/` and `./` means the analysis root.

**An ordinary proof belongs to a value. The rules for when a name stops reaching that value are scattered.**
In `x = 0; y = x; x = 9;` the old zero can still prove something about `y`. The compiler makes a fresh value for a write,
moves the name to it and records what the new value equals. It can keep the old facts.
See `F/Value:13,34–54`, `FactFlow:231–258,261–293` and [flow-sensitive refinement inference §3](../../specs/flow-sensitive-refinement-inference/requirements.md#requirement-3-facts-are-about-values-not-names).
A member can have a key made from the receiver **value** and the member declaration. Two names for the same object can therefore share an observation.

The difficult question is whether that observation still describes a read **here**.

* `FactState:15–51` carries facts about values, details such as length, saved ranges, results of expressions, old operands, and names the body cannot track.
  `FactState:52–84` and `FactReading:191` restrict reuse. A saved range uses its captured endpoints. A fresh read of a field can require a new value.
* `R/BodyHolders:87–125` and `R/WriteReach:38` answer which other names a write can touch. `FactFlow:455–555,597` moves names,
  `FactFlow.Objects:112` removes member keys, and `FactFlow.Optional:56` updates a separate presence key. These are different actions.
* `FactFlow.LoopChanges:50–54` reduces steps to nodes with 3 filters (construction run, initializer evaluation, other expression evaluation).
  `FactFlow.LoopChanges:61 Writes` asks again about direct stores, field or ref effects, calls of local functions and writable arguments.
  `FactFlow.Widen:12–39` uses this answer to decide which entry facts can be kept. A loop needs all possible changes on returning paths.
  A check inside the body also needs the order of changes within one expression.
* `AbstractArgumentValues:20–90` asks a deliberately stricter question about every source of a local and every way to lend it out.
  A single exposure anywhere can defeat an exact construction. This is why making every proof use just the current local assignment would be wrong.

[Step 5 places](../backend/staged/notes/step5-places.md#corrections) P-E4–6 report that redirecting a reference, replacing a fresh receiver
and selecting a suffix after a pack each went from printing `9` to MIST0272.
[Step 5 writes](../backend/staged/notes/step5-writes.md#corrections) W-E2 and W-E5 report the captured suffix and rebound exposure fixes.
Those are earlier measurements. Their shared producers still feed `R/ReturnedStorage:96,183`, `R/BodyHolders:235`, `R/UnseenWrites:83` and
`AbstractArgumentValues:24`. The remaining split is what each reader does **after** it knows the place, argument and write.

## A wrong answer observed during the read

```mist
using Standard;

type Zero = int >= 0 and <= 0;

public class Program
{
    int x;
    int P { get { x = 9; return 0; } set { } }

    static int Need(Zero n) { Console.WriteLine(n); return n; }

    void Run()
    {
        x = 0;
        P += Need(x);
    }

    public static void Main(string[] args) { new Program().Run(); }
}
```

I built the CLI in the isolated checkout with `taskpolicy -a dotnet build Source/Mist.CLI --no-restore` after restoring.
I used the source above as `Program.mist` in a scratch project with just `name = "GetterProbe"` in `mist.toml`.
The generated app asked for .NET 10.0.16. The host had 10.0.13 and 11.0.1, so I allowed the next major runtime for both runs.

```sh
DOTNET_ROLL_FORWARD=Major taskpolicy -a Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist run spikes/architecture/GetterProbe --quiet
```

| Line 15 | Exit | Observation |
|---|---:|---|
| `P += Need(x);` | 0 | stdout `9`, empty stderr |
| `var old = P; Need(x);` | 1 | empty stdout, MIST0272 at 15:27, “Cannot assign 'int' to 'Zero' without proving its refinement '== 0'” |

The getter executes before `Need`. The proof of zero should end before the argument is read, as it does in the control.
`Flow/FlowGraphBuilder.Conditional:144–155,173–178` schedules the read, operand and store.
`Flow/FlowContent:189–199,371` already distinguishes the getter from the operator and store.
At the getter, `FactFlow:102–106` checks for effects but only forgets a struct local's members.
`FactFlow.Objects:45–56` requires a local receiver, and `FactFlow.Objects:15 FollowObjects` skips this run step.
The general field reset at `FactFlow:121–124` comes after the operand. A separate getter evaluation goes through
`FactFlow:161–171,547–555`. This is a timing error even with the correct target. I removed the scratch project and made no compiler changes.

## Decision inventory

Each row names an answer, its inputs and the functions that supply it. **General** means the same rule handles all inputs,
**list** means a choice by form or name, **mixed** means a shared decision with such a list at its entrance or exit.
Counts of arms exclude the default unless stated. One `case` or switch arm counts once even when it matches several forms.
For a sequence of checks I give the list or count the outer checks. Diagnostic numbers carry the `MIST` prefix.
The last columns give test cases and targeted commits. [The inventory](proofs.tsv) gives the classes, individual methods, declared tiers,
case counts and every quoted commit subject by the same row key. A test goes under its primary question once. Supporting rows are cross-referenced.

### What a type or predicate promises

| Key | Answer and inputs | How and where | Cases | Commits |
|---|---|---|---:|---:|
| P1 | Which whole values and named bounds does a predicate admit, including through an alias? | Mixed. `R/Requirement:21 Of` has 11 cases, `:100 OfType` follows bases, `:259 Symbol` has 8 forms, `:301 Closed` fills names. `R/Admitted:63–141` combines the results. | 64 | 1 |
| P2 | Does this literal satisfy the predicate, fail it, or give no answer? | Mixed. `R/LiteralValue:13 Of,46 ConvertedTo`, `R/LiteralPredicates:70 Decide` (7 arms), `:85 Compare,131 Match`. Includes the match time limit. | 170 | 3 |
| P3 | Which floating or decimal values can meet a type or the literal part of a bound? | Mixed. `R/RealRequirement:25 OfType,43 Of` (6 cases), `:94 LiteralPart`. `R/RealSet:44 Compare,155 Not,174 ConvertedTo` keep exceptional values and precision. | 38 | 1 |
| P4 | Is a declaration empty? Can storage start with its default? | General empty check on known limits, `R/EmptyRefinements:12 AdmitsNothing`. Mixed default check on intrinsic zero, marked enum or struct fields, `R/RefinedZero:34 Decide,55 Holds`. Unknown is insufficient to promise a default. | 26 | 0 |
| P5 | Could a pattern match, or did earlier arms cover it? | Mixed. `R/MatchedValues:19 Covered,39 IsEmpty,110 Scalar`, `R/MatchedSpaces:28 Of` handles flags and scalars then 6 routes including fallback (optional, union, tuple, text, sequence, members). `R/ValueAlgebra:21 Read` shares 4 combining forms. `R/ConjunctionConstants:12 Narrowed` uses 3 forms of preceding type test. `R/FlagSpaces:42 Read` uses flag containment. The impossibility check allows separate getter reads. | 86 | 10 |
| P6 | Does the chosen implementation keep the promised result (0284)? | General. `RefinementContracts:16 ReturnFinding,75 Judge,192 ReportReturn` reads substituted slot, answer and any stronger result from P8. `R/ContractImplication:11 Proves,87 Invariant` checks both directions for writable references. | 129 | 1 |
| P7 | Did the implementation strengthen a parameter or setter demand (0283)? | Mixed. `RefinementContracts:23 ParameterFinding,35 SetterFinding,127 JudgeParameters` checks ref, real, whole and remaining types. `R/SymbolCorrespondence:26 OfMembers,37 WithParameters` pairs names before `R/ContractImplication:104 Implies`. | 29 | 2 |
| P8 | Can a caller rely on a stronger result than the signature? | Mixed. `R/LiftedReturns:22 Of,48 Lift,73 Returns,104 Produced` reads method, property or indexer results. It needs usable evidence from every return and stops at recursion or async methods. | 20 | 3 |

### What execution establishes

| Key | Answer and inputs | How and where | Cases | Commits |
|---|---|---|---:|---:|
| F1 | What value did this read produce? | Mixed. `FactFlow.Solve:19 Prepare`, `FactReading:26 Read,38 ReadTerm,191 Held,333 Evaluated,374 Holder` use entry promises, saved operands and bindings. `F/Terms:23 ReadNamed,73 Holder`, `F/Term:77 Add`, `F/IntegralTypes:25 Range` handle names, calculations and type limits. `FactFlow:402 Shared,419 Held` allow 3 vs 5 source forms for reference copies vs captures. | 92 | 3 |
| F2 | Can the operation or conversion keep an exact fact? | Mixed. `FactReading:338 Operation` has 4 calculation arms. `F/Exactness:10 Holds,30 Real` checks width and rounding. `FactReading.Bitwise:10 Bitwise,32 BitwiseRange` folds constants or bounds AND and right shift. `R/EnumConstants:28 Read,71 Fits` checks stored constants. | 127 | 3 |
| F3 | What remains possible after paths meet, and has the answer stopped changing? | General for ordinary values. `FactFlow.Join:20 Join,315 JoinKnowledge` pairs old values and combines 14 details. `FactFlow.Equality:7 Same` compares corresponding values. `F/Bag:15,88 Project,293 Join,338 Combined` keeps alternatives together up to 16 (`:7`). D7 handles member paths. | 50 | 1 |
| F4 | Is every way to break this requirement ruled out? | General. `ContractReader:16 Denial`, `F/FactIndex:7 Of`, `F/Bag:122 Relevant`, `F/Chain:41 Prove,100 Pair,77 Without` use the values in the requirement and paths still possible. `F/Budget:5` allows 20,000 derived facts. Exhaustion can produce 0485 via `RefinementFindings:17 Report,89 ReportUnreadable`. | 25 | 0 |
| F5 | What does a real comparison prove, including when it fails? | General within each numeric type. `FactFlow:345 Compared,615 Learn`, `F/RealNumbers:10 Of`, `F/RealFacts:33 Witness,59 Denial,90 Ordered`, `RefinementAnalyzer.Facts:206 ProvesReal`. Failure may mean NaN. | 116 | 1 |
| F6 | Does every possible string meet the requested match? | General. `F/Matching:16 Required,26 Stated,61 Proven` reads equal values, literals and earlier successful matches. `FactFlow.Join:288 Carried` preserves text on paths that saw it. `RefinementAnalyzer.Facts:242 ProvesMatch` supplies the limit. | 34 | 0 |
| F7 | What do a test, a rejected arm or a saved boolean tell us? | Mixed. `FactFlow.Patterns:15 Tested,56 LearnPattern`, `FactFlow.Subject:43 Unchanged` use the original read. `FactFlow.PatternParts:22 LearnParts` has 8 cases. `:94 Every` keeps possible failure paths. `FactFlow.Answers:37 IsAnswer,43 Asked,54 Answer` handles and, or, not and pattern tests. `F/Booleans:5 Initializer` preserves which outcome held. | 73 | 3 |
| F8 | Which Result supplied this payload and did it succeed? | Mixed. `FactFlow.Results:29 PayloadTag` follows 4 wrappers, member and replacement, then a holder. `:9 PayloadCase` proves the tag on the original receiver. `FactFlow.Equality:48,162–177` compares that provenance. | 7 | 1 |
| F9 | Can this narrowed optional still be read (0639)? | Mixed. `FactFlow.Optional:19 MayBeVoid,25 PresenceOf,56 StoreKnownPresence,126 AssumePresence` use conversion, absence, nonoptional type or local. `FactFlow.OptionalBodies:125 Reached` separates possible clears from fills. `FactFlow.OptionalReads:26 CheckOptionalReads` checks callers and later writes. `OptionalNarrowingAnalyzer:32` reports. | 61 | 4 |

### Where proof ends

| Key | Answer and inputs | How and where | Cases | Commits |
|---|---|---|---:|---:|
| W1 | Which names cannot be followed, and which share storage? | Mixed. `R/UnseenWrites:18 Of` has 8 cases for nested bodies, retained refs, calls, construction, rebinding and aliases. `R/BodyHolders:167 Of,194 ExpandUnseen,355 Reached,378 Aliases` spread that loss to affected names. | 78 | 2 |
| W2 | Which other places can this write touch? | Mixed. `R/BodyHolders:104 Reach` (8 arms), `:216 Store` (4 plus fallback), `:235 Created,264 Shared,295 Calls` use fresh allocations and captured locals. `R/WriteReach:38 Covers,50 Or,69 MayShare` check fields, member fields, shared locals and ref parameters by type. | 59 | 2 |
| W3 | What could a returned ref name in this caller? | Mixed. `R/ReturnedStorage:57 Summary,90 Returns` follow calls until no new returns appear. `:96 Through` maps 5 forms back through the receiver and bound arguments, passing others through. `:183 Unassigned` checks redirection. | 48 | 4 |
| W4 | Which facts end now? | List around shared reach. `FactFlow:39 Step` has 21 cases in total. `R/FieldEffects:31 Writes` has 6 arms plus accessor fallback. `FactFlow:455 InvalidateFields,469 End,501 EndAliases,526 InvalidateArguments,547 ApplyWrites,558 Exchanged,597 EndPlaces` handle overlapping sets. `FactFlow.Objects:45 ForgetStructReceiver` has 4 receiver forms, `:64 ForgetImplicitReceivers` has 3 step groups. | 168 | 4 |
| W5 | Is a guarded member still private to this body? | Mixed. `R/ObjectMembers:21 OwnState,72 BuildsPrivate`, `R/ObjectReach:109 Written,132 Keeps` (7 cases for keeping control), `R/ReadingFunctions:16 Of,47 Exposed`, `FactFlow.Objects:15 FollowObjects,146 Lent,161 JoinControlled`. A write forgets a member, an escape also gives up control. | 53 | 1 |
| W6 | What may change on the next trip around a loop? | Mixed. `FactFlow.LoopChanges:14 Of,61 Writes,103 Ends` walks predecessors back from the latch then repeats the 4 write questions above. `FactFlow.Widen:12 PrepareWiden,23 Widen` uses entry facts after 2 rounds (`:10`), relaxing changing limits. | 22 | 2 |
| W7 | Can running a member change this particular value or storage? | Mixed. `./ValueBody:16 Entered,27 Lent`, `./ValueNames:103 PlaceOf,126 ReturnedBy`, `./ValueFlow:71 Solve,102 HoldsAt` follow names and calls. `./ValueWrites:19 By,24 ThroughParameter,29 ThroughReference,37 To,45 Reaches` follow reachable bodies. `:87 Run,113 Read` list 6 call forms and 5 pattern forms. Missing bodies give different answers for a known write and permission to write. | 115 | 5 |

### Where a value must fit

| Key | Answer and inputs | How and where | Cases | Commits |
|---|---|---|---:|---:|
| S1 | Is a check owed, at which step and against what target? | List. `RefinementAnalyzer.Sites:22 NeedsFacts,53 NeedsStoreFacts` (17 arms), `RefinementAnalyzer:136 Judge` (19 cases plus closing and receiver checks), `:104 JudgeTupleElement,126 JudgeOwedRefinement` after evaluation. `ClosingSites:47 Of,214 FindTupleMeetings` have 8 and 6 cases. `TupleRefinementSites:25 Of` collects 4 sets of tuple positions. `./ValueTargets:28 Of` has 20 for assignability, including 1 skipped take. `RefinementAnalyzer.Sites:197 NeedArguments,231 NeedOperands` apply selected parameters and shift width. | 208 | 15 |
| S2 | Does this value meet the refinement? A known violation gives 0271, missing proof 0272, an insufficient known refinement 0273. Anonymous parameter demands use 0276 or 0277. | Mixed. `RefinementAnalyzer.Requirements:14 Need,34 NeedRefinement` checks slots first. `RefinementAnalyzer.Facts:256 ProveRefinement` routes stamped values, numeric requirements or matches. `RefinementDecision:26 Judge,76 Satisfied` and `RefinementAnalyzer:431 Considered,441 AnySatisfied` filter and retry using known values. `RefinementFindings:17 Report,89 ReportUnreadable,108 ReportLiteral` select the message. | 151 | 1 |
| S3 | Which actual value does a bound name? | Mixed. `RefinementAnalyzer.Facts:106 Operands,130 ReadSymbol,280 Reading` substitute arguments and receiver. `:320` constructs 4 forms of field/property reads. `FactReading:436 Symbol` reads the value. `RefinementAnalyzer:456 Read,566 Satisfied` distinguish a bound usable for proof from a known limit usable for reporting. | 56 | 1 |
| S4 | Which union member receives a value, optional payload or tuple? | Mixed. `RefinementAnalyzer.Requirements:34 NeedRefinement` considers plain, present and tuple entries. `RefinementAnalyzer.Slots:19 NeedTuple,148 NeedStored,273 EnterProven,299 Meets` check what the conversion will actually select. `./SlotRefinements:30–58` stores choices and proofs for tuple elements. | 106 | 14 |
| S5 | What location, name, predicate and failing input should the reader see? | Mixed. `RefinementFindings:68 Case,73 ReportPosition,144 Describe,177 Display` has 9 predicate and 30 expression arms. `F/FailingCase:11 Describe,20 Narrowed` uses the failed proof. `RefinementAnalyzer.Facts:99 Named` and `SlotIdentity.Diagnostics:11 Explain` use names that still hold the value. | 101 | 15 |
| V1 | How can a proven value reach the destination and what must be tested? | List. `./ValueConversions:15 Direct,105 Route` have 12 and 16 outer checks respectively, including early exits. `:243 Entered,259 Probes,272 LengthTests,297 KnownTest` read source and target, union choices, tuple positions and fixed lengths. A conversion route alone cannot prove a predicate. | 17 | 0 |

### Lengths, offsets and dependent values

A closing supplies arguments to a generic type or method. A dependent slot takes a value, for example the length in an array type.
Some slots keep a single captured value, others stand for a range of acceptable values. The distinction matters when copying or writing through a reference.

| Key | Answer and inputs | How and where | Cases | Commits |
|---|---|---|---:|---:|
| L1 | Which length survives a creation, call, guard or copy? | Mixed. `R/Lengths:32 Typed,47 Of,66 OfCall` (11 and 3 nondefault arms in the last two). `R/SequenceLengths:10 Of,28 Of,62 CopiesArray` uses resolved operation, then special recognition for ToCharArray, Slice and span construction. `FactFlow.Knowledge:11 LearnSide,52 Sized,78 Length` reads both comparison orders. `FactReading:311 CarryLength` relates copied values. | 108 | 4 |
| L2 | What did an Index or Range capture? | List. `RangeKnowledge:10 Index` has a conversion check then 5 arms and fallback. `:33 Range` lists written range, constructor, StartAt, EndAt and All. `:62 Offset,99 Snapshot` use `R/StoredRange:16 Of,71 SymbolOf` (local, field or property) and the value then held. | 70 | 2 |
| L3 | Does the entire slice fit (0274 definitely outside, 0275 unproved)? | General. `RangeProof:9 Judge,49 Proves` uses captured endpoints and receiver length, a previous validation on that pair (`:33 AfterEvaluation` recognizes GetOffsetAndLength), or proves both ends and order. `R/Lengths:88 SafetyOf,113 Difference` and `RefinementAnalyzer:269 NeedRange`. `FactFlow.Knowledge:83 Refused` avoids repeating a rejected slice via 5 forms. | 154 | 2 |
| L4 | Does an element position fit (0274/0275), or meet the selected parameter (0276/0277)? | Mixed. `RefinementAnalyzer.Sites:108 NeedIndex` handles range, built-in position, user slice, counted from-end or ordinary parameter. `RefinementAnalyzer:287 Reaching,327 NeedElements,357 NeedSliceElements,379 NeedSliceArguments` translate offsets and list patterns. `RefinementFindings:17 Report,73 ReportPosition` distinguish a known bad position from missing evidence. | 130 | 7 |
| L5 | Can this size fill a length even when the type alone cannot (0280 or S2)? | Mixed. `RefinementAnalyzer.Closings:21 JudgeSizes` reads array and stack allocation. `R/ArraySizes:21,26 Fills,31 Refuses,39 Owed` limits the exception to Array, Span and ReadOnlySpan. Check the value against both type limits and the slot promise. | 72 | 5 |
| L6 | Can the return length name a parameter (0280 or S2)? | General. `RefinementAnalyzer.ReturnLengths:22 ReturningLengths,29 HeldLength,41 NeedReturnLength` checks the declared parameter against the array length at entry even for a bodiless method. | 12 | 1 |
| D1 | Is the argument of the right kind and width (0280), or can the forwarded type convert (0281)? | Mixed. `RefinementAnalyzer.Closings:494 DomainFinding` has 7 arms plus refusal. `:517 Fills` uses the declared domain or L5. `:129 ReportClosingFinding,446 ArgumentDomain` spell the actual type (6 named primitives). | 102 | 2 |
| D2 | Does the argument violate the slot promise (0278), or does a forward lack proof (0279)? | General once values are known. `RefinementAnalyzer.Closings:465 DependentFinding,49 RefuseClosing,173 RefuseRelation,199 ProvesForwarded,354 ReportRelation` use the declaration and current facts. `:380 NeedRelations,407 NeedReceived,427 Later` wait for sibling or owner values before `ClosingRelations:65 Judge`. | 63 | 3 |
| D3 | Where is a written closing judged, and which later checks does its refusal settle? | Mixed. `RefinementAnalyzer.Closings:292 Locate,224 JudgeUnplaced,240 JudgeIn,256 JudgeRemaining,267 Judge` map syntax to graph positions and keep refusals by ancestor. `RefinementAnalyzer.Nested:15 ImmutableEntry,63 RecordUncalled,81 RecordLaunch` combine reachable calls or use the declaration. `SlotIdentity.Written:61 RefusedAt` checks the particular site. | 68 | 8 |
| D4 | Do the held and demanded slots agree (0640), including a nested refinement (0641)? | Mixed. `SlotIdentity:53 Judge,188 Fit,348 Prove,480 Alike,552 Pairs` use the reaching types, captured values and direction. `Alike` handles both known, left, right or neither. `SlotIdentity.Refinements:24 UnprovenRefinement` checks inner demands. `RefinementAnalyzer.Slots:196 ReportClosing` reports. | 123 | 6 |
| D5 | Which receiver value supplies the member's own slot? | Mixed. `SlotReads:35 ReceiverRead,63 Read,124 Reaching` follow the selected path. `FactFlow.Receivers:16 AtCall,53 ReceiverStorage` distinguish an evaluated object, current struct storage and a defensive copy. An open parameter may need both readings. `RefinementAnalyzer.Slots:168 NeedSignature` also checks method groups. | 141 | 14 |
| D6 | Which slots does a result or copy keep? | Mixed. `SlotReads:308 Created,382 MemberResultSlots,412 Returned,442 Carry`, `SlotReads.Copies:18 TupleElement,52 Copy` and `FactFlow:192 Select,296 CarrySlots` handle computed results, saved members and tuple positions. Copy before the first read must still work. | 68 | 7 |
| D7 | Which member facts agree across branches or loop trips? | Mixed. `FactFlow.Join:186 SlotPaths,224 KeepSlotEqualities,263 ProvesSlotEquality` trace slot, tuple field and stable member paths. `FactFlow.Widen:96 CarryLoopSlots` rebuilds retained paths, equality and the need to read declared facts again. | 68 | 7 |
| D8 | Which operand or tuple part supplied a slot? | Mixed. `SlotIdentity:79 Parts,95` lists coalesce and switch twice. `SlotIdentity.Tuples:20 Elements` follows positions. `RefinementAnalyzer.Slots:90 Replayed,191 Met` provides saved evaluation states so a later write cannot change an earlier argument. | 60 | 8 |
| D9 | What can a runtime test assume about a captured slot? | General. `SlotReads:176 Keep,183 Handed,528 LearnPattern,567 Tested`, `RefinementAnalyzer.Slots:100` and `./SlotRefinements:61 Keep,66 Of` use values at declaration across reaching paths. An unsolved capture supplies no evidence. | 10 | 2 |
| D10 | Does a static use require a missing slot value (0630)? | Mixed. `StaticThroughRefinementAnalyzer:15 Analyze`, `StaticThroughRefinement:27 Judge,69 Implicit,102 Member,145 Own` follow initialization, calls and storage. `Own` has 5 cases then inspects expression, pattern or local type. | 20 | 4 |


### Constraints and abstract types

| Key | Answer and inputs | How and where | Cases | Commits |
|---|---|---|---:|---:|
| C1 | Does a concrete argument meet a declared constraint (0178, clone refusal 0506)? | Mixed. `ConstraintAnalyzer:23 Analyze,294 DecideArgument,302 Judge` read closings including aliases, pack lengths and projected receivers. `:363 Decide,403 Satisfies` dispatch clone, type, constructor or keyword. `:497 Keyword` has 11 declared alternatives, `:520 IsReadonlyArgument,538 IsValueShape` have 8 and 4 arms. | 118 | 7 |
| C2 | Does a forwarded parameter promise enough (0178)? | Mixed. `ConstraintEntailment:22 Decide,50 Entails,62 Guarantees` follows type bounds with a cycle guard, or tests a constructor or keyword. `:126 GuaranteesKeyword` adds 4 implications to explicit promises. | 84 | 2 |
| C3 | Do two supplied bounds mean the same thing here? | List. `ConstraintEntailment:156 Same,191 SameEnclosing,196 SameValue` compares 16 pairs of forms including refusals. Compare `ClosingIdentity:59 ShapeOf` (10 arms). A refined type's declaration and base suffice in the former. The latter also tracks the arguments used to close it. | 41 | 2 |
| C4 | Can a matching constructor supply a value (0179, 0629)? | Mixed. `ConstraintAnalyzer:107 CheckedConstraints,114 ForwardedConstructorRefusals,351 ReportNoValue,572 HasConstructor,620 HasImplicitParameterlessConstructor` use declared constructors, implicit defaults and type of creation. `ConstraintEntailment:120 GuaranteesConstructor,149 SameSignature` compares normalized parameter lists. | 64 | 5 |
| A1 | Does an abstract default call have a single implementation (0631)? | Mixed. `AbstractDefaultCallAnalyzer:23 Analyze,86 Ambiguous,94 Rivals` examines calls and method groups. `AbstractClosingCalls:12 Judge,69 HaveDifferentAnswers` compares candidate answers when dependent arguments matter. | 28 | 5 |
| A2 | Which closed view does this conversion pick? | Mixed. `SlotIdentity.Abstracts:19 Abstract,129 Widened` considers rivals against actual slots. Three failures cover ambiguity (0631), missing exact input (0632) and widening the same definition (0633). `RefinementAnalyzer.Slots:196 ReportClosing` reports them. | 10 | 1 |
| A3 | Does the actual value prove an exact abstract argument (0649), including signatures and returns (0652, 0651)? | Mixed. `AbstractArgumentValues:20` collects sources and exposures from bindings, returns, calls or creations, and direct writes. `:65 ProvesExact,93 ProvesComposite` follows locals, then checks optional, call, method group, lambda and tuple. `AssignabilityAnalyzer:164 Check,220 NeedsExactAbstractArgument` consumes the answer. `AbstractSlotViews:36 CheckSignature,47 SignatureMismatch,129 Elements,161 CheckReturns` inspects optional, tuple, function, array and task views. | 23 | 4 |

## Which tests repeat a decision?

I count **about 53 decisions** at the level above, one per key. This estimates what the tests protect. A different message for a definite violation and for a missing proof can come from the same question. I split reading a saved endpoint from proving a slice fits, since the former can go wrong while the latter is sound. A method checking several things goes with its main assertion. A theory stays together.

| Selection in `proofs.tsv` | Classes | Methods | Cases | Tier 1 | Tier 2 | Tier 3 | Tier 4 | No tier |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| prefix | 69 | 525 | 1,936 | 950 | 779 | 0 | 4 | 203 |
| runtime | 77 | 575 | 952 | 366 | 533 | 53 | 0 | 0 |
| Assigned paths together | 146 | 1,100 | 2,888 | 1,316 | 1,312 | 53 | 4 | 203 |
| extra | 53 | 368 | 1,397 | 506 | 756 | 0 | 20 | 115 |
| All sampled | 199 | 1,468 | 4,285 | 1,822 | 2,068 | 53 | 24 | 318 |
| Just the proof rows above, including extras | 163 | 1,264 | 3,966 | 1,604 | 2,020 | 0 | 24 | 318 |

* Relative to `Test/Mist.Tests`, I took test files matching `^ProgramAnalysis/(Facts/|Refinement|Refined|Constraint|Fact|Range|Dependent|Value)` and all of `RuntimeDependentValues/`.
  `extra` is the listed selection of related classes under other names, such as `WriteReachDecisionTests`. This is a sample outside the named paths.
* I leave X1 (38, adjacent analysis such as accessibility, value endings and coverage) to rules and ownership, X2 (261, binding, classification, type spelling and related contracts) to model and edges, and X3 (20, other returned reference rules) to effects and rules. That leaves 2,589 proof cases in the assigned paths.
  I leave `Flow/ValueEndings`, `Content/ValueActions` and `Content/ValueConversion` to rules and ownership.
* Counted from declarations. One case per Fact or Property, one per InlineData or supplied MemberData row. The providers are Sites (6), Orders (6), Depths (2), Targets (2), ReadElements (8).
  A property counts once regardless of draws. The tier comes from the class or method Trait. The line points at the method's attributes. I did not run the suite or use discovery.
* Untiered in the assigned paths are `RefinementDecisionTests` (172), `RangeBoundSnapshotTests` (10), `RangeLengthFactsTests` (9) and `RefinedReferenceContractDecisionTests` (12).
  The extra cases without tiers come from `AdmittedTests` (13), `LiteralPredicateDecisionTests` (81), `LiteralPredicateEvaluatorTests` (11) and `RealRequirementTests` (10).

To reproduce every group, including the largest, run from the repository root. The columns give key, methods, cases, tiers 1–4, untiered and classes. For the summary rows, keep the indicated samples or drop the X keys and group the same columns together.

```sh
awk -F '\t' 'NR>1 && $2!="history" {print $1,$3,$4,$5}' spikes/architecture/proofs.tsv |
awk '{k=$1; if (!seen[k,$2]++) names[k]=names[k]" "$2
      methods[k]++; cases[k]+=$4; tier[k,$3]+=$4}
     END {for(k in cases) print k,methods[k],cases[k],tier[k,1]+0,tier[k,2]+0,tier[k,3]+0,tier[k,4]+0,tier[k,"-"]+0,names[k]}' |
sort -k3,3nr
```

The largest proof groups show where repeated shapes can hide genuinely different cases.

| Key and cases | What varies |
|---|---|
| S1 208 | **Site repeats.** In `FlattenedArgumentRefinementTests:55`, call, creation and initializer submit the same kinds of argument. The mapping into the parameter is a separate risk. |
| P2 170 | Literal type, conversion, comparison, full match and unknown results. A rounded value or a timed-out match can change the answer. |
| W4 168 | Receiver, alias, timing and kind of write. The probe shows why a getter during an update deserves a separate check. |
| L3 154 | Which endpoints and length are known together, and whether a stored range still describes them. |
| S2 151 | **Site repeats mixed with real differences.** `RefinementValueRefusalTests:86` supplies 67 examples to the same check. Keep the distinction between a known bad value, missing evidence and a weaker contract. |
| D5 141 | Whether arguments can replace the receiver, whether a copy is made, and when the slot is read. |
| L4 130 | From-end and ordinary positions, slices and user parameters need different checks. |
| P6 129 | Result promises across dispatch and writable reference contracts. Return alone needs only one direction of proof. |
| F2 127 | Width, sign, overflow and rounding change what can be learned. |
| D4 123 | Which value filled each slot and whether the destination admits that value. |

**Identical inputs even before restructuring.** In `RefinementValueRefusalTests:154–286`, the names for argument, constructor argument, assignment, cast and return all supply the same unproven local and target to `RefinementDecision.Judge` (lines 92, 105, 144–146). There is no call, assignment, cast or return in that decision.
The same happens for `adult-literal7` (98, 99, 125), `adult-to-drinking` (89, 129, 139) and `not18-literal18` (93, 94, 114). These 14 rows exercise 4 inputs. Keep one of each at this tier. Check site routing in S1. Other rows use the case name to change the input at lines 207–213 and 253, so dropping every repeated scenario would be unsafe.

**Two more groups with real site differences.** Remove just the first input column, retaining expected diagnostics. The 30 S4 rows become 11 different rows and the 24 S1 rows become 11. That gives 19 and 13 repeated setups to consider once site selection has its own proof. This check says nothing about redundancy of the site selection tests themselves.

```sh
cd Test/Mist.Tests/ProgramAnalysis
sed -n '404,433p' RefinedPositionProofTests.cs | cut -d, -f2- | sort -u | wc -l
sed -n '56,79p' FlattenedArgumentRefinementTests.cs | cut -d, -f2- | sort -u | wc -l
```

**Other shape candidates.** In `RuntimeDependentValues/UnknownMemberResultFlowTests:30,71`, the 9 result and 8 join cases repeat the same guarantee for different member declarations.
Keep cases that replace the receiver or change which branch reaches the use. `CaptureOrderRelationFlowTests:91,99` checks the same 6 declaration orders for each outcome. Once each relation waits for its inputs, test ordering at that single point.
By comparison, `WriteReachDecisionTests:15` (48), `ValueWritesTests:57,115` (52 and 40) and `RangeIndexMemberDecisionTests:19` (13) vary which storage is written, how a reference comes back or when a value is saved. Collapsing each to a single example would lose evidence.

## How the lists grew

I read subjects by path with `git log --format='%h %s' -- <files>`. For a repeatable combined list, run in `Source/Mist/ProgramAnalysis` with zsh.

```sh
git log --no-merges --format='%h %s' 0afa3276c -- Rules/{Abstract*,Constraint*,FactFlow*,Range*,Refinement*,FactReading*,FactState,SlotIdentity*,SlotReads*,ClosingSites*,ClosingRelations*,StaticThroughRefinement*,TupleRefinement*}.cs Refinements Facts Value*.cs SlotRefinements.cs
```

Of 451 non-merge subjects I counted 211 as targeted additions or corrections. I assigned a commit once, to the main answer whose inputs, exceptions or reporting gained a case.
I left out general mechanisms, moves, cleanup and subjects too broad to attribute. These are estimates from subjects and paths. A zero means I could identify no such entry.
The TSV quotes every subject counted, including all the examples for decisions with fewer than three. The following prints up to three examples per decision.

```sh
awk -F '\t' '$2=="history" && ++n[$1]<=3 {print $1,$3,$8}' spikes/architecture/proofs.tsv
```

* **S1, MIST-3047.** `ccf5f57fc` “Prove an expression-bodied lambda's result against its refined return type”, `4027c2f5a` “Prove an array literal's elements against a refined element type”, `2a3e190c2` “Prove a switch expression's arm values against a refined result type”. Same debt each time, another position in which to discover it.
* **D7, MIST-2674.** `b6e2ec5d4` “Keep one-sided receiver slot facts at joins”, `9364aa192` “Relearn retained slot bounds after loop widening”, `84195a7a5` “Preserve proven receiver slot equality at joins”. Keeping a path, its declaration and its equality have been separate fixes.
* **W3, MIST-1622 and MIST-1624.** Review rounds R2 to R4 went through call frames (`fd097711e`), extension receivers (`7fcc3c565`) and recursive returns (`42eac270f`).
* **W4, MIST-4493.** After `48426874d` introduced tracking for struct locals, `1eae0404f` covered implicit calls and `bdba79c9f` covered the compound getter on a struct local. The class field in the probe still survives until the store.

## State carried outside the current step

| Producer and reader | What travels and why it matters |
|---|---|
| `FactFlow:27–30,54,211 CompoundReads` → `:118–120`, `RefinementAnalyzer.Facts:63 CompoundValue` | An index from every descendant of a right operand to the enclosing updates lets the first evaluated descendant save the old value in `FactState.CompoundInputs`. Flow and the check each build the operation again. A read step with an explicit result could supply both. |
| `FactFlow.Answers:12–54`, `FactFlow.Objects:64–105` | Maps connect a boolean answer to its first operand and a count read to its index. A third map caches which struct locals an implicit call can write. These keys supply timing that readers cannot get from the final expression alone. |
| `RefinementAnalyzer.Slots:29–33,50–62,90–105,191 Met` | The checker remembers evaluated parts and refusals during replay. Tuple parts get the state after their step from the callback. For other parts and captures it runs transfer again. It also adjusts the receiver with `AtCall`, as does `FactFlow:165`. Replay could hand over the states before the step, at the call and afterwards. |
| `RefinementAnalyzer.Closings:218–220,267` → `SlotIdentity.Written:61` | A table of sites, a set already judged and a map of refusals allow a hoisted call to use a later signature's verdict. Keep this ordering explicit if changing replay. |
| `FactFlow.OptionalReads:36–79`, `RefinementAnalyzer.Nested:35–49` | The first callback saves the incoming state for the second. Which closures were seen, which locals lost presence and which calls lead to a body together decide the nested entry. |
| `./ValueNames:147,217 Under`, `./ValueFlow:139 Follow,152 Judge,184 Given` | A temporary predicate is installed and restored in a finally block. A separate field says which body is running. Looking up a returned reference can nest those temporary changes. |
| `./SlotRefinements:23–66` | Four dictionaries publish captured limits, chosen entries, present entries and proven tuple elements. This is useful explicit output. Later readers need the same choice the prover made. |
| `F/Value:11,22` → `F/Chain:100 Pair,199`, `F/Bag:54,76` | Values share a cache through their creator. Bags also keep local results. A hit still spends the recorded proof budget. `R/LiftedReturns:18` guards against following a recursive return forever. Keep these caches local to the analysis. |
| `F/IntegralTypes:12`, `R/EnumConstants:78`, `R/ArraySizes:21` | Two static tables name the same 9 primitives. The enum reader deliberately stops at the signed limit for ulong. The 3 sized type names define an exception. These tables carry policy, with no values from a previous run. |

I found no thread-local handoff in this scope (`rg ThreadStatic` over the history paths above). The main risk is reconstructing the time of a read in several consumers.

## Ranked changes

I rank by how many independent places would stop having to recognize the same event and the cost of missing it.
Each count below covers the named functions whose duplicated work would move, the files they occupy and the cases to review from the keyed rows.
They are **review counts**. The 10 duplicate refusal cases above can be consolidated directly. The other 32 repeated setups depend on separate coverage of site selection.
Task estimates include tests at the decision and, for body walks, through that module.

### 1. Give each step one description of what it might change

**10 functions in 3 files, W4 and W6, 190 cases.** `FactFlow` Step, InvalidateFields, InvalidateArguments, ApplyWrites, Exchanged, EndPlaces.
`FactFlow.Objects` ForgetStructReceiver and ForgetImplicitReceivers. `FactFlow.LoopChanges` Writes and Ends.

Use the member runs already in `FlowContent`, the places already supplied by Content, and the existing reach checks.
For each step describe the possible field changes, receiver writes, argument writes and direct replacements. Resolve aliases against the incoming state.
Flow applies these changes in order. A loop collects the same possible changes on paths back to its header.
In the probe the getter can write the current object's fields. End the proof of `x` at the getter. Keep the getter's result to compute the update, and handle the setter separately.
First correct this timing and prove it on a hand-built body with a writing getter and a harmless one. Then share the description.
**Risk** is forgetting too much for a fresh unrelated receiver, or keeping a ref after redirection. **4–6 tasks**, including a correctness fix under the existing contract. No language decision.

### 2. Let the checks themselves determine whether a body needs proof

**5 functions in 3 files, S1, 208 cases.** `RefinementAnalyzer.Sites` NeedsFacts and NeedsStoreFacts, `RefinementAnalyzer` Judge and JudgeOwedRefinement, `RefinementAnalyzer.Slots` NeedsFactsInOrBelow.

Produce the value, target, position to blame and time to check it once, alongside the existing closing and tuple sites.
A body with any such request needs evidence. For a switch arm that fills a positive result, put the request at that arm's evaluation. Replay checks only the arm that ran.
This removes the need to remember the same site in the fast filter. **Risk** is doing work for dead branches, missing nested uses or checking a tuple after another argument changed its source.
**3–4 tasks**, restructuring only.

### 3. Carry a slot's origin through copying and merging

**6 functions in 5 files, D5–D7, 277 cases.** `FactFlow` CarrySlots, `SlotReads.Copies` Copy, `FactFlow.Join` SlotPaths and KeepSlotEqualities, `FactFlow.Widen` CarryLoopSlots, `FactFlow.Receivers` AtCall.

Represent the route from an evaluated owner to its stable member, tuple position and slot. Follow the same route when copying, matching incoming paths and retaining facts for the next loop trip.
If one arm first reads a readonly member and the other keeps the very same receiver untouched, the second can supply its declared bound even without a prior read.
Keep a stronger equality only if both paths prove it. **Risk** is confusing a struct's current storage with the defensive copy taken before the arguments, or treating a fresh getter result as stable.
**4–5 tasks**, restructuring only.

### 4. Choose the destination and return the proof together

**6 functions in 4 files, S2 and S4, 257 cases.** `RefinementAnalyzer` Considered and AnySatisfied, `RefinementDecision` Judge and Satisfied, `RefinementAnalyzer.Requirements` NeedRefinement, `RefinementAnalyzer.Slots` EnterProven.

Build the candidates once using the selected conversion. Ask for evidence once per candidate. Return the selected entry or the reason for refusal with its supporting value.
For an unproven integer entering a union with a plain integer member and a positive integer member, the plain entry can accept it. Record that entry directly.
**Risk** is changing which candidate wins, whether an optional payload is checked or which failure is shown. Preserve the difference between a declaration already refused and a value that lacks proof.
**3–4 tasks**, restructuring only.

### 5. Share the calls that can reach a nested body

**5 functions in 3 files, W1, F9 and D3, 207 cases.** `R/BodyHolders` Functions, `FactFlow.OptionalBodies` Index and ClosureAt, `RefinementAnalyzer.Nested` LaunchOf and LaunchedBy.

Give each graph its reachable nested calls, ways a function can escape, and captured places. Each reader then asks its own question.
If a local function clears an optional and a second function calls it, both the presence check and the write check can follow the same call.
**Risk** is treating a function handed away as though it ran only at a known call, or discarding a declaration whose body has no callers. **3 tasks**, restructuring only.

### 6. Describe intrinsic operations where the member is identified

**6 functions in 3 files, L1 and L2, 178 cases.** `R/SequenceLengths` both Of overloads and CopiesArray, `RangeKnowledge` Index and Range, `RangeProof` AfterEvaluation.

Extend the existing operation description used at `R/SequenceLengths:36`. A resolved span Slice tells analysis which argument gives the length. A resolved Index.FromEnd supplies a magnitude and direction.
Keep the snapshot of that magnitude in flow. **Risk** is granting a user method with the same name a library guarantee or losing the static form of an extension.
**2–3 tasks**, restructuring only.

### 7. Pass the current body and the names it holds explicitly

**4 functions in 2 files, W7, 115 cases.** `./ValueNames` Under and ReturnedBy, `./ValueFlow` Follow and Given.

Pass the current body and the test for which names still hold the value along each nested lookup. For a returned reference through a local function, the inner lookup gets the caller's test restricted to names still held at the call.
**Risk** is confusing a possible write with a proven change or losing the outer restriction in a recursive call. **2 tasks**, restructuring only.

## What I would keep

* **Value identities, the flow solver and bounded proof search.** The copy example above works because facts describe values. `F/FactIndex:7 Of` already tells the prover which facts mention a value. `F/Chain:41–74` distinguishes failure to finish from success. Keep that distinction and the cost charged on a cache hit.
* **Separate kinds of evidence.** `R/Requirement:21`, `R/RealRequirement:43`, `R/LiteralPredicates:70` and `R/RefinedZero:55` all read combinations of predicates. Their questions differ. An unknown part can leave a literal result decided by another operand, while a named bound still needs a value at the call. Keep the shared forms in `R/ValueAlgebra:21` where they fit. Retain the special rules for rounding and NaN.
* **The constraint keyword table and the distinction between a guarantee and an example.** C1 directly describes the language. C2 has to prove the guarantee for every permitted argument. Similarly, using one type comparison everywhere would first require settling what to do with the closing arguments in C3. I found no wrong answer there.
* **Shared place, argument and member descriptions.** The Step 5 work already supplies the inputs. The highest return comes from using them at the correct step, once, with the same meaning for every reader.
