# Facts used by the staged C# emitter

A fact describes what a Mist program does. A different target would need
the same answer to preserve the result. The tree, selected declarations,
types, substitutions and written modifiers are inputs. Queue keys, closed
copies, generated names, layouts, C# wait safety and folding are emitter
choices. See [the stage contracts](STAGES.md) for those.

The 91 rows count questions, grouping overloads or a checker’s inverse
lookup with the original question. Locations are representative calls in
`Source/Mist/Backends/CSharpTranspiler/Staged/` at `be0fb6b9c`. Stage numbers
are local to that tree. Files with shared signatures or type operations
live in `Data/`. The coordinator is `StagedProgram.cs`. A location in the
coordinator or a shared file is attributed to the stage using the answer.

## Passed through the door

These 23 questions use existing answers. `Facts/ProgramFacts.cs` adapts
analysis, including its shared model helpers. Two rows explicitly identify
helpers defined in `ProgramModel`. The other producers are relative to
`Source/Mist/ProgramAnalysis/`. Lifetime queries on `IReleaseDuties` use
`Facts/Provisional/ReleaseDuties.cs` to project the plan into emitter data.
A pure projection counts here. A decision that adds a condition appears
in the next table.

| ID | Question | Stage and reader | Producer | Other analysis or shared input |
| --- | --- | --- | --- | --- |
| A01 | Which entry method starts the program, or is there none? | 2 · `StagedProgram.cs:16` | EntryPointSelection.Of (`EntryPointSelection.cs:25`) | Single selection. Unsupported entry shapes have a separate emitter refusal. |
| A02 | Which supplied virtual slots does this class override? | 2 · `StagedProgram.cs:27`, `CloseDeclarations.cs:272` | NativeSlotFills.Of (`NativeSlotFills.cs:46`) | NativeSlotFills supplies the filler identities. |
| A03 | Which nodes belong to this bound body, including children below a refusal? | 2, 3 census · `StagedCensus.cs:24`, `BodyLowering.Census.cs:94` | BodyWalker.DescendantsAndSelf and ChildrenOf (`BodyWalker.cs:37, 21`) | Shared traversal. The census chooses to count statements excluding blocks. |
| A04 | What lifetime plan belongs to this original block and method? | 1 · `AnalysisHandoff.cs:39` | Flow/LocalLifetimes.Plan under FlowGraphs.Enter (`Flow/LocalLifetimes.cs:182`) | PurityJudge.ExitDrops also examines exits for effects. |
| A05 | Does the method own its receiver and under what identity? | 1 · `AnalysisHandoff.cs:37` | Flow/OwnedReceivers.Of (`Flow/OwnedReceivers.cs:15`) | LentValues.TakesThis supplies the underlying test. |
| A06 | Which receivers are fresh for this root? | 1 → 3 · `AnalysisHandoff.cs:38`, `BodyLowering.Temporaries.cs:19` | Flow/FreshReceivers.Within (`Flow/FreshReceivers.cs:27`) | LentValues.HeldReceivers considers related loans. |
| A07 | Which values are lent inside this root? | 1 → 3 · `AnalysisHandoff.cs:38`, `BodyLowering.Temporaries.cs:19` | Flow/LentValues.Within (`Flow/LentValues.cs:322`) | LentValues.Repeated and Once aggregate roots. |
| A08 | Which loans initialize this local? | 1 → 3 · `AnalysisHandoff.cs:38`, `BodyLowering.Temporaries.cs:19` | Flow/LentValues.Initializing (`Flow/LentValues.cs:183`) | LentValues.LoanedBy also examines declarations. |
| A09 | Which initializer receivers already have a hold? | 1 → 3 · `AnalysisHandoff.cs:38`, `BodyLowering.Temporaries.cs:19` | Flow/LentValues.InitializerReceivers (`Flow/LentValues.cs:189`) | Same family as Initializing. |
| A10 | What discipline does the closed type carry? | 3 · `TypeClasses.cs:106` | OwnedTypes.DisciplineOf (`OwnedTypes.cs:346`) | OwnedTypes.Substructural is related. LocalLifetimes.IsRelevant also considers endings. |
| A11 | Is this an owned value under the clone derivation? | 3 · `TypeClasses.cs:111` | OwnedTypes.IsOwnedValue (`OwnedTypes.cs:127`) | OwnedTypes.IsOwnedType and IsCopyable distinguish other ownership questions. |
| A12 | When must the owned receiver be released? | 3, check · `BodyLowering.Releases.cs:21`, `BodyPaths.Index.cs:388` | LifetimePlan.ReleaseOf on the receiver key (`Flow/LifetimePlan.cs:153`) | PurityJudge.ExitDrops independently collects effects. |
| A13 | Who owns the parameter on entry to the body? | 3, check · `BodyLowering.Releases.cs:32`, `BodyPaths.Steps.cs:142` | LifetimePlan.EntryOf (`Flow/LifetimePlan.cs:298`) | ChainLifetimes.AtBody describes the handover from delegation. |
| A14 | Was the local task read, watched or handed on? | 3 · `BodyLowering.ReleaseActions.cs:79` | LifetimePlan.TaskOf (`Flow/LifetimePlan.cs:201`) | ReplacedTasks and TaskHandovers track task use. |
| A15 | Which constructor fields need replacement flags? | 3 · `BodyLowering.Releases.cs:45` | LifetimePlan.ReplacementFields (`Flow/ReplacementLifetimes.cs:117`) | Same replacement plan. |
| A16 | Was the target empty, constructed or path dependent before this store? | 3, check · `BodyLowering.Releases.cs:196`, `BodyPaths.Index.cs:411` | LifetimePlan.ConstructionBefore (`Flow/ReplacementLifetimes.cs:124`) | LocalLifetimes.PlanConstruction computes it. Rules/StorageDefaults considers initial state. |
| A17 | Which owner changes after evaluation or transfer, under which gate? | 3, check · `BodyLowering.Releases.cs:133`, `BodyPaths.Index.cs:480` | LifetimePlan.MarksAfter including atArgument (`Flow/LifetimePlan.cs:263`) | The checker queries both phases of the same marks. |
| A18 | Which side of a swap receives which ownership state or source? | 3, check · `BodyLowering.Exchange.cs:51`, `BodyPaths.Index.cs:483` | LifetimePlan.SwappedAt (`Flow/LifetimePlan.Swaps.cs:15`) | LocalLifetimes.Swaps records it. |
| A19 | Which owner is rearmed by replacement? | check · `BodyPaths.Index.cs:482` | LifetimePlan.Replaces (`Flow/ReplacementLifetimes.cs:119`) | The checker matches the owner by identity. |
| A20 | Did delegation hand a parameter on? | 3 · `BodyLowering.Calls.cs:191` | ChainLifetimes.Of and AtBody (`Flow/ChainLifetimes.cs:44`) | ChainLifetimes.Hands also gives an argument view. |
| A21 | Does storage itself require a drop? | 1, check · `AnalysisHandoff.cs:39`, `BodyPaths.Index.cs:142` | ProgramFacts.Duties scopes ProgramModel/Construction/DropSynthesis.Droppable (`ProgramModel/Construction/DropSynthesis.cs:99`) | FlowGraphs.SynthesizesDrop and SlotFillers.HasSynthesizedDrop concern synthesis. |
| A22 | Would analysis supply a drop member for this type? | 1 · `AnalysisHandoff.cs:39` | FlowGraphs.SynthesizesDrop via ProgramFacts.Synthesizes (`Flow/FlowGraphs.cs:101`) | SlotFillers.HasSynthesizedDrop also queries synthesis. |
| A23 | Does this invocation explicitly wait for a task and which operand is it? | 3 · `BodyLowering.Calls.cs:16` | ProgramModel/TaskResult.Dropped, shared with analysis (`ProgramModel/TaskResult.cs:62`) | Flow/PatternSuspensions, TaskHolders and ReferenceReceivers consume the same model helper. |

## Provisional answers

Each of these 51 decisions belongs in analysis eventually. Only the door
uses the implementations in `Facts/Provisional/`. The ranges below count
physical lines of the named methods, signatures through closing braces.
They exclude imports, surrounding types, adapter methods and shared data.
A helper counted with one row can serve other rows. “Partial” means a
related answer exists at a different granularity or for a different
purpose. “No” records a search result within analysis, without inferring
a language rule from absence.

| ID | Question | Stage and reader | Provisional implementation | Does analysis also answer it? | Lines |
| --- | --- | --- | --- | --- | --- |
| P01 | Which instance methods carry over to the derived owner? | 2 · `MemberTable.cs:30` | `Dispatch.cs:15–19` | Partial. SlotFillers.Answers treats slots, without this copy list. | 5 |
| P02 | Which binding wins when the parent also has an answer? | 2 · `MemberTable.cs:34` | `Dispatch.cs:21–25` | Partial. DefaultSlots.Answering and SlotFillers.Answers consider competing answers. | 5 |
| P03 | Which method or getter fills a contract slot, including defaults and mappings? | 2 · `CloseDeclarations.cs:343` | `Dispatch.cs:27–90` | Partial. Rules/ConformanceAnalyzer.Fillers, ConformanceAnswers.Method and Property pick fillers. SlotFillers.Answers also enumerates method answers. The recursion and fallback live here. | 64 |
| P04 | Which writer supplies the slot bindings of an inherited body? | 2 · `CloseDeclarations.cs:125` | `Dispatch.cs:93–103` | Partial. DefaultSlots.Answering and Rules/AbstractDefaultCallAnalyzer cover defaults, without the first concrete writer table. | 11 |
| P05 | Which body does this call or property read run on this receiver? | 3, check · `BodyLowering.Calls.cs:96`, `BodyLowering.Places.cs:172`, `BodyLowering.Deferred.cs:48`, `BodyShape.cs:363` | `Dispatch.cs:105–131` | Partial. BoundSlots.Rechosen, DefaultSlots.Answering and SlotFillers.Of consider possible dispatches. | 27 |
| P06 | How is the parameter explicitly passed? | 2, 3 · `BodyLowering.cs:71`, `BodyLowering.Calls.cs:237` | `Passings.cs:10–18` | Partial. Ownership/UsesTable.Calling.cs reads modifiers for ownership. | 9 |
| P07 | Does borrowing the closed parameter require the storage of its lender? | 2, 3 · `CloseDeclarations.cs:145`, `BodyLowering.Calls.cs:301` | `Passings.cs:20–25` | Partial. Shared ProgramModel LendingConvention.ByLocation and Located. OwnedTypes and Flow/LentValues also consult lending rules. | 6 |
| P08 | Does the settled operand actually pass by reference? | 3 · `BodyLowering.Calls.cs:313` | `Passings.cs:27–31` | No equivalent on emitted places. ValueWrites.ThroughParameter checks writes. | 5 |
| P09 | Does the receiver denote the caller’s storage? | 3 · `BodyLowering.cs:49` | `Passings.cs:33–36` | Partial. OwnedTypes.IsValueHolder, IsStructStorage and ValueWrites.By. | 4 |
| P10 | Is the read fixed now, copied or a location? | 3, check · `BodyLowering.cs:322`, `BodyShape.cs:270` | `Reads.cs:12–21, 23–33` | Partial. OwnedTypes.ReadOf and ArrayRead concern stored reads. ValueWrites tracks mutation, without a total read table. | 21 |
| P11 | Which parts of a place must be fixed to preserve its identity? | 3 · `BodyLowering.cs:322` | `Reads.cs:35–43, 45–69` | Partial. FlowGraphBuilder.TargetParts and Ownership/UsesTable.Places.cs reason about target parts. | 34 |
| P12 | Does this access read storage directly? | 3 · `BodyLowering.Places.cs:43`, `BodyLowering.Patterns.cs:433` | `MemberReads.cs:13–25` | Partial. Rules/StorageClosing.Stored and ValueWrites examine storage. | 13 |
| P13 | Can this read run a getter? | 3 · `BodyLowering.Places.cs:144`, `BodyLowering.Patterns.cs:438` | `MemberReads.cs:8–11` | Partial. ValueWrites.Accessed and PurityJudge.Reads.cs consider getter effects. | 4 |
| P14 | When do two subpatterns name the same observation? | 3 · `BodyLowering.Observations.cs:16` | `SwitchReads.cs:8–16` | No equivalent observation key found. | 9 |
| P15 | Which property paths are shared across alternatives at this tuple position? | 3 · `BodyLowering.Observations.cs:27` | `SwitchReads.cs:18–27, 29–35` | No shared-read plan found. FlowGraphBuilder.Pattern visits patterns. | 17 |
| P16 | Which captured or unknown arguments use a run-time domain? | 2, 3 · `ValueClosings.cs:34`, `ValueClosings.cs:28` | `RuntimeValues.cs:12–22, 24–27` | Partial. Rules/ClosingDependencies and ClosingIdentity track uses and equivalence. | 15 |
| P17 | Which dependent method slots travel as parameters? | 2, 3 · `MethodKey.cs:53`, `BodyLowering.cs:78`, `BodyLowering.Values.cs:70` | `RuntimeValues.cs:29–32` | Partial. Rules/ClosingDependencies.Recorded inventories uses without a transport list. | 4 |
| P18 | What unrefined type carries the value? | 2, 3 · `ValueClosings.cs:29`, `BodyLowering.Values.cs:73` | `RuntimeValues.cs:34–37` | Shared model ConversionRelation.Unrefined. No separate analysis transport answer found. | 4 |
| P19 | Which dependent type slots travel on the instance? | 2, 3 · `ValueClosings.cs:44` | `RuntimeValues.cs:39–43` | Partial. Rules/StorageClosing and ClosingDependencies track storage and dependencies. | 5 |
| P20 | Which argument supplies this captured read, through an implicit conversion too? | 3 · `BodyLowering.Values.cs:79` | `RuntimeValues.cs:45–57` | Partial. FlowGraphBuilder.Captured walks captures, without this settled argument index. | 13 |
| P21 | Is the value already the array or span length? | 3 · `BodyLowering.Values.cs:37` | `RuntimeValues.cs:59–62` | Partial. Rules/RefinementAnalyzer.ReturnLengths.cs concerns length proofs. | 4 |
| P22 | Is the carrier slot already a known constant? | 3 · `BodyLowering.Values.cs:42` | `RuntimeValues.cs:64–68` | Bound LiftedType in the model. No separate analysis storage selection found. | 5 |
| P23 | What direct conversion preserves this value? | 3 · `BodyLowering.Optionals.cs:68` | `Conversions.cs:22–50` | Shared model ConversionRelation.Inherits and WidensNumerically. Rules/AssignabilityAnalyzer checks admissibility. | 29 |
| P24 | Which route enters, wraps or spreads the value, and which union constituent accepts it? | 3 · `BodyLowering.Expressions.cs:36` | `Conversions.cs:52–68, 70–78, 80–90` | Partial. Rules/AssignabilityAnalyzer judges the conversion without these steps. | 37 |
| P25 | Does a closed type test have a known outcome? | 3 · `BodyLowering.Patterns.cs:299` | `Conversions.cs:92–101` | Partial. Rules/FactReading and FlowGraphBuilder.Pattern track tests without this specialization. | 10 |
| P26 | Which outer locals must a nested function capture? | 3 · `BodyLowering.Deferred.cs:26` | `StepEffects.cs:8–23` | Yes on bound locals. Captures.Outer and OwnNames cannot see introduced temporaries. | 16 |
| P27 | Which operations or stores can throw while a release is owed? | check · `BodyPaths.Steps.cs:101`, `BodyPaths.Steps.cs:179` | `StepEffects.cs:25–35, 37–40` | Yes on source expressions. LocalLifetimes.MayThrow and StatementExits.CanLeave use different inputs. | 15 |
| P28 | Which loans last to scope exit and which end with the expression? | 3 · `BodyLowering.Temporaries.cs:19` | `LoanScopes.cs:7–18` | Partial. FreshReceivers.Within, LentValues.Once, Repeated, Initializing and InitializerReceivers. | 12 |
| P29 | Does the closed value need ownership handling here? | 3 · `BodyLowering.cs:220` | `Endings.cs:13–23` | Partial. OwnedTypes.IsOwnedValue and LocalLifetimes.IsTracked. Includes optional payload treatment here. | 11 |
| P30 | Does the discipline require release? | 3, 5 · `BodyLowering.Temporaries.cs:29`, `TypeClasses.cs:135` | `Endings.cs:25–28` | Yes for discipline. OwnedTypes.DisciplineOf and LocalLifetimes.IsTracked. | 4 |
| P31 | Is the parameter relevant after closing? | 3 · `BodyLowering.Releases.cs:38` | `Endings.cs:30–33` | Yes for discipline. LocalLifetimes.IsRelevant also checks actual drop behavior. | 4 |
| P32 | Must a yielded task, payload or ordinary result itself be ended? | 3, check · `BodyLowering.ReleaseActions.cs:40`, `BodyPaths.Index.cs:142` | `Endings.cs:35–38` | Partial. PurityJudge.Ending and Flow/EndedValues track transitive effects and discards. | 4 |
| P33 | Which declared drop member runs? | 3 · `BodyLowering.ReleaseActions.cs:56` | `Endings.cs:40–45` | Yes. PurityJudge.Drops and Parameterless also select a member. | 6 |
| P34 | Can successive drops yield the starting type again? | 3 · `BodyLowering.ReleaseActions.cs:51` | `Endings.cs:47–52, 54–66` | Partial. PurityJudge.Drops follows chains for effects. | 19 |
| P35 | Does this parameter enter the set of held values? | 3 · `BodyLowering.Releases.cs:27` | `ReleaseDuties.cs:33–36, 288–292` | Partial. LocalLifetimes.IsTracked and PurityJudge.ExitDrops classify parameters. | 9 |
| P36 | What release survives closing and narrowing a parameter? | 3, check · `BodyLowering.Releases.cs:38`, `BodyPaths.Index.cs:408` | `ReleaseDuties.cs:38–52, 294–302` | Partial. LifetimePlan.ReleaseOf, Covers, Follows and Narrowed. Includes a relevant-value fallback. | 24 |
| P37 | When is the closed local, including a task local, released? | 3, check · `BodyLowering.ReleaseActions.cs:84`, `BodyPaths.Index.cs:405` | `ReleaseDuties.cs:59–70` | Partial. LifetimePlan.ReleaseOf and Narrowed, TaskHolders.Following and PurityJudge.ExitDrops. | 12 |
| P38 | Must a local be protected before its initializer loans end? | 3, check · `BodyLowering.Statements.cs:118`, `BodyPaths.Index.cs:482` | `ReleaseDuties.cs:81–90, 282–286, 195–198` | Partial. LentValues.Within and LocalLifetimes determine loans and duties separately. | 19 |
| P39 | Should ending a value use a synthesized member? | 3 · `BodyLowering.ReleaseActions.cs:70` | `ReleaseDuties.cs:97–100` | Partial. FlowGraphs.SynthesizesDrop and SlotFillers.HasSynthesizedDrop. Also excludes a declared drop here. | 4 |
| P40 | Which slots does a declared or synthesized drop end, and in which order? | 3, check · `BodyLowering.Releases.cs:44`, `BodyPaths.Index.cs:398` | `ReleaseDuties.cs:102–147` | Partial. LifetimePlan.ReleaseOf, PurityJudge.DropStorage and FieldDrops, plus model InstanceStorage. | 46 |
| P41 | Which slots does a constructor owe if it fails before returning? | 3, check · `BodyLowering.Releases.cs:44`, `BodyPaths.Steps.cs:197` | `ReleaseDuties.cs:252–268, 243–246` | Partial. LocalLifetimes.PlanConstruction, Rules/StorageDefaults and LifetimePlan cover construction and replacement. | 21 |
| P42 | Which slots start filled after initializers or sibling delegation? | 3, check · `BodyLowering.Releases.cs:47`, `BodyPaths.Steps.cs:140` | `ReleaseDuties.cs:221–226` | Partial. Rules/StorageDefaults.HasConstructorDefault and ChainLifetimes.Of. | 6 |
| P43 | Does this write fill a tracked receiver slot? | check · `BodyPaths.Index.cs:481` | `ReleaseDuties.cs:233–236, 270–280` | Partial. LocalLifetimes.PlanConstruction and ValueWrites.To. | 15 |
| P44 | Does this exit hand the constructed slot over? | check · `BodyPaths.Index.cs:481` | `ReleaseDuties.cs:238–241` | No equivalent constructor flag handover answer found. | 4 |
| P45 | Which held operand needs protection after closing? | 3, check · `BodyLowering.Releases.cs:131`, `BodyPaths.Index.cs:414` | `ReleaseDuties.cs:149–152` | Partial. LifetimePlan.HoldsOperand and ReleaseOf plus Flow/HeldOperands. | 4 |
| P46 | Does this discarded result end at the statement? | 3, check · `BodyLowering.Statements.cs:152`, `BodyPaths.Index.cs:417` | `ReleaseDuties.cs:154–157` | Partial. LifetimePlan.EndsAtStatement and EndedValues.EndingAt, filtered by closed discipline. | 4 |
| P47 | Does the overwritten value need release and who owns it? | 3, check · `BodyLowering.Releases.cs:198`, `BodyPaths.Index.cs:410` | `ReleaseDuties.cs:159–162` | Partial. LifetimePlan.Replaces plus the closed discipline. | 4 |
| P48 | Does a temporary count as lent anywhere in the body? | check · `BodyPaths.Index.cs:420` | `ReleaseDuties.cs:174–177, 304–343` | Partial. LentValues.Within and FreshReceivers.Within. Root enumeration is local. | 44 |
| P49 | Which closed members and function types wait transitively? | 4 · `WaitAnalysis.cs:14` | `WaitGraph.cs:19–30, 47–80, 82–124` | Partial. ReferenceReceivers.Suspends and Awaits, Refinements/ObjectMembers.Suspends and PatternSuspensions.AwaitingExits all cover narrower questions. | 89 |
| P50 | Must this function wait by its own steps or its function type? | 4 · `WaitAnalysis.cs:67` | `WaitGraph.cs:32–35` | Partial. BlockingWaits.Within and ReferenceReceivers.Suspends. No closed function-type set found. | 4 |
| P51 | Does this call suspend here or merely return a task? | 4 · `WaitAnalysis.cs:42` | `WaitGraph.cs:37–45` | Partial. ReferenceReceivers.Awaits, BlockingWaits.InMember and PatternSuspensions.Conflicts. | 9 |

## Facts tangled into step-building and checking

These 17 questions still have answers encoded in control flow. Each row
names the information an analysis result would need to supply. The last
column distinguishes related flow or effect analysis from a complete
schedule a stage could follow. Moving the code that emits the steps would
leave the decision embedded in that code.

| ID | Question | Stage and location | What the fact must specify | Related analysis |
| --- | --- | --- | --- | --- |
| T01 | In what order are eager operands read? | 3 · `BodyLowering.Expressions.cs:209`, `BodyLowering.Expressions.cs:290`, `BodyLowering.Values.cs:112`, `BodyLowering.Values.cs:123`, `BodyLowering.Operators.cs:13` | Give the ordered inputs and the point of each conversion, snapshot, text conversion, allocation and element store. Include the first failure that skips later work. | Partial. FlowGraphBuilder.Expression and BodyWalker give traversal, without every snapshot. |
| T02 | When does a logical or optional expression skip work? | 3 · `BodyLowering.Expressions.cs:262`, `BodyLowering.Optionals.cs:171`, `BodyLowering.Optionals.cs:200`, `BodyLowering.Optionals.cs:283` | Identify the guard and which branch reads the right operand, opens a payload, runs a call, stores or supplies absence. | Partial. FlowGraphBuilder.Condition and FlowGraphBuilder.Conditional.cs. |
| T03 | Which receiver and arguments run before transfer or a caught call? | 3 · `BodyLowering.Calls.cs:14`, `BodyLowering.Calls.cs:214`, `BodyLowering.Calls.cs:276`, `BodyLowering.Attempts.cs:9`, `BodyLowering.Deferred.cs:149` | Supply the order of receiver, arguments, conversions and later clones, the ownership transfer points and which work is inside the catch. Include constructors, operators and delegation. | Partial. FlowGraphBuilder.Expression, CloneCalls.Taken, LifetimePlan.MarksAfter and Ownership/UsesTable.Calling.cs. |
| T04 | Which input supplies storage and which supplies a temporary? | 3 · `BodyLowering.Calls.cs:250`, `BodyLowering.Places.cs:13`, `BodyLowering.Places.cs:186`, `BodyLowering.Statements.cs:274` | Give the identity of the borrowed or returned place, including a narrowed payload, a ref-return call, a struct receiver or the lifetime of a materialized non-place. | Partial. ReferenceReceivers, Flow/LentValues and Ownership/UsesTable.Places.cs. |
| T05 | What does a switch lend? | 3 · `BodyLowering.Chosen.cs:8`, `BodyLowering.Chosen.cs:42` | Select exactly one source location and the parts retained from that arm, including which subexpressions are evaluated once. | Partial. FlowGraphBuilder.Pattern and LifetimePlan.ArgumentSelections.cs. |
| T06 | When is a dependent value obtained? | 3 · `BodyLowering.Values.cs:13`, `BodyLowering.Values.cs:34`, `BodyLowering.Values.cs:55`, `BodyLowering.Values.cs:136` | Name the source for each value, including forwarded parameters and receiver fields. Schedule explicit captures before inputs, carrier reads after that input, and field installation after allocation. | Partial. FlowGraphBuilder.Captured and Rules/ClosingDependencies. |
| T07 | What happens on each write or exchange? | 3 · `BodyLowering.Places.cs:210`, `BodyLowering.Places.cs:230`, `BodyLowering.Exchange.cs:9`, `BodyLowering.Exchange.cs:35` | Order the target and incoming reads, take-before-target exception, old value, two swap writes and flag transfers. Identify whether the expression yields the old or new value. | Partial. FlowGraphBuilder.Exchange.cs, TargetParts, ValueWrites and LifetimePlan.SwappedAt. |
| T08 | Which value survives a failed replacement? | 3 · `BodyLowering.Releases.cs:194`, `BodyLowering.Releases.cs:239` | Specify the constructed and presence guards, when to release the old value and when to install and rearm the new value even if ending the old one throws. | Partial. LifetimePlan.ConstructionBefore and Replaces identify state and owner. |
| T09 | Which exits and iterations execute each statement? | 3 · `BodyLowering.Statements.cs:11`, `BodyLowering.Statements.cs:163`, `BodyLowering.Statements.cs:198`, `BodyLowering.Statements.cs:210`, `BodyLowering.Statements.cs:238` | Supply branch reachability, condition, iterator, element and body order, repeated loan boundaries and targets for break, continue and return. | Partial. FlowGraphBuilder.Statement, Loop, Condition and Leave. |
| T10 | Which pattern reads and guards actually execute? | 3 · `BodyLowering.Patterns.cs:60`, `BodyLowering.Patterns.cs:98`, `BodyLowering.Patterns.cs:371`, `BodyLowering.Patterns.cs:409`, `BodyLowering.Observations.cs:43`, `BodyLowering.Operators.cs:36` | Name the subject snapshot, value versus storage for a struct, tuple positions, list length before elements, first use of cached paths, guard failure and next-arm edges. | Partial. FlowGraphBuilder.Pattern and All, ValueWrites.Read. No complete observation schedule found. |
| T11 | What can each successful pattern bind or open? | 3 · `BodyLowering.Patterns.cs:236`, `BodyLowering.Patterns.cs:336`, `BodyLowering.Patterns.cs:359`, `BodyLowering.Optionals.cs:49`, `BodyLowering.Optionals.cs:88` | Give the success path for each binding, tests made redundant by an earlier test, the narrowed constituent and when extracting a payload is legal. | Partial. FlowGraphBuilder.Bound, Rules/FactReading and ResultTagFlow. |
| T12 | What value does default construction produce? | 3 · `BodyLowering.Expressions.cs:147`, `BodyLowering.Calls.cs:319`, `BodyLowering.Values.cs:136`, `MemberBody.cs:56` | Select absence, zeroed storage, constructed reference or dependent initialization and the ordered initializer effects. | Partial. Rules/StorageDefaults and DefaultabilityAnalyzer judge defaultability. |
| T13 | When do base and sibling construction transfer storage? | 3 · `BodyLowering.cs:88`, `BodyLowering.Calls.cs:179`, `BodyLowering.Releases.cs:42`, `BodyLowering.Releases.cs:68` | Supply delegation, field fill order, initial ownership flags, obligations on argument failure and handover on each successful return. Chain argument failures have incomplete coverage. | Partial. ChainLifetimes, LocalLifetimes.PlanConstruction and Rules/StorageDefaults. |
| T14 | Where do holds begin and end? | 3 · `BodyLowering.Temporaries.cs:24`, `BodyLowering.Temporaries.cs:41`, `BodyLowering.Statements.cs:93`, `BodyLowering.Releases.cs:89`, `BodyLowering.Releases.cs:122`, `BodyLowering.Releases.cs:159` | Order acquisition, temporary and local holds, guarded writes and cleanup nesting on all exits. Identify the receiver test that gates a mark. | Partial. LocalLifetimes.Plan, FreshReceivers, LentValues and PurityJudge.ExitDrops. |
| T15 | What is the ordered action of a release? | 3 · `BodyLowering.ReleaseActions.cs:11`, `BodyLowering.ReleaseActions.cs:30`, `BodyLowering.Releases.cs:42`, `BodyLowering.Statements.cs:135` | Give reverse slot cleanup, optional guards, drop calls, awaited results, recursive chains and the next cleanup after an exception. | Partial. PurityJudge.Ending, Drops and FieldDrops, EndedValues and PatternSuspensions.AwaitingExits. |
| T16 | Which work runs now and which runs inside a function or task? | 3 · `BodyLowering.Deferred.cs:35`, `BodyLowering.Deferred.cs:116`, `BodyLowering.Deferred.cs:128`, `BodyLowering.Attempts.cs:22`, `BodyLowering.Deferred.cs:104` | Distinguish receiver capture at creation, shared local storage, nested invocation, starting work, result delivery and explicit suspension. | Partial. Captures.Outer, BlockingWaits.Within, ReferenceReceivers.Suspends and EndedValues.AwaitedBy. |
| T17 | Where can control leave the checked body exceptionally? | check · `BodyPaths.Steps.cs:33`, `BodyPaths.Steps.cs:61`, `BodyPaths.Steps.cs:161` | Supply exceptional successors and their ownership state, including whether an argument or release has already transferred. The separate operation and store throw tests are behind the door. | Partial. LocalLifetimes.MayThrow and StatementExits.CanLeave. |
