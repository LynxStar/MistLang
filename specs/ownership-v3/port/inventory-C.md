# Inventory C: analysis and tests

What of the old branch's change is on the tip, file by file; the answers to the map's questions;
and a proposed cut into packets. Read `README.md` in this folder first.

## What has landed since this inventory was taken

The inventory was taken at `f3bf0e684`. Since then, on `claude/ownership-v3-check`:

- the new check was completed and assembled, unregistered: `Source/Mist/ProgramAnalysis/Ownership/`
  (`SignaturePass`, `BodyCheck`, `OwnershipReports`, `OwnershipResults`, `OwnershipCheckAnalyzer`);
- A1 and most of R1 and R2: `LendingConvention` (no `ClonesOperand`), `OwnedTypes.IsValueHolder`, the
  additive members of `CloneDerivation`, `OwnedProvenance.OwnershipOf`, `ConformanceAnswers` (nullable
  interner), `CallArguments` (no `WithContext`), `SlotBorrowArguments`, `ThisReach`, `TaskHomes`,
  `Flow/HandedThroughout`; `SelectedPlaces.Resolved` in place of `OwnershipAnalyzer.Resolved`;
  `ThisTiers.IsOwned` callers repointed to `OwnedProvenance.IsOwned`. Not ported: `ConstructorStores`;
- A2 (`RefThisTier`, MIST0561), P1 (.NET metadata), A3 (closing sites and function composites; the
  `ConstraintAnalyzer` hunks are R3's);
- A5 with most of P2: `DropSynthesis` (it marks `DropsInSubclass` and does NOT set
  `ConcreteType.SynthesizedDrop`: design item 23), `DropInsertion.Synthesized`, `DropEmitter`,
  `UnionDropEmitter`, `UnionCarrierEmitter`, `TaskReleases.Completion`, `TaskCombinators.Completes`.
  Not ported: `GenericStructConstruction`, `ReadonlyEmission`, and `DropsAtScopeExit` seeing a union's
  members (it doubles a drop until the release reads a local's Tier);
- a stack-overflow fix in `CloneDerivation` and `OwnedTypes.Restricted`. The rest of A4 (the clone
  derivation port, a union's discipline, `IClonable` written `with readonly ref`) is held: it needs
  `samples/AutomaticClone` rewritten, or a Tier-aware release.

Trust the code over this list: before porting a file, compare the tip with the old branch.

## Files not fully ported

- **AsyncResults.cs** [PORT] ABSENT
    - missing: whole file (Req 12.1 result-type refusal)
    - kind: b (with AsyncResultAnalyzer; alone a)
    - needsFromCheck: none
    - evidence: cat-file: not on tip
- **BodyWalker.cs** [PORT] PORTED
    - missing: s.LeaseSplit child; LeaseSplit node is absent from the tip model (map A)
    - kind: a
    - needsFromCheck: none
    - evidence: Swap/Replace rows on tip (P5); old->tip diff is only the LeaseSplit child of TupleDeconstructionStatement
- **ConformanceAnswers.cs** [PORT] ABSENT
    - missing: TypeInterner? interner (nullable) parameter
    - kind: a
    - evidence: tip unchanged from base
- **DeclarationSites.cs** [PORT] ABSENT
    - missing: whole file; needs MovesScrutinee (present on tip)
    - kind: b via DeclarationTierAnalyzer
    - evidence: not on tip
- **DeclarationTiers.cs** [PORT] ABSENT
    - missing: whole file (Judge, GivesOwned, OrdinaryBase, ...); GivesOwned is also read by old Origins and RefAliases hunks; needs UnionMembers (present), OwnedFieldTypes (absent)
    - kind: b
    - evidence: not on tip
- **Flow/ConstructorStores.cs** [PORT] ABSENT
    - missing: whole file; OwnershipAnalyzer.Unwrapped -> Operands.Unwrapped
    - kind: a (no reader until EndedValues/backend)
    - evidence: not on tip
- **Flow/EndedValues.cs** [PORT] ABSENT
    - missing: whole file; depends on CallArguments, ConstructorStores, LentValues.TestedTemporary, LocalLifetimes.ConsumesReceiver/IsHeld (old hunks), ThisTiers.Through and OwnershipAnalyzer.Parents (not relocated)
    - kind: a alone, b once PurityJudge.Exits/FieldEffects/BodyEmitter read it; c
    - readsOldAnswer: ThisTiers (via ConsumesReceiver)
    - needsFromCheck: LocalLifetimes.ConsumesReceiver -> called member's level on this (MemberSignature.Level)
    - evidence: not on tip
- **Flow/FlowGraphBuilder.cs** [PORT] PORTED
    - missing: Evaluate step for an operator-call assignment target (CallArguments.IsOperatorCall); Replace's separate Evaluate(replace.Slot) step. Enter/Within/Entered/Left/Binds NOT-WANTED: replaced by Run/End
    - kind: b for the missing hunks
    - evidence: tip has its own equivalent: Run/End steps (9d2db6a2c), Swap/Replace in FlowGraphBuilder.Exchange.cs (3e521533f), pattern scopes closed by End
- **Flow/FlowStep.cs** [PORT] PORTED
    - missing: Enter (not wanted)
    - evidence: tip has Run and End; old Enter kind replaced by the design's Run/End
- **Flow/HandedThroughout.cs** [PORT] ABSENT
    - kind: a
    - evidence: not on tip
- **Flow/LendingSlots.cs** [PORT] ABSENT
    - kind: a alone; depends on old LentValues/LocalLifetimes hunks
    - needsFromCheck: indirect: annotation Tiers via LentValues
    - evidence: not on tip
- **PurityInference.cs** [PORT] ABSENT
    - missing: promises for IsDerivedClone (Derived) and IsSynthesizedDrop (meets PurityJudge.Drops); model flags exist on tip
    - kind: b
    - evidence: tip unchanged from base
- **ReadonlyStorage.cs** [PORT] ABSENT
    - missing: whole file
    - kind: b with PositionAnalyzer/ReadonlyAnalyzer.Frame/DeclarationTierAnalyzer; c for its StructReceivers hunk
    - readsOldAnswer: ThisTiers (via StructReceivers)
    - needsFromCheck: StructReceivers.IsLocated -> MemberSignature.Level
    - evidence: not on tip
- **Refinements/FieldEffects.cs** [PORT] ABSENT
    - missing: +8 lines; needs EndedValues
    - kind: b
    - evidence: tip unchanged from base. The map mislabels it: the hunk is not exchanges-as-writes; it counts an assignment or a replace that ends a value with a non-readonly Drop as a write (EndedValues.EndsOnAssignment/Ends, KeepsDrops)
- **Rules/AsyncResultAnalyzer.cs** [PORT] ABSENT
    - kind: b
    - evidence: not on tip; AsyncOwnedResult descriptor is on tip (P1)
- **Rules/ClosedContainment.cs** [PORT] PORTED
    - missing: ErrorType guard removal (4e54825c5 cascade policy) deliberately not taken
    - evidence: tip uses OwnedTypes.Substructural and DisciplineAnalyzer.Capitalised
- **Rules/ConstraintAnalyzer.cs** [PORT] ABSENT
    - kind: b
    - evidence: tip unchanged from base
- **Rules/ConstraintEntailment.cs** [PORT] ABSENT
    - kind: b
    - evidence: tip unchanged from base
- **Rules/DeclarationPlacementAnalyzer.cs** [PORT] PORTED
    - missing: old exemption of operator/cast-operator operands; old remedy text for ordinary-type parameters (Remedy with OwnedTypes.IsOwnedType); remedy wording differs
    - kind: b if wanted
    - evidence: tip's own WrittenOrderRefusal reports SlotBorrowWrittenRefFirst, ReadonlySlotBorrow, RefWithOwned (988a9c894)
- **Rules/DeclarationTierAnalyzer.cs** [PORT] ABSENT
    - missing: whole file; needs DeclarationTiers, ReadonlyStorage, UnionMembers
    - kind: b
    - evidence: not on tip; descriptors on tip
- **Rules/DisciplineAnalyzer.cs** [PORT] ABSENT
    - missing: StaticOwned with IsOwnedValue (1.10), JudgeBase/ObligationDiffers (BaseDropObligation), InstanceStorage slots, UndroppedTuple reason, linear-holds-relevant reason, Owned constraint in Constrained, 'no discipline' display, removal of the body checks OwnedSubstructuralBinding and ArrayElementDiscipline
    - kind: b
    - evidence: tip diff is only OwnershipAnalyzer.Substructural->OwnedTypes.Substructural
- **Rules/FactFlow.LoopChanges.cs** [PORT] PARTLY
    - missing: LendingConvention.ByLocation(parameter) as a write (binder LendingConvention absent on tip)
    - kind: b
    - evidence: exchange hunk on tip
- **Rules/FactFlow.cs** [PORT] PARTLY
    - missing: ByLocation lend treated as write; HolderType(holder) fresh value and StableHolders.Remove
    - kind: b
    - evidence: exchange hunks on tip
- **Rules/OwnedCompositeAnalyzer.cs** [PORT] ABSENT
    - missing: needs OwnedFieldTypes old hunks
    - kind: b
    - evidence: not on tip
- **Rules/OwnedFieldTypeAnalyzer.cs** [PORT] ABSENT
    - kind: b
    - evidence: tip unchanged from base
- **Rules/OwnedFieldTypes.cs** [PORT] ABSENT
    - missing: Of, WhyRefused, OrdinaryHolds, CompositeRefusal changes
    - kind: b
    - evidence: tip unchanged from base
- **Rules/OwnedTypeArgumentAnalyzer.cs** [PORT] ABSENT
    - missing: needs ClosingSite, ImplementsList, CompositeApplication.ThroughAlias, all absent from tip model
    - kind: b
    - evidence: not on tip
- **Rules/OwnedTypeArguments.cs** [PORT] ABSENT
    - missing: needs ClosingSite, ConstraintBound, ImplementsList (absent)
    - kind: b (with analyzer)
    - evidence: not on tip
- **Rules/PositionDecision.cs** [PORT] ABSENT
    - missing: Reassignment/ReadonlyKind taking the member
    - kind: b with PositionAnalyzer
    - evidence: tip unchanged
- **Rules/PurityAnalyzer.cs** [PORT] ABSENT
    - missing: frozen method reference refused only on an owned-type receiver; DistinctBy findings
    - kind: b
    - evidence: tip unchanged
- **Rules/RefStructPositionAnalyzer.cs** [PORT] ABSENT
    - missing: skip CompositeKind.Function applications
    - kind: b
    - evidence: tip unchanged
- **Rules/RefinementAnalyzer.cs** [PORT] PARTLY
    - missing: SlotBorrowArguments.IsSlotBorrow(parameter) target exemption
    - kind: b
    - evidence: exchange stores on tip (own variant: HasFailure, NotAssignable, NeedIndex)
- **Rules/TupleDisciplineAnalyzer.cs** [PORT] ABSENT
    - missing: needs DeclarationTiers and OwnershipAnalyzer.Parents (not relocated)
    - kind: b
    - evidence: not on tip
- **SlotBorrowArguments.cs** [PORT] ABSENT
    - missing: needs CallArguments
    - kind: a alone
    - evidence: not on tip
- **SlotSignatures.cs** [PORT] ABSENT
    - missing: OwesOwnedReturn, Display(owed), nullable interner, removal of the promised-null skip
    - kind: b
    - evidence: tip unchanged
- **TaskHomes.cs** [PORT] ABSENT
    - kind: a
    - evidence: not on tip
- **ThisReach.cs** [PORT] ABSENT
    - kind: a
    - evidence: not on tip
- **ValueTargets.cs** [PORT] ABSENT
    - missing: whole file; needs CallArguments, ReplaceExpression.IsTake (present)
    - kind: b unless proven a pure refactor (not compared line by line)
    - evidence: not on tip
- **CallArguments.cs** [PORT-WITHOUT] ABSENT
    - missing: whole file without WithContext (WithContext NOT-WANTED: ContextReads)
    - kind: a
    - evidence: not on tip
- **Cells.cs** [PORT-WITHOUT] ABSENT
    - missing: whole file; needs LendingConvention, LentLocationDecision, StructReceivers, ThisTiers.ValueReceiver
    - kind: b,c
    - readsOldAnswer: ThisTiers instance (Required)
    - needsFromCheck: HoldsThis: MemberSignature.Level of the async member
    - evidence: not on tip
- **ClrBoundary.cs** [PORT-WITHOUT] PARTLY
    - missing: ResultRefused/RefusedResult/RefusedElement (the check's ClrResultUnproven row in UsesTable.Calling covers results; foreach Current not confirmed); ReceiverRefused, FormatRefused, MistFormatter, Formatter, Obligations, ChainObligations NOT-WANTED: replaced by ClrMemberOnOwnedValue/ObligationPassedToClr rows
    - kind: b for ResultRefused if kept
    - needsFromCheck: CallbackFault's level argument = MemberSignature.Level
    - evidence: tip has Obligation, OwnsResult, CallbackFault(filler, owner, level, clones)
- **Deconstructions.cs** [PORT-WITHOUT] ABSENT
    - missing: IsSplit, Elements, Spreads (need LeaseSplit model, absent); Splits NOT-WANTED
    - kind: a
    - readsOldAnswer: LocalOwnership.Taken (Splits)
    - evidence: tip unchanged
- **Flow/FlowGraphs.cs** [PORT-WITHOUT] ABSENT
    - missing: Model, Clones, MemberOf, DecidingRootOf/PendingIn/LoosePending (need CloneExpression.IsPending, absent). Reads/HandOuts/Kept/Refused/Forget NOT-WANTED. Switch-over also removes OwnershipOf and Body.Ownership
    - kind: a (Model, Clones, MemberOf); c (pending registry)
    - needsFromCheck: pending registry -> a lookup from CloneExpression to its body's OwnershipAnnotation
    - evidence: tip unchanged from base
- **Flow/LifetimePlan.cs** [PORT-WITHOUT] ABSENT
    - missing: +68 lines
    - kind: c
    - readsOldAnswer: LocalOwnership.For
    - needsFromCheck: Ownership property -> OwnershipAnnotation.Tiers
    - evidence: tip unchanged
- **Origins.Survey.cs** [PORT-WITHOUT] PARTLY
    - missing: shared recorded values, compound/binary/unary operator MarkHanded, property/extension/indexer Leaks MarkEscaped, Retains(conversion) MarkHanded, SpreadEscapes/Sources/Shares, ref-local MarkEscaped, lease parameters as handed, owned-swap special case; IsElided/Retains hunks stay
    - kind: b
    - readsOldAnswer: LocalOwnership.IsElided
    - needsFromCheck: IsElided -> OwnershipAnnotation.Clones
    - evidence: tip records Swap/Replace stores
- **Origins.cs** [PORT-WITHOUT] PARTLY
    - missing: TaskSources Fresh/Consumed row, IsView owned exemption, ErrorExpression/Unresolved no longer Own, operator ReturnsOwned rows, CloneCalls.IsTrusted, CallArguments converted row, Replace owned-value row, Through(field) via OwnedSlots.IsOwned+IsOwnedType, Through(property) simplification, ReturnsOwned->DeclarationTiers.GivesOwned, CopiesOwnedFields, ValuesOf/IsAliased/ScrutineeOf, pure owned this as Frozen, OfLocal ByLocation/IsClauseLease/ExtensionReceiver/StructReceivers.IsLocated
    - kind: b,c
    - readsOldAnswer: LocalOwnership.IsElided, LocalOwnership.Retains, ThisTiers
    - needsFromCheck: OfClone IsElided -> annotation.Clones; StructReceivers.IsLocated -> MemberSignature.Level; Retains -> nothing published
    - evidence: tip has Replace (Of(slot)) and Swap rows and IsValue renames
- **PatternBindings.cs** [PORT-WITHOUT] ABSENT
    - missing: Entries/EnterAt NOT-WANTED (Run/End replace Enter); Role/MoveSource/Cap/Takes/OwnedByRole/HandsOff NOT-WANTED; depends on OwnershipFlow.Action and Temporaries
    - kind: a for Sites/ScopeEnd/Homes/Guarded
    - needsFromCheck: backend readers of Takes/OwnedByRole -> annotation Tiers of pattern names
    - evidence: not on tip
- **ProgramAnalysisRunner.cs** [PORT-WITHOUT] PARTLY
    - missing: registrations OwnedTypeArgumentAnalyzer, TupleDisciplineAnalyzer, DeclarationTierAnalyzer, AsyncResultAnalyzer, OwnedCompositeAnalyzer, ClrBoundaryAnalyzer, CloneFreshnessAnalyzer and LocationLimitAnalyzer (both UNSURE), and the new check's analyzer; SlotMove, StaleTarget, HandOut, PatternOwnership, TierInference, SlotBorrow, LeaseWrite NOT-WANTED
    - kind: b
    - evidence: tip registers ExchangeAnalyzer and indexes Exchanges.Written in assignedBy
- **ReadonlyInference.cs** [PORT-WITHOUT] PARTLY
    - missing: OwnedSlots.IsOwned in place of ThisTiers.IsOwned (3 sites), owned-property arms removed, IsElided gate, StructReceivers.Changed
    - kind: b,c
    - readsOldAnswer: LocalOwnership.IsElided, ThisTiers.Required
    - needsFromCheck: IsElided -> annotation.Clones; StructReceivers.Changed -> MemberSignature.Level
    - evidence: exchange row on tip
- **Rules/AssignabilityAnalyzer.cs** [PORT-WITHOUT] PARTLY
    - missing: ValueTargets extraction and Check(target), UnheldCopies use; skip of slot-borrowed arguments stays behind (one rule quiet for another)
    - kind: b
    - evidence: TakeDeclarationTypeDiffers, SwapTypesDiffer and replace value check on tip (own variant)
- **Rules/ClrBoundaryAnalyzer.cs** [PORT-WITHOUT] ABSENT
    - missing: callback checks; needs TierAnalyzer.PassedByBareRef and HandOuts/OwnershipFlow.Spelled relocated; obligations/receivers/formatting NOT-WANTED (check rows)
    - kind: b,c
    - readsOldAnswer: ThisTiers.Required
    - needsFromCheck: tiers.Required(filler) -> MemberSignature.Level
    - evidence: not on tip
- **Rules/ConformanceAnalyzer.cs** [PORT-WITHOUT] ABSENT
    - missing: SlotReturnNotOwned via OwesOwnedReturn, SynthesizedDrop in promise roots, readonly/promise restructure, CloneSlotConsumesReceiver
    - kind: b; c for CloneSlotConsumesReceiver
    - readsOldAnswer: ThisTiers.Required
    - needsFromCheck: tiers.Required(answering)==Owned -> MemberSignature.Level
    - evidence: tip unchanged
- **Rules/ContextAnalyzer.cs** [PORT-WITHOUT] ABSENT
    - missing: exchange on context-bound local (ContextVariableNotReassignable), JudgeNativeFills (OwnedContextReadBySlotFill), ContextCalls.PropertyAnswers, ErrorType guard removal (policy)
    - kind: b; c for JudgeNativeFills
    - readsOldAnswer: ContextReads
    - needsFromCheck: FlowGraphs.Shared.Reads.OwnedReadsOf -> MemberSignature.Reads of each filler accessor; the 'Through' name is not published
    - evidence: tip unchanged
- **Rules/DefiniteAssignmentAnalyzer.cs** [PORT-WITHOUT] PARTLY
    - missing: JudgeLentFields (slot-borrowed fields, LocalFunctionReads.Entered; needs SlotBorrowArguments); whole-this store hunk (Unwrapped(target) is ThisExpression). JudgeConstruction NOT-WANTED (callee ThisTiers.FieldUses; 21.1/21.10 go to the check)
    - kind: b
    - evidence: exchange writes on tip (own JudgeExchanged covering locals and fields)
- **Rules/ExchangeDecision.cs** [PORT-WITHOUT] PORTED
    - missing: HolderStored, Stale NOT-WANTED
    - evidence: tip has NotAnOperand, SameLocation, Holds (no referent parameter) and ReceiverReachedThroughSource
- **Rules/PositionAnalyzer.cs** [PORT-WITHOUT] PARTLY
    - missing: Reassignment/ReadonlyKind with member, ReadonlyStorage.Of hits, leaseRoots for slot borrows, ByLocation lends, .NET in-parameter JudgeMovedIn (ForeignMembers.Taken with WrittenRef)
    - kind: b,c
    - readsOldAnswer: LocalOwnership.IsElided, OwnershipFlow.Spelled, ThisTiers.ValueReceiver
    - needsFromCheck: JudgeMovedIn IsElided -> annotation.Clones
    - evidence: exchange operand writes on tip; TakeOf exemption
- **Rules/ReadonlyAnalyzer.Frame.cs** [PORT-WITHOUT] ABSENT
    - missing: JudgedByPurity split, PurityRefusesWrite removal, Constructs via ReadonlyStorage
    - kind: b
    - evidence: tip diff only ReceiverOf rename
- **Rules/ReadonlyAnalyzer.cs** [PORT-WITHOUT] PARTLY
    - missing: removal of JudgeReadonlyFieldEscapes (moves to ReadonlyStorage), PurityRefusesWrite gate removal, IsElided gate
    - kind: b,c
    - readsOldAnswer: LocalOwnership.IsElided
    - needsFromCheck: IsElided -> annotation.Clones
    - evidence: exchange/take walk and JudgeExchange on tip
- **SlotFillers.cs** [PORT-WITHOUT] ABSENT
    - kind: b with ConformanceAnalyzer; c for ChangesInPlace
    - readsOldAnswer: ThisTiers.Required, StructReceivers
    - needsFromCheck: ChangesInPlace -> MemberSignature.Level
    - evidence: not on tip
- **ThisEscapes.cs** [PORT-WITHOUT] ABSENT
    - missing: Trusted (pure members whose result/ref parameters cannot carry this, synthesized Drop), extension receivers, LeaksReceiver, alias walker; Retains (Req 1.3) reads the constructor body: review, likely NOT-WANTED; uses CloneExpression.IsPending/PendingInto/PendingSelf (absent)
    - kind: b
    - needsFromCheck: Retains: nothing published
    - evidence: tip diff is 3 renames
- **ContextCalls.Sites.cs** [UNSURE] ABSENT
    - missing: exchange hunk; Closure/Owner/Scope/anchors for ContextReads (replaced by the signature pass unless it reuses them); instance-initializer walk is a policy change
    - kind: a for exchange written/readBack; rest serves ContextReads
    - evidence: tip unchanged
- **ContextCalls.cs** [UNSURE] ABSENT
    - missing: PropertyAnswers (needed by ContextAnalyzer 20.7), instance initializers inside constructors (policy change)
    - kind: b
    - evidence: tip unchanged
- **Flow/LentValues.cs** [UNSURE] ABSENT
    - kind: c
    - readsOldAnswer: LocalOwnership, ThisTiers
    - needsFromCheck: IsLoan -> annotation.Tiers; receiver/level hunks -> MemberSignature.Level
    - evidence: tip diff 1-line rename; old +280
- **Flow/LifetimeOwners.cs** [UNSURE] ABSENT
    - kind: c
    - readsOldAnswer: LocalOwnership.For/IsLoan/IsView, OwnershipAnalyzer.Resolved
    - needsFromCheck: locals.IsLoan/IsView -> annotation.Tiers; SpendsThis -> MemberSignature.Level
    - evidence: tip diff 2-line rename; old +182/-60
- **Flow/LocalLifetimes.cs** [UNSURE] ABSENT
    - kind: c
    - readsOldAnswer: LocalOwnership.For, ThisTiers
    - needsFromCheck: ConsumesReceiver -> MemberSignature.Level; plan Ownership -> annotation
    - evidence: tip diff 1-line rename; old +321/-48
- **Flow/StructLeases.cs** [UNSURE] ABSENT
    - kind: c
    - readsOldAnswer: LocalOwnership
    - needsFromCheck: annotation.Tiers; needs IsPending (absent model)
    - evidence: not on tip
- **Flow/Temporaries.cs** [UNSURE] ABSENT
    - kind: c
    - readsOldAnswer: LocalOwnership
    - needsFromCheck: annotation.Tiers/Clones; needs IsPending
    - evidence: not on tip
- **FreshLeaves.cs** [UNSURE] ABSENT
    - missing: likely NOT-WANTED: design says a borrowed argument's passing reads the parameter Tier and argument type
    - kind: c
    - readsOldAnswer: LocalOwnership
    - evidence: not on tip
- **FreshReturns.cs** [UNSURE] ABSENT
    - missing: replaced by MemberSignature.ReturnsFresh from the signature pass
    - kind: c
    - readsOldAnswer: LocalOwnership, Origins of callees
    - needsFromCheck: MemberSignature.ReturnsFresh
    - evidence: not on tip
- **LentLocationDecision.AsyncRegions.cs** [UNSURE] ABSENT
    - kind: b,c
    - needsFromCheck: MemberSignature.Level
    - evidence: not on tip
- **LentLocationDecision.cs** [UNSURE] ABSENT
    - kind: b,c
    - readsOldAnswer: ThisTiers
    - needsFromCheck: MemberSignature.Level (Receiver, CelledValue)
    - evidence: not on tip
- **LiftOperands.cs** [UNSURE] ABSENT
    - kind: b,c
    - readsOldAnswer: LocalOwnership, ThisTiers, OwnershipFlow
    - needsFromCheck: MemberSignature.Level; annotation.Tiers
    - evidence: not on tip
- **Producers.cs** [UNSURE] ABSENT
    - kind: c
    - readsOldAnswer: ContextReads
    - needsFromCheck: MemberSignature.Reads
    - evidence: not on tip
- **PurityJudge.Calls.cs** [UNSURE] ABSENT
    - missing: Needed(receiverType) message, synthesized Drop drops, IsOwnedType receiver exemption, removal of TierAnalyzer.RefusesReceiver/RefusesLend
    - kind: b
    - readsOldAnswer: TierAnalyzer.RefusesReceiver/RefusesLend with LocalOwnership
    - evidence: tip diff only ReceiverOf/IsValue renames
- **PurityJudge.Exits.cs** [UNSURE] ABSENT
    - missing: replacement drops, pattern-region drops, lent carriers/receiver/slotted, EndedValues sites, InstanceStorage slots, relevant HandedThroughout, SpendsThis, StaysWithCaller
    - kind: b,c
    - readsOldAnswer: LocalOwnership.For (tip line 70)
    - needsFromCheck: via LentValues/LocalLifetimes: annotation.Tiers, MemberSignature.Level
    - evidence: tip diff only OwnedTypes.DeclaredDrop
- **PurityJudge.cs** [UNSURE] PARTLY
    - missing: IsElided gate on CloneExpression, OwnedSlots.IsOwned slots, owned-property slots false, removal of HeldByAnotherOwner refusal and of localOwnership
    - kind: b,c
    - readsOldAnswer: LocalOwnership.For, OwnershipAnalyzer.HeldByAnotherOwner, ThisTiers.IsOwned
    - needsFromCheck: IsElided -> annotation.Clones
    - evidence: exchange MarkWritten and JudgeAssignment on tip
- **Rules/AccessorAnalyzer.cs** [UNSURE] ABSENT
    - missing: skip of non-location exchange operands: one rule quiet for another; likely NOT-WANTED
    - kind: b
    - evidence: tip unchanged
- **Rules/CloneFreshnessAnalyzer.cs** [UNSURE] ABSENT
    - kind: b,c
    - readsOldAnswer: FreshReturns
    - needsFromCheck: MemberSignature.ReturnsFresh
    - evidence: not on tip
- **Rules/LocationLimitAnalyzer.cs** [UNSURE] ABSENT
    - kind: b,c
    - readsOldAnswer: OwnershipFlow.Spelled
    - needsFromCheck: via LentLocationDecision: MemberSignature.Level
    - evidence: not on tip
- **StructReceivers.cs** [UNSURE] ABSENT
    - kind: c
    - readsOldAnswer: ThisTiers.Required, ThisTiers.ValueReceiver
    - needsFromCheck: tiers.Required -> MemberSignature.Level
    - evidence: not on tip
- **Rules/ExchangeAnalyzer.cs** [NO (8.2 shape report worth keeping)] PORTED
    - missing: HolderStores, NotAnOwningSlot slots NOT-WANTED: the check's NotAnOwningSlot row
    - evidence: tip has its own shape-only rule (P6, 17373290e): ExchangeOperandNotALocation, ExchangeOperandHoldsTheOther, TakeFromItself, TakeIntoItsSource

## Answers to the map's questions

(1) Old ownership rule files on the tip that the switch-over deletes or trims, with every caller outside them (grep -w over all of Source/; Test callers are under (3)):
- Rules/OwnershipFlow.cs, .Calls, .Escapes, .Judge, .Loans, .ResultPatterns, .Stores, .Values (8 files, 2,064 lines). Outside callers: none. OwnershipFlow.Spelled (in .Escapes) is used only inside the set.
- Rules/OwnershipAnalyzer.cs (198 lines). ProgramAnalysisRunner.cs:45 registers it. PurityJudge.cs:514 calls HeldByAnotherOwner(value, method) to name the owned field that keeps a value, for PureScopeStoresUnowned; the old branch deletes that refusal. Flow/LifetimeOwners.cs:154 and :208 call Resolved(expression), which reads a selection whose arms all name one place as that place. That is a shape question; it uses Rules.Place.Of and must be relocated. Unwrapped, Selected and Substructural already forward to Operands and OwnedTypes, and nothing outside the set calls them. Tracked and ReturnsOwned have no outside caller.
- Rules/TierAnalyzer.cs (288 lines). Runner:46 registers it. PurityJudge.Calls.cs:216 calls RefusesReceiver(through, Frozen, localOwnership) and :238 calls RefusesLend(argument, Frozen, localOwnership) so that purity stays quiet where ownership refuses. Those calls go; nothing replaces them. PassedByBareRef, BareRef and ChainedParameter have no outside caller in Source.
- Rules/OwnedDestinations.cs (259 lines). Outside callers: none; only OwnershipAnalyzer calls it.
- LocalOwnership.cs (341 lines). Callers:
  - PurityJudge.cs:89 and :113 call For(start); the result is only passed on to TierAnalyzer.Refuses*.
  - PurityJudge.Exits.cs:70 calls LentValues.LoanedBy(declaration, LocalOwnership.For(start)) to learn which locals are loans.
  - Flow/FlowGraphs.cs:45, :55 and :120 hold the OwnershipOf cache and the Body.Ownership field.
  - Flow/LifetimePlan.cs:33 has the Ownership property.
  - Flow/LentValues.cs:36, :43 and :45 call ownership?.IsLoan(local).
  - Flow/LocalLifetimes.cs:82 puts For(root) into the plan.
  - Flow/LifetimeOwners.cs:30 and :34 call For. :272 calls locals.IsLoan(local), and :292 calls locals.IsView(scope.Value).
  - Backends/.../Emitter/BodyEmitter.cs:731 calls plan.Ownership?.IsView(withBlock.Value): is a with value a view, so no exit drop is owed.
  - Backends/.../Lowering/LifetimeLowering.cs:78 calls LentValues.Once(statement, Active.Ownership), which reads IsLoan.
  - Every one of these needs the Tier of a local. After the switch-over that is OwnershipAnnotation.Tiers.
- ThisTiers.cs (236 lines). All outside callers call ThisTiers.IsOwned(field), which is exactly OwnedProvenance.IsOwned(field), a declaration answer:
  - ReadonlyInference.cs:320, :321 and :336
  - Origins.cs:153, :418 and :419
  - PurityJudge.cs:409 and :493
  - Flow/LocalLifetimes.cs:358
  - No instance member (Required, Inferred, FieldUses, Provided) has an outside caller. Display, LendTier and Declared have callers only in tests.
- RefAliases.cs, Rules/Place.cs, Rules/WithScopes.cs and Flow/InferenceUses.cs. Outside callers: none. Place is reached indirectly through OwnershipAnalyzer.Resolved, which LifetimeOwners calls.
- Rules/EscapeAnalyzer.cs (trim). Runner:52 registers it. Why(local) has no outside caller. Its owned, borrowed and frozen arms (lines 63-65) go to the check's CapturedBinding. The ref struct arm and the IsRef arm stay. The tip has no task, context or this arms; those exist only on the old branch. EscapeAnalyzer.Frames and FrameLifetimes stay.
- No other file: a scan of every ProgramAnalysis class used by the set found none whose only users are in the set.

(2) ProgramAnalysisRunner registers, in order:
- Kept: OperatorAnalyzer, FailedExpressionAnalyzer, ExhaustivenessAnalyzer, CastAnalyzer, ResultAnalyzer, AssignabilityAnalyzer, AccessibilityAnalyzer, DeclarationShapeAnalyzer, DeclarationPlacementAnalyzer, ConstraintAnalyzer, DefaultabilityAnalyzer, UnknownClosureAnalyzer, ConformanceAnalyzer, NativeSlotAnalyzer, PatternAnalyzer, RegexAnalyzer, PositionAnalyzer.
- ExchangeAnalyzer: kept. It is a shape rule.
- Kept: AccessorAnalyzer, InitializerAnalyzer, DefiniteAssignmentAnalyzer, StampabilityAnalyzer.
- OwnershipAnalyzer: deleted, replaced by the check.
- TierAnalyzer: deleted, replaced by the check. OwnedPassedByRef becomes the check's 9.4 row; ThisTierInsufficient and IncompatibleLend become holder-Tier refusals.
- Kept: DisciplineAnalyzer, OwnedFieldTypeAnalyzer, RefStructPositionAnalyzer, ReadonlyAnalyzer, PurityAnalyzer.
- EscapeAnalyzer: kept but trimmed. The check replaces its owned, borrowed and frozen capture arms.
- Kept: RefinementAnalyzer, ContextAnalyzer.
- Not yet registered: the check's own analyzer, which does not exist on the tip. No production code builds Signatures or OwnershipAnnotation.

(3) Test classes on the tip that test a rule the switch-over deletes. Counts are test cases: one per [Fact], and one per InlineData row on a [Theory]. Where a class is mixed, the count of cases that reach the old rules comes first; it is a lower bound wherever the old analyzer sits behind a private helper or a fragment key.
- ProgramAnalysis/OwnershipRefusalTests: about 185 of 197. Everything goes except the 12 rows of AnArrayOfLinearOrAffineElementsIsRefusedAtTheArray, which test DisciplineAnalyzer.
- OwnedValueStoreTests: 122 of 122.
- LentEscapeRefusalTests: 54 of 54.
- LendSourceRefusalTests: 30 of 30.
- LendSourceDecisionTests: 22 of 22.
- SameCallOwnershipTests: 23 of 23.
- ThisTierInferenceTests: 23 of 23.
- ThisTierDecisionTests: 10 or more of 23. Display and Declared are relocatable.
- MixedSelectionTests: 21 of 24.
- LentEscapeDecisionTests: 18 or more of 29. Its OwnershipFlow.Keeps, OwnershipFlow.StoredIn and TierAnalyzer.ChainedParameter cases go.
- BareRefRefusalTests: 18 of 18.
- InferredLoanTests: 18 of 18.
- BareRefDecisionTests: 26 of 26. It calls TierAnalyzer.PassedByBareRef and LocalOwnership.For.
- RefAliasDecisionTests: 15 of 15. It calls PassedByBareRef.
- StructCopyFlowTests: 13 of 13.
- InstalledSelectionTests: 11 of 11.
- LoanConsumptionTests: 9 of 9.
- LocalOwnershipDecisionTests: 9 of 9.
- InstalledConversionTests: 7 of 7.
- RefAliasRefusalTests: 7 of 7.
- ThisLendInferenceTests: 5 of 5.
- OwnedDestinationDecisionTests: all, 14 methods with 27 rows.
- InstalledIdentityTests: 6 to 44. A private helper runs OwnershipAnalyzer.
- CompoundAssignmentAnalysisTests: 2 or more of 43.
- ResultFlowTests: 5 of 11.
- CloneRefusalSiteTests: 3 of 3. A private helper runs OwnershipAnalyzer.
- ResourceTransferDecisionTests: 1 of 9. It calls OwnershipAnalyzer.Tracked, which is relocatable.
- AnalysisContextGraphTests: 1 of 5.
- WithInstalledValueTests: 1 or more of 14.
- PurityRoundThreeTests: 9 of 43. PurityRoundFiveTests: 6 of 64. PurityRefusalTests: 1 of 53. These are fragments that judge with OwnershipAnalyzer.
- Semantics/OwnedProvenanceTests: 4 of 19.
- Backend/OwnedReturnProvenanceTests: 1 of 8.
- OwnershipDecisionTests (10 methods, 61 rows) names OwnershipAnalyzer and ThisTiers only in a comment. Its contents were not checked.
- FrameEscapeSiteTests (24) uses EscapeAnalyzer frames, which stay.
- Helpers that go with these: OwnershipFragments (runs OwnershipAnalyzer, TierAnalyzer and EscapeAnalyzer), OwnedFieldFragments (no users left), the OwnershipAnalyzer paths of CallBoundaryFragments, PurityFragments.RoundThree/RoundFour/RoundFive/Contexts and PuritySpecFragments.Returns, and LifetimeFragments.DisciplinedValues.Converted.

(4) Map packets C2 and C5, file by file:
- C2:
  - ClosedContainment: PORTED, with the ErrorType guard kept.
  - DeclarationPlacementAnalyzer: PORTED as the tip's own variant.
  - DeclarationSites, DeclarationTiers, DeclarationTierAnalyzer, AsyncResults, AsyncResultAnalyzer, OwnedTypeArgumentAnalyzer, OwnedCompositeAnalyzer, OwnedFieldTypeAnalyzer, TupleDisciplineAnalyzer, ConstraintAnalyzer, ConstraintEntailment, SlotSignatures, ConformanceAnalyzer, ClrBoundaryAnalyzer and the runner registrations: ABSENT.
  - DisciplineAnalyzer: ABSENT (renames only).
  - The C2 test classes are absent, except DeclarationPlacementTests, StaticOwnedFieldTests, ConstraintRefusalTests, ConstraintEntailmentTests and SlotSignatureDecisionTests, which are present in their main form. DeclarationTierFragments is absent.
  - Prerequisites still missing from the model: OwnedTypeArguments needs ClosingSite, ConstraintBound, ImplementsList and ThroughAlias.
- C5:
  - Cells.HoldsThis, StructReceivers, LiftOperands, LentLocationDecision (+AsyncRegions), Flow/StructLeases, Flow/Temporaries, FreshLeaves, Producers, PendingLoans and its replacement, SlotFillers (ChangesInPlace included), ConformanceAnalyzer CloneSlotConsumesReceiver, ContextAnalyzer 20.7, FreshReturns, CloneFreshnessAnalyzer and LifetimePlan: ABSENT.
  - Flow/LentValues, LifetimeOwners and LocalLifetimes: ABSENT (renames only).
  - PurityJudge.Exits: ABSENT (DeclaredDrop only).
  - ClrBoundary obligations: NOT-WANTED. The check's UsesTable.Calling rows cover them.
  - The IsElided hunks in Origins, Origins.Survey, PurityJudge, ReadonlyAnalyzer, ReadonlyInference and PositionAnalyzer: ABSENT.
  - All of C5 is blocked: the tip has no signature pass, no body routine and no reports mapping, so no MemberSignature or OwnershipAnnotation is produced.

## Proposed packets

### R1 Relocate the remaining shape statics  (after: nothing; changes behaviour: False; ~250 lines)
- files: OwnershipAnalyzer.Resolved (with a shape-only Place.Of), Parents, Tracked, ReturnsOwned; ThisTiers.Display, LendTier, Declared, and the old-branch-only Through, ValueReceiver, ExtensionReceiver, IsSelection, UncopiedStruct; TierAnalyzer.PassedByBareRef, BareRef, BareRefRemedy; OwnershipFlow.Spelled to a display helper; point the ThisTiers.IsOwned callers (ReadonlyInference, Origins, PurityJudge, LocalLifetimes) at OwnedProvenance.IsOwned
- why: Every later packet and the switch-over need these off the classes that are deleted. They answer shape and declaration questions only.

### R2 Neutral analysis plumbing  (after: R1; changes behaviour: False; ~650 lines)
- files: ConformanceAnswers (nullable interner), CallArguments (without WithContext), SlotBorrowArguments, ThisReach, TaskHomes, Flow/HandedThroughout, Flow/ConstructorStores, FlowGraphs Model/Clones/MemberOf (no pending registry)
- why: New helpers with no reader yet. Deconstructions IsSplit/Elements/Spreads joins this packet once map A lands LeaseSplit.

### R3 Declaration rules: owned fields, composites, disciplines, constraints  (after: R1; changes behaviour: True; ~800 lines)
- files: Rules/OwnedFieldTypes, OwnedFieldTypeAnalyzer, OwnedCompositeAnalyzer, DisciplineAnalyzer, ConstraintAnalyzer, ConstraintEntailment, PurityAnalyzer, RefStructPositionAnalyzer; runner; tests: OwnedFieldTypeDecisionTests update, OrdinaryHoldsTests, OwnedCompositeTests, OwnedCompositeDecisionTests, ContainmentMatrixDecisionTests, BaseDropObligationTests, StaticOwnedFieldTests, Constraint* tests
- why: Lands declaration diagnostics. Check the baseline: it also removes the ArrayElementDiscipline and OwnedSubstructuralBinding body checks.

### R4 Declaration rules: declaration Tiers, async results, slot returns  (after: R3; changes behaviour: True; ~1100 lines)
- files: DeclarationSites, DeclarationTiers, DeclarationTierAnalyzer (without its ReadonlyStorage use until R6), AsyncResults, AsyncResultAnalyzer, TupleDisciplineAnalyzer, SlotSignatures (OwesOwnedReturn), ConformanceAnalyzer (SlotReturnNotOwned and SynthesizedDrop roots; no CloneSlotConsumesReceiver), SlotFillers without ChangesInPlace, PurityInference; runner; DeclarationTier* and AsyncResultDecision tests, DeclarationTierFragments, CloneConformance/SynthesizedDropConformance tests
- why: Lands Req 1, 3, 4, 6 and 12.1 declaration refusals. Needs UnionMembers and MovesScrutinee, both present.

### R5 Owned type arguments  (after: R4 and the map-A packet that adds ClosingSite, ConstraintBound, ImplementsList, CompositeApplication.ThroughAlias; changes behaviour: True; ~550 lines)
- files: Rules/OwnedTypeArguments, OwnedTypeArgumentAnalyzer, runner, OwnedTypeArgument* tests
- why: Does not compile without those model symbols.

### R6 Readonly storage and positions  (after: R4; changes behaviour: True; ~350 lines)
- files: ReadonlyStorage (without the StructReceivers hunk), PositionDecision, PositionAnalyzer (without JudgeMovedIn), ReadonlyAnalyzer and .Frame, ReadonlyInference (OwnedSlots hunks), DeclarationTierAnalyzer's ReadonlyStorage use; ReadonlyStorageTests
- why: Moves the readonly field escape check into ReadonlyStorage and changes which writes a pure body refuses.

### R7 Lending conventions in the flow rules  (after: R2 and the map-A binder packet for LendingConvention.ByLocation; changes behaviour: True; ~700 lines)
- files: FactFlow and FactFlow.LoopChanges (ByLocation), RefinementAnalyzer (slot borrow), DefiniteAssignmentAnalyzer JudgeLentFields and whole-this store, AssignabilityAnalyzer to ValueTargets (decide on the lent-argument skip), FlowGraphBuilder operator-call target step, Replace's Evaluate(slot) if wanted; SlotBorrowFactTests, LendingConventionTests
- why: Flow changes reach every flow rule. ByLocation is a declaration answer (parameter Tier and type) under the design.

### R8 Purity soundness  (after: R2, R4; changes behaviour: True; ~650 lines)
- files: Origins (all but the IsElided, Retains and StructReceivers hunks), Origins.Survey (SpreadEscapes, operator and accessor hand-offs), PurityJudge (OwnedSlots slots, removal of the HeldByAnotherOwner refusal), PurityJudge.Calls (receiver-type message, synthesized Drop, owned-type exemption), ThisEscapes purity part (Trusted, extension receivers, LeaksReceiver); Purity* and Origins tests
- why: These are soundness fixes the old branch made. ThisEscapes.Retains is left out because it reads the constructor body.

### S Prerequisite outside this map: the check publishes  (after: R1; changes behaviour: True; ~0 lines)
- files: signature pass building Signatures, the body routine building OwnershipAnnotation, the reports mapping, and an IProgramAnalyzer for the check
- why: Nothing on the tip produces MemberSignature or OwnershipAnnotation yet. Every NEEDS-CHECK item waits for it.

### R9 Switch-over  (after: S, R1; changes behaviour: True; ~4500 lines)
- files: register the check; delete OwnershipFlow*, OwnershipAnalyzer, TierAnalyzer, OwnedDestinations, LocalOwnership, ThisTiers (statics already moved), RefAliases, Rules/Place, WithScopes, InferenceUses; trim EscapeAnalyzer.Why to ref struct and IsRef; drop localOwnership and RefusesReceiver/RefusesLend from PurityJudge(.Calls); rewire PurityJudge.Exits LoanedBy, LifetimeOwners, LocalLifetimes, LifetimePlan, LentValues, BodyEmitter:731 and LifetimeLowering:78 to OwnershipAnnotation.Tiers; remove FlowGraphs.OwnershipOf; rename MIST0486; delete the tests in list (3) and OwnershipFragments/OwnedFieldFragments
- why: Mostly deletions, about 4,000 lines out and 300 in.

### R10 Readers of a member's level on this  (after: R9, R4, R6; changes behaviour: True; ~700 lines)
- files: StructReceivers, Cells, SlotFillers.ChangesInPlace, ConformanceAnalyzer CloneSlotConsumesReceiver, ClrBoundaryAnalyzer callbacks, LocalLifetimes ConsumesReceiver and SpendsThis hunks, ReadonlyInference StructReceivers.Changed, ReadonlyStorage and Origins StructReceivers.IsLocated hunks
- why: Each of these reads tiers.Required today. It becomes Signatures.Of(member).Level.

### R11 Readers of the annotation  (after: R9 and the map-A packet for CloneExpression pending fields; changes behaviour: True; ~1300 lines)
- files: LifetimePlan, LifetimeOwners, LentValues and LocalLifetimes old hunks, Flow/StructLeases, Flow/Temporaries, FlowGraphs pending-clone registry, IsElided hunks in Origins, Origins.Survey, PurityJudge, ReadonlyAnalyzer, ReadonlyInference and PositionAnalyzer.JudgeMovedIn
- why: Reads OwnershipAnnotation.Tiers and Clones in place of LocalOwnership.For and IsElided.

### R12 Ended values and exit drops  (after: R10, R11, R2; changes behaviour: True; ~800 lines)
- files: Flow/EndedValues, Flow/LendingSlots, Refinements/FieldEffects, PurityJudge.Exits
- why: EndedValues depends on LocalLifetimes.ConsumesReceiver/IsHeld and LentValues.TestedTemporary from R10 and R11.

### R13 Readers of context reads and fresh returns  (after: R9; changes behaviour: True; ~450 lines)
- files: Producers, the ContextCalls PropertyAnswers and exchange hunks, ContextAnalyzer (exchange on context-bound local, JudgeNativeFills), CloneFreshnessAnalyzer on MemberSignature.ReturnsFresh
- why: Reads MemberSignature.Reads and ReturnsFresh. JudgeNativeFills also needs the name of the member a read goes through.

### R14 Backend stand-ins (decide first)  (after: R10, R11, R2; changes behaviour: True; ~650 lines)
- files: LentLocationDecision and AsyncRegions, LiftOperands, Rules/LocationLimitAnalyzer
- why: These are backend shortfall refusals and are UNSURE. They need the level on this and the annotation.

### Not covered by the check
Old answers some file needs that nothing the check publishes covers. The check publishes OwnershipAnnotation (Tiers per local, Clones per CloneExpression) and MemberSignature (Level, Reads, ReturnsFresh, Needs, Readonly). On the tip nothing produces either yet.
1. ThisEscapes.Retains / LocalOwnership.Retains (Req 1.3): whether constructing an owned value type leaves `this` with another holder. Origins.cs and Origins.Survey read it. It is a whole-body answer about a constructor and is not in MemberSignature.
2. ContextAnalyzer.JudgeNativeFills reads FlowGraphs.Shared.Reads.OwnedReadsOf. That gives the Key type and the Through member that the OwnedContextReadBySlotFill message names. ContextRead carries only Type and Tier, so the 'through' member is not published.
3. FlowGraphs.DecidingRootOf: the backend finds the body that decides a pending CloneExpression. OwnershipAnnotation is per body, and no published index maps a CloneExpression to its annotation. The CloneExpression IsPending, PendingInto, PendingFrom and PendingSelf fields that ThisEscapes, StructLeases and Temporaries read are also absent from the tip model.
4. LocalOwnership.IsView(expression), read by BodyEmitter:731 and LifetimeOwners:292. The annotation gives a local's Tier, but IsLoan also requires the initializer to name a place and excludes Relevant values at Tier None. Those parts must be re-derived from the declaration, so the published answer alone does not fully cover it.
5. ThisTiers.FieldUses(callee): which fields a member writes. DefiniteAssignmentAnalyzer.JudgeConstruction reads it. Nothing publishes it, but the design moves Req 21.1 and 21.10 into the check, so it is not needed.
6. TierAnalyzer.RefusesReceiver/RefusesLend with LocalOwnership, which PurityJudge.Calls uses to stay quiet where ownership refuses. Nothing published replaces it, and nothing should: removing it may let purity report where ownership also reports.
7. Diagnostics the old rules report on the tip that the design's report tables do not name. Whether the check covers them is unconfirmed: OwnedReturnNotOwned (OwnershipAnalyzer.JudgeOwnedReturns via Origins), OwnedSourceNotOwned and NotClonable (OwnedDestinations, including default-block entries of owned fields via JudgeDefaults), LentConstructionNotFresh, SharedExtract, ThisTierMismatch, CompositeState, FieldStateCall and LoopMove.
8. Formatting an owned value through a .NET formatter (old ClrBoundary.FormatRefused/MistFormatter). The uses table has InterpolatedStringHole rows, but whether they refuse a .NET formatter on an owned value was not confirmed.
9. Old ClrBoundary.RefusedElement: a .NET enumerator's Current yielding an owned value. Whether the ForEachStatement row covers it was not confirmed.

### Not read
- The full bodies of most absent old files. They were classified from their member lists, their dependency greps and the map.
- ValueTargets against AssignabilityAnalyzer line by line, so whether the extraction is behaviour-neutral is unknown.
- The old hunks of LentValues, LifetimeOwners and LocalLifetimes in detail. Some parts may not depend on body answers.
- The full old ContextCalls.Sites.
- Old ThisTiers.DropsReceiver and Through, to check whether they read bodies.
- The old branch's binder LendingConvention, to confirm ByLocation is declaration-only.
- The backend (maps A and B).
- Test contents beyond references. The test-case counts come from a regex scan: [Fact]/[Theory] plus InlineData rows; MemberData/TheoryData rows are not counted. Fragment classes whose old-analyzer use sits behind instance helpers or name dispatch were counted by inspection, so some numbers are lower bounds. OwnershipDecisionTests was not opened.
- design.md beyond "Reports, and what the emitter reads" and "Size, tests and what it replaces".
