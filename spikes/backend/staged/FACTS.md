# Facts used by the staged C# emitter

A fact describes what a Mist program does. A different target would need
the same answer to preserve the result. The tree, selected declarations,
types, substitutions and written modifiers are inputs. Queue keys, closed
copies, generated names, layouts, C# wait safety and folding are emitter
choices. See [the stage contracts](STAGES.md) for those.

The 96 rows count questions, grouping overloads or a checker’s inverse
lookup with the original question. By primary source, **53** use analysis
flow, lifetime or wait content, **40** use other analysis answers or shared
model helpers (including the four enum answers), **2** use provisional
answers behind the door, and **1** is still decided by the emitter. The IDs keep their original groups.
Stage numbers are local to the staged emitter. Reader paths refer to
`Source/Mist/Backends/CSharpTranspiler/Staged/` unless indicated otherwise.

## Analysis flow, lifetime and wait content

[CONTENT.md](facts/CONTENT.md) describes the flow boundary. The producers
below live in `Source/Mist/ProgramAnalysis/Flow/`. `Facts/BodyContent.cs`
and `Facts/ReleaseDuties.cs` supply step, lifetime and loan answers from
`Mist.ProgramAnalysis.Content`. `Facts/WaitFacts.cs` adapts
`MemberWaits` to closed member and function keys. The use column records where lowering still needs a representation
check or builds the corresponding steps.

| ID | Question | Producer | Use |
| --- | --- | --- | --- |
| A23 | Does this invocation explicitly wait for a task and which operand is it? | `FlowContent.Invocation` | TaskResult.Dropped supplies the operand for a Wait action. |
| P05 | Which body does this call or property read run on this receiver? | `FlowContent.Select` | MemberRun preserves selection and receiver. For a type parameter, FlowContent.Construction selects the constructor against the closed signature and MemberRun.Implementation names the constraint method that runs. MemberInheritance.SelectedClosing and ContractOf keep the selected abstract closing. ProgramFacts.Resolve supplies writer bindings and builds the key. |
| P06 | How is the parameter explicitly passed? | `FlowContent.Declared` | The declared direction distinguishes readonly, writable and output. |
| P07 | Does borrowing the closed parameter require the storage of its lender? | `FlowContent.Passing` | LendingConvention at the substituted destination decides whether to borrow storage. FlowContent.LentParts identifies the mutable alternatives in declaration order. |
| P08 | Does the settled operand actually pass by reference? | `BoundInput.Mode` | The same effective transport drives the read and the transferred argument. FlowContent.Located preserves a lent member’s place across union injection. Lowering materializes a loan without a place. |
| P09 | Does the receiver denote the caller’s storage? | `FlowContent.ReceiverByValue` | Class and abstract receivers travel by value. |
| P10 | Is the read fixed now, copied or a location? | `PlaceConstruction.FixedRoot, FlowPlace.FixedValue and HasStorage` | The location and source value stability come through BodyContent. LoweredReads settles introduced locals and supplies the check. |
| P11 | Which parts of a place must be fixed to preserve its identity? | `FlowPlace.Parts and PlaceHop.Parts` | Acquire follows receiver and index occurrences in order. ReceiverStorage preserves a struct address even when an index follows. PlaceParts maps already lowered operands. |
| P12 | Does this access read storage directly? | `FlowContent.MemberPlace, IndexPlace, Stored and BackingSlots` | FlowPlace distinguishes direct fields and elements, backing storage, accessor endpoints, returned addresses and copies. |
| P13 | Can this read run a getter? | `FlowContent.Access, Getter, HasGetter and Accessors` | AccessorUse supplies the getter, setter and counted offset, distinguishing an ordinary setter from a write through a returned address. An exchange of automatic storage has no separate getter call. FlowContent.Indexed includes the measure only when Slice needs it. |
| P14 | When do two subpatterns name the same observation? | `FlowContent.DeclarationOf` | A resolved declaration within a subject path and tuple position identifies the observation. |
| P15 | Which property paths are shared across alternatives at this tuple position? | `FlowContent.SharedPaths` | Only demanded paths enter the shared set. BodyContent returns the member groups, tuple positions and shared list measurements directly. |
| P20 | Which argument supplies this captured read, through an implicit conversion too? | `FlowContent.Carrier and Schedule` | A dependent read names its supplying input through a conversion and follows its read. |
| P28 | Which loans last to scope exit and which end with the expression? | `BodyLoans.At` | Scope loans include fresh receivers, retained initializer inputs and a temporary Result whose borrowed payload a pattern binds. Repeated tests and iterators end their fresh receivers on each evaluation. |
| P29 | Does the closed value need ownership handling here? | `ValueEndings.IsOwned` | Reads the substituted discipline and ownership, including the optional payload. Type representation stays in TypeClasses. |
| P30 | Does the discipline require release? | `ValueEndings.OwesRelease` | Linear and relevant values require release. |
| P31 | Is the parameter relevant after closing? | `ValueEndings.IsRelevant` | BodyLifetimes.Of uses the closed discipline for the relevant parameter fallback. RelevantHandoffs.Retained and the repeated-index plan identify references whose caller retains the release. |
| P32 | Must a yielded task, payload or ordinary result itself be ended? | `ValueEndings.Releases and BodyLifetimes.EndsYield` | The action says whether the result needs another ending. The check also recognizes acquired storage. |
| P33 | Which declared drop member runs? | `FlowContent.DropOf` | Given a release, select the declared parameterless instance drop. The duties still decide whether it is owed. |
| P34 | Can successive drops yield the starting type again? | `ValueEndings.Recurs` | Follows union alternatives, both Result cases, tasks and substituted drop results with structural closing equality. Lowering chooses a routine for a cycle. |
| P35 | Does this parameter enter the set of held values? | `BodyLifetimes.Entry` | Orders the receiver and participating parameters, excluding borrowed, frozen and reference parameters. |
| P36 | What release survives closing and narrowing a parameter? | `BodyLifetimes.Of` | Combines plan coverage and narrowing with closed discipline and drop capability. |
| P37 | When is the closed local, including a task local, released? | `BodyLifetimes.Local, Element, Binding and Bindings` | Specializes local and deconstruction releases, identifies a used task and carries the source and guarded duty for a moving pattern. |
| P38 | Must a local be protected before its initializer loans end? | `BodyLifetimes.Local and BodyLoans.At` | A local acquired beside an evaluation loan needs protection before the initializer, owned from the successful fill. |
| P39 | Should ending a value use a synthesized member? | `ValueEndings.Action` | Storage applies only without a declared drop and with a synthesis answer. |
| P40 | Which slots does a declared or synthesized drop end, and in which order? | `BodyLifetimes.Storage` | Lists declared and synthesized storage in release order. Lowering nests holds in the opposite order. |
| P41 | Which slots does a constructor owe if it fails before returning? | `BodyLifetimes.Built and Builds` | Guarded constructor duties cover droppable slots filled on entry or by a receiver write. |
| P42 | Which slots start filled after initializers or sibling delegation? | `BodyLifetimes.FieldHeldOnEntry` | An initializer or sibling delegation supplies the initial value. |
| P43 | Does this write fill a tracked receiver slot? | `FlowWrite.Destination and FlowPlace.ReceiverSlot` | FilledSlot identifies the member for both the store and the check. ReleaseDuties supplies constructor tracking. |
| P45 | Which held operand needs protection after closing? | `BodyLifetimes.OfHeld` | Requires a held operand in the plan and a closed release discipline. A loan already protects its own value. |
| P46 | Does this discarded result end at the statement? | `BodyLifetimes.EndsAtStatement` | Filters the discarded occurrence by its substituted discipline. |
| P47 | Does the overwritten value need release and who owns it? | `BodyLifetimes.Replacement` | Returns the owner and prior construction state when a closed replacement ends a value. |
| P48 | Does a temporary count as lent anywhere in the body? | `BodyLoans.Lends` | One identity index over statement, loop, initializer and deferred roots supplies both readers. |
| P49 | Which members and function types wait transitively for these type arguments? | `MemberWaits.Analyze` | WaitFacts uses CanWait for body effects across runs, callable sources, nested work and releases. Declared async signatures and shared delegate storage retain their task contracts independently. |
| P50 | Must this function wait for its bound body or its function type? | `MemberWaits.Waits` | WaitAnalysis supplies the enclosing member, function origin and type when rewriting a nested body. |
| P51 | Does this call suspend here or merely return a task? | `MemberWaits.Suspends` | WaitFacts supplies a closed target or invocation origin. MemberWaits follows actuals, returns and local sources through FunctionValueUses. WaitAnalysis inserts a suspension for a positive answer. |
| T01 | In what order are eager operands read? | `FlowContent.Operands and ValueOf` | ValueAction supplies the selected Result case and payload for construction and explicit factories, identity operand, propagation error and bound failure return, checked view, checked intrinsic clone operation or type referent. Each eager occurrence carries its read and conversion or formatting target. Range bounds retain their positions. An element capture precedes the single size read, allocation and stamp. A literal or a closed type pack allocates before its ordered element stores. Anonymous members have ordered, typed inputs. Only normal completion reaches the next occurrence. |
| T02 | When does a logical or optional expression skip work? | `GuardedValue, FlowContent.Choice and Formatting` | Logical truth and presence edges select a read, payload, access, constant, absent text, absence or no work. Conditional writes use the guarded store actions of T08. |
| T03 | Which receiver and arguments run before transfer or a caught call? | `FlowContent.Schedule, MemberRun.Order` | MemberRun.Follow supplies receiver, capture, read and transfer order up to invocation. FlowContent.Pack supplies the closed variadic slot and distinguishes an intact argument from elements to collect. ExtensionReceivers.Input identifies the block receiver supplied to an instance member. A caught invocation protects only the operation. |
| T04 | Which input supplies storage and which supplies a temporary? | `BoundInput.Location, FlowPlace and FlowWrite.Referent` | The source identifies storage, a loan of a copy, a payload or a returned address. RefLocalScopes.EscapingRebind checks the lifetimes of rebind inputs against their bound formals, including suffixes after empty packs. Lowering supplies locals. |
| T05 | What does a switch lend? | `FlowPlace.Alternatives and FlowContent.Reads` | An arm links its tests and guard to one candidate. Only the chosen path supplies its parts. Lowering holds the choice and components. |
| T06 | When is a dependent value obtained? | `FlowContent.Operands, Schedule, ValueOf and Constructing` | Captures precede their declaration, context installation, access, pattern test or call inputs. A carrier supplies its read at the input. Forwarded values name a parameter or receiver slot. Installation follows allocation. Carrier layout stays in lowering. An array stamp names its slot and source, including a witness supplied by an ordinary type argument. |
| T07 | What happens on each write or exchange? | `FlowContent.Actions and WriteOrder` | Early and late phases share one write. FlowWrite supplies the target, incoming occurrence, old read, peer and result. TransferState follows both swap stores. |
| T08 | Which value survives a failed replacement? | `FlowWrite.Condition and BodyLifetimes.Replacement` | The write identifies the incoming value. The duty specifies the old value test and installation even if ending the old value throws. |
| T09 | Which exits and iterations execute each statement? | `FlowContent.IndexControl, Round, ExitOf and BranchEdges` | The loop header, successful introduction, latch and exit steps identify collection, move, current and its binding conversion, body, iteration and selected disposal. Branch edges select the statements. BodyLoans.At supplies the loan boundaries (P28). |
| T10 | Which pattern reads and guards actually execute? | `FlowContent.Reads, ListTests, Tuple and SharedPaths` | The graph supplies arm and guard edges. Pattern reads sequence the projected tests, first-demand paths, correlated alternatives, closed pack widths and exact or minimum length before demanded elements and slices. Lowering stores the subject and cached observations. |
| T11 | What can each successful pattern bind or open? | `FlowContent.Success, TupleField and the Bind write` | A match supplies the projected source path, destination, absence or presence guard and the constituent, tuple candidates or narrower target to open. Lowering retains the observation. ValueConversions supplies preservation and known type-test outcomes (P23 and P25). |
| T12 | What value does default construction produce? | `FlowContent.Constructing and Default` | Default selects absence, zero or construction with its selected block. DefaultValues supplies the closed instance storage, nested bindings and constructor bypass to ProgramFacts.Default and ImplicitDefault. Ordered entries keep their closed owner for computed values. Tuple defaults carry one plan per element. Dependent fills use T06. Replacement after take reads the same default plan. FillElements supplies the array initializer and length for one invocation per index. Captures precede nested fills. Each fill retains the written closing for its constructor arguments. |
| T13 | When do base and sibling construction transfer storage? | `ConstructionAction and the delegation MemberRun` | Constructor entry distinguishes base from sibling, the initializer sites and the body. Chain arguments use the call order. ImplicitChains.Of identifies a parameterless base target for forwarded slots. BodyLifetimes supplies failed-construction obligations. Lowering clears its flags at handover (P44). |
| T14 | Where do holds begin and end? | `BodyLifetimes.Entry, Storage, Local, Installation, OfHeld, BodyLoans.At and LifetimePlan.MarksAfter` | Entry order, acquisition, loan boundaries, guarded handoffs and scope exits determine holds. A context view borrows the value. An owning installation releases it after restoration. BodyLifetimes.Of preserves the planned handoff of a projected parameter on closing. Lowering nests cleanup and writes flags. |
| T15 | What is the ordered action of a release? | `ValueEndings.Action and BodyLifetimes.Storage` | ValueEnding describes a presence test, alternatives requiring release, case-specific Result payloads, await, declared call with its next result, array and supplied list elements in index order, or storage in release order. BodyLifetimes.UsedTask excludes a second wait for consumed work. ValueEndings.Change identifies displaced elements and failed transfers. Nested cleanup preserves the remaining releases on failure. |
| T16 | Which work runs now and which runs inside a function or task? | `FlowContent.Activation and FlowActivation` | A function captures its receiver and dependent values at formation. FlowContent.Forwarding maps actual delegate inputs to pack elements and fixed parameters at activation. Nested bodies, lifted work, existing tasks and explicit wait actions keep their distinct execution sites. MemberWaits supplies transitive waits (P49–P51). |
| T17 | Where can control leave the checked body exceptionally? | `LifetimeExits and LifetimePlan.CanFail` | Solver replay records holdings on scope exits, returns, breaks and failures after transfer. ExitSchedule projects them for the check. P27 covers additional generated operations and stores. |

## Other analysis and shared model answers

`ProgramFacts.Read` supplies `FlowGraphs` explicitly to body and lifetime
queries. Its `CompoundAssignments` instance keeps the identities used by
proofs across expansions. Declaration queries without inferred ownership
use the local graph in `ProgramFacts`. `WaitFacts` receives the bound
program graph. The [state inventory](notes/state.md) describes their lifetimes.

The door adapts producers in `Source/Mist/ProgramAnalysis/`, plus the
shared model helpers identified below. `ProgramFacts` and its projections
give stages the selected members, types, routes and duties in emitter
vocabulary.

| ID | Question | Stage and reader | Producer | Use |
| --- | --- | --- | --- | --- |
| A01 | Which entry method starts the program, or is there none? | 2 · `StagedProgram.cs` | EntryPointSelection.Of (`EntryPointSelection.cs`) | A top-level selection names the compilation unit whose bound top-level method supplies the body and arguments. |
| A02 | Which supplied virtual slots does this class override? | 2 · `StagedProgram.cs`, `CloseDeclarations.cs` | NativeSlotFills.Of (`NativeSlotFills.cs`) | NativeSlotFills supplies method and property identities, including through a constructed CLR base. The getter retains its property as its origin. |
| A03 | Which nodes belong to this bound body, including children below a refusal? | 2, 3 census · `StagedCensus.cs`, `BodyLowering.Census.cs` | BodyWalker.DescendantsAndSelf and ChildrenOf (`BodyWalker.cs`) | Shared traversal. The census chooses to count statements excluding blocks. |
| A04 | What lifetime plan belongs to this original block and method? | 1 · `AnalysisHandoff.cs` | Flow/LocalLifetimes.Plan with the program’s FlowGraphs (`Flow/LocalLifetimes.cs`) | PurityJudge.ExitDrops also examines exits for effects. |
| A05 | Does the method own its receiver and under what identity? | 1 · `AnalysisHandoff.cs` | Flow/OwnedReceivers.Of (`Flow/OwnedReceivers.cs`) | LentValues.TakesThis supplies the underlying test. |
| A06 | Which receivers are fresh for this root? | 1 → 3 · `AnalysisHandoff.cs`, `BodyLowering.Temporaries.cs` | Flow/FreshReceivers.Within (`Flow/FreshReceivers.cs`) | LentValues.HeldReceivers considers related loans. |
| A07 | Which values are lent inside this root? | 1 → 3 · `AnalysisHandoff.cs`, `BodyLowering.Temporaries.cs` | Flow/LentValues.Within (`Flow/LentValues.cs`) | BodyLoans uses the loan sources to group occurrences by evaluation or scope. |
| A08 | Which loans initialize this local? | 1 → 3 · `AnalysisHandoff.cs`, `BodyLowering.Temporaries.cs` | Flow/LentValues.Initializing (`Flow/LentValues.cs`) | LentValues.LoanedBy also examines declarations. |
| A09 | Which initializer receivers already have a hold? | 1 → 3 · `AnalysisHandoff.cs`, `BodyLowering.Temporaries.cs` | Flow/LentValues.InitializerReceivers (`Flow/LentValues.cs`) | Same family as Initializing. |
| A10 | What discipline does the closed type carry? | 3 · `TypeClasses.cs` | OwnedTypes.DisciplineOf (`OwnedTypes.cs`) | OwnedTypes.Substructural is related. LocalLifetimes.IsRelevant also considers endings. |
| A11 | Is this an owned value under the clone derivation? | 3 · `TypeClasses.cs` | OwnedTypes.IsOwnedValue (`OwnedTypes.cs`) | OwnedTypes.IsOwnedType and IsCopyable distinguish other ownership questions. |
| A12 | When must the owned receiver be released? | 3, check · `BodyLowering.Releases.cs`, `BodyPaths.Index.cs` | `BodyLifetimes.Receiver` and `LifetimePlan.ReleaseOf` | The receiver key from OwnedReceivers selects its release duty. |
| A13 | Who owns the parameter on entry to the body? | 3, check · `BodyLowering.Releases.cs`, `BodyPaths.Steps.cs` | `BodyLifetimes.Entry` and `LifetimePlan.EntryOf` | ChainLifetimes.AtBody describes the handover from delegation. |
| A14 | Was the local task read, watched or handed on? | 3 · `BodyLowering.Statements.cs` | `BodyLifetimes.Local` via `LifetimePlan.TaskOf` | ReplacedTasks and TaskHandovers track task use. |
| A15 | Which constructor fields need replacement flags? | 3 · `BodyLowering.Releases.cs` | `BodyLifetimes.ReplacedFields` via `LifetimePlan.ReplacementFields` | Same replacement plan. |
| A16 | Was the target empty, constructed or path dependent before this store? | 3, check · `BodyLowering.Releases.cs`, `BodyPaths.Index.cs` | `BodyLifetimes.Replacement` via `LifetimePlan.ConstructionBefore` | LocalLifetimes.PlanConstruction computes it. Rules/StorageDefaults considers initial state. |
| A17 | Which owner changes after evaluation or transfer, under which gate? | 3, check · `BodyLowering.Releases.cs`, `BodyPaths.Index.cs` | LifetimePlan.MarksAfter including atArgument (`Flow/LifetimePlan.cs`) | The checker queries both phases of the same marks. |
| A18 | Which side of a swap receives which ownership state or source? | 3, check · `BodyLowering.Exchange.cs`, `BodyPaths.Index.cs` | LifetimePlan.SwappedAt (`Flow/LifetimePlan.Swaps.cs`) | LocalLifetimes.Swaps records it. |
| A19 | Which owner is rearmed by replacement? | check · `BodyPaths.Index.cs` | `BodyLifetimes.Replacement` via `LifetimePlan.Replaces` | The checker matches the owner by identity. |
| A20 | Did delegation hand a parameter on? | 3 · `BodyLowering.Calls.cs` | `BodyLifetimes.ChainHandsOn` via `ChainLifetimes.Of` and `AtBody` | ChainLifetimes.Hands also gives an argument view. |
| A21 | Does storage itself require a drop? | 1, check · `AnalysisHandoff.cs`, `BodyPaths.Index.cs` | ProgramFacts.Read passes the program clone derivation to ProgramModel/Construction/DropSynthesis.Droppable (`ProgramModel/Construction/DropSynthesis.cs`) | FlowGraphs.SynthesizesDrop and SlotFillers.HasSynthesizedDrop concern synthesis. |
| A22 | Would analysis supply a drop member for this type? | 1 · `AnalysisHandoff.cs` | FlowGraphs.SynthesizesDrop via ProgramFacts.Read (`Flow/FlowGraphs.cs`) | SlotFillers.HasSynthesizedDrop also queries synthesis. |
| A23 | Does the supplied query operator require a lambda expression tree? | 3, 7–9 · `BodyLowering.Extensions.cs`, `TreeCleanup.cs` | `QueriedLambdas.Of` via `FlowContent.Invocation` | MemberRun.Query selects the query carrier and quotes the function, including nested lambdas. Cleanup requires a single expression after folding. |
| P01 | Which instance members carry over to the derived owner? | 2 · `MemberTable.cs` | `MemberInheritance.Inherited` | Selects fields and methods, excluding constructors. MemberInheritance.DeclaringReceiver locates the closed class that holds the member. StaticReceiver also follows a clone source. Struct copies change the owner of the key. |
| P02 | Which binding wins when the parent also has an answer? | 2 · `MemberTable.cs` | `MemberInheritance.Preferred` | Current answers precede inherited answers by slot declaration and closed contract. |
| P03 | Which method, property or indexer fills a contract slot, including defaults and mappings? | 2 · `CloseDeclarations.cs` | `MemberInheritance.Answers` | Traverses substituted contracts with mappings. ConformanceAnswers receives the exact closing for qualified methods and properties and its substitution for indexers. For a flattened slot the original conformance can supply the filler across a change of tuple width. InheritedMembers projects the method, value reader or each required getter and setter to keys. MemberInheritance.Accessor gives the same answer for an access through a type parameter. |
| P04 | Which writer supplies the slot bindings of an inherited body? | 2 · `CloseDeclarations.cs` | `MemberInheritance.Writer` | Uses the declaring receiver or the first concrete receiver that took a default. The door retrieves its table. |
| P16 | Which captured or unknown arguments use a run-time domain? | 2, 3 · `ValueClosings.cs` | `RuntimeValues.RuntimeDomain` | Reads the domain of captures, parameters and unknowns. ValueClosings shares the storage key across literal and runtime class arguments using the declared slot domain. RuntimeValues.ForwardedContracts identifies contracts that always forward their slots. |
| P17 | Which dependent slots travel as parameters? | 2, 3 · `MethodKey.cs`, `BodyLowering.cs`, `BodyLowering.Values.cs` | `RuntimeValues.Parameters, OwnerParameters and ClosingArgument` | Constructors and static members also take the run-time values of the declaring and enclosing types, in slot order. RuntimeValues.OperatorCarrier identifies an input supplying an operator slot. RuntimeValues.CallArgument transports a nested dependent witness through an ordinary parameter. ExtensionReceivers.Slot projects the receiver slot. |
| P18 | What unrefined type carries the value? | 2, 3 · `ValueClosings.cs`, `BodyLowering.Values.cs` | `RuntimeValues.Domain` | ConversionRelation.Unrefined supplies the carrier type. |
| P19 | Which dependent type slots travel on the instance? | 2, 3 · `ValueClosings.cs` | `RuntimeValues.StoredSlots and Argument` | Selects the instance values and maps abstract and inherited slots to the arguments of their declaring receiver. Field layout and naming stay in ValueClosings. |
| P21 | Is the value already the array or span length? | 3 · `BodyLowering.Values.cs` | `RuntimeValues.Carrier` | Lengths.IsIndexable identifies the sequence types whose second argument is their length. |
| P22 | Is the carrier slot already a known constant? | 3 · `BodyLowering.Values.cs` | `RuntimeValues.Carrier` | Reads a lifted value from the declaring construction. For a fixed inherited argument, RuntimeValues.Argument follows the static receiver through the clone source. |
| P23 | What direct conversion preserves this value? | 3 · `BodyLowering.Optionals.cs` | `ValueConversions.Direct and Preserves` | Uses type identity, array and span element identity and ConversionRelation. ConversionRelation.WidensToUnknownArguments identifies generic views. Widening to unknown keeps the held value. A mutable span may widen to a readonly view. Numeric widening changes the tested type. CloneConversions identifies intrinsic wrappers and their conversions, the receiver of a custom copy, matching closed fields and backing slots, and literal slots that can widen in a struct. Shares and NeedsDispatch use clone derivation to select shared storage and to guard deep copies. DelegateShape supplies the signature of a callable value. |
| P24 | Which route enters, wraps or spreads the value, and which union constituent accepts it? | 3 · `BodyLowering.Expressions.cs` | `ValueConversions.Route, Entered and PresentSource` | Exact membership takes precedence over a unique admitting constituent. A route orders storage, copy, tuple, numeric, enum, delegate and wrapping steps. A changed union maps by entry. An optional whose payload needs conversion opens on its present path only. DifferentDelegates distinguishes nominal CLR destinations even when the Mist signatures agree. ConversionFacts checks representation support. PackedCasts selects explicit numeric routes with an optional result on decode. FlowContent.Entry keeps a callable’s selected constituent through storage erasure. |
| P25 | Does a closed type test have a known outcome? | 3 · `BodyLowering.Patterns.cs` | `ValueConversions.KnownTest, Probes, RequiredLength, FlowContent.SlotTests and RuntimeValues.Tests, BoxedClosing and CanHold` | Distinguishes known success, distinct closed values and tests that require absence, entry identity, a runtime type or a specific array length. Length and slot checks carry projection paths. Stored slots use literal bounds or the intervals Stage 5 proved at the capture. A boxed test keeps its ordinary type arguments across slot layouts. RuntimeValues.PatternTests supplies enclosing and nested witnesses. A checked view compares the same slots. FixedContract selects a unique fixed implementation and ForwardedContracts covers both classes and structs. |

## Enum answers

| ID | Question | Stage and reader | Producer | Use |
| --- | --- | --- | --- | --- |
| E01 | Which members have constant numbers, which default is designated and what does equality mean? | 2, 5, 7 · `CloseDeclarations`, `TypeLayout`, `TreeBuilder` | `EnumSemantics.Definition` through `EnumFacts` | The model supplies the ambient constraint answer. EnumSemantics.Payload substitutes the enclosing arguments and retains the numeric payload of packed flags. Initializers that need evaluation enter the ordinary checked queue. Storage chooses a native enum or a value type. |
| E02 | Do these operands compare as members, boxed values, payloads, numbers or flag sets? | 3 · `BodyLowering.Enums`, `BodyLowering.Patterns` | `EnumSemantics.Compare` and `TestsBox` through `EnumFacts` | A comparison pattern and an operator share the decision. A flag pattern can ask for containment. |
| E03 | How does a value enter or leave an enum? | 3 · `BodyLowering.Enums`, `BodyLowering.Arrays`, `ConversionFacts` | `ValueConversions.Route`, `EnumSemantics.Lookup` and `Default` | Projection, widening, boxing, ordered lookup, packed copies and masks. Array and stack fills read the same designated member as an explicit default. |
| E04 | Which flags turn over, which are visited and how is a set named? | 3, 7 · `BodyLowering.Enums`, `TreeBuilder.Flags` | `EnumSemantics.Mask`, `Round` and `Definition` through `EnumFacts` | Complement uses owned bits. Iteration reads the original set once and visits named single bits in increasing order. Formatting consumes named sets in decreasing order. |

## Provisional answers

Both answers use `Facts/Provisional/StepEffects.cs`. They inspect lowered
steps, including operations and locals introduced by the emitter.

| ID | Question | Stage and reader | Provisional implementation | Related analysis | Lines |
| --- | --- | --- | --- | --- | --- |
| P26 | Which outer locals must a nested function capture? | 3 · `BodyLowering.Deferred.cs` | `StepEffects.cs:8–23` | Yes on bound locals. Captures.Outer and OwnNames cannot see introduced temporaries. | 16 |
| P27 | Which operations or stores can throw while a release is owed? | check · `BodyPaths.Steps.cs` | `StepEffects.cs:25–35, 37–40` | Yes on source expressions. LocalLifetimes.MayThrow and StatementExits.CanLeave use different inputs. | 15 |

## Decision still in the emitter

| ID | Question | Stage and reader | Where the answer comes from |
| --- | --- | --- | --- |
| P44 | Does this exit hand the constructed slot over? | 3, check · `BodyLowering.Releases.cs`, `BodyPaths.Index.cs` | Lowering clears flags for tracked slots at a return or body fallthrough. `Facts/ReleaseDuties.cs` recognizes those sites for the check and gets the tracked slots from `BodyLifetimes.Builds`. |