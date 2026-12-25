# Inventory B: emitter, samples, book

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

- **Source/Mist/Backends/CSharpTranspiler/Lowering/ExchangeLowering.cs** [PORT] PORTED
    - missing: none
    - kind: -
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: diff aa16b2f07..tip shows only the doc comment rewrapped; landed in 9135cc1df
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.Exchange.cs** [PORT] PARTLY
    - missing: (1) the `LifetimeLowering.Active.Overwrite(replace)` branch that wraps the replace in `MistOwnership.Ended(..., DropInsertion.EndChain(..))` so a replaced value nothing holds is ended; (2) RenderLocation spells a local through `Spelled(local)` (cell/hand-off) instead of `LocalNames.Of`
    - kind: BEHAVIOUR (1, ends linear/relevant values a replace yields); NEUTRAL (2, Spelled equals LocalNames.Of until cells or hand-offs exist)
    - readsOldAnswer: none directly
    - needsFromCheck: indirect: LifetimePlan.Overwrite must come from a plan that reads OwnershipAnnotation.Tiers instead of LocalOwnership.For
    - evidence: tip has EmitSwap/EmitReplace/RenderLocation (9135cc1df); diff aa16b2f07..tip removes the Overwrite branch
- **Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs** [PORT] PORTED
    - missing: none (tip's own equivalent)
    - kind: -
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: tip has Replace/Swap operand rows, Replace in value-first order (Req 8.5, old had slot first); old also listed Replace/Swap in Lower's spill condition, which tip omits, but Lower is reached only when an operand is Conditional and exchange operands never are, so the omission is inert
- **Source/Mist/Backends/CSharpTranspiler/Emitter/DiscardedResult.cs** [PORT] PORTED
    - missing: none
    - kind: -
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: diff aa16b2f07..tip empty
- **Source/Mist/Backends/CSharpTranspiler/Emitter/ConditionalLowering.cs** [PORT] PARTLY
    - missing: Assignment target spelled `BodyEmitter.Spelled(local)`; switch-arm body wrapped in `BodyEmitter.EmitLoweredArm(arm, ...)` so a lowered arm releases its pattern owners
    - kind: NEUTRAL (Spelled); BEHAVIOUR (EmitLoweredArm, Req 10 hand-off)
    - readsOldAnswer: none directly
    - needsFromCheck: indirect via lifetime plan (LifetimePlan.Bound/Taken/HandOffs)
    - evidence: tip has the Discarding hunk (Swap/Replace get no `_ =`); diff aa16b2f07..tip shows two hunks absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs** [PORT] PARTLY
    - missing: `CellEmitter.Reset();` and `using var pending = PendingTasks.Enter(model);`
    - kind: NEUTRAL wiring, lands with the cells/PendingTasks packet
    - readsOldAnswer: none directly
    - needsFromCheck: PendingTasks.Enter's cell half needs the level on `this` (Signatures.Of(member).Level) for HoldsThis
    - evidence: tip has ExchangeLowering.Reset(); lacks two lines
- **Source/Mist/Backends/CSharpTranspiler/Emitter/RuntimeFiles.cs** [PORT] PARTLY
    - missing: `Write(CellEmitter.Used(), "__Cells.g.cs", CellEmitter.Emit, ...)`
    - kind: NEUTRAL (inert until cells are emitted)
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: tip writes __Exchange.g.cs; lacks __Cells.g.cs
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs** [PORT-WITHOUT] PARTLY
    - missing: Every other hunk: EmitScoped, per-member blockingAwaits via TaskReleases.CanAwait and EmitAsMistAsync, ReleasedThis/SpentReceiver/ReleasedStorage at exit, HoldOwnStatement/EndOwnStatement/EmitReplacing, ref-struct scopes (EmitHeldRefStruct), CompletedFirst everywhere a release is emitted, cell/located/lent-copy arguments (EmitCell/EmitLocated/EmitLentCopy), lease `ref` locals (LeaseLocation), in-place `with` installs (CellEmitter.InPlace, EmitInstalled, DropChain(held, installed), ReleasesInstalled), EmitEnding on loops, PendingTasks.Settles -> EmitSettled, swap marks, EmitReceiverDrop, EmitClone dispatch, LendsCells/EmitCelled, IsBlockSibling/EmitSiblingCall, LentOperand for casts, `AssignmentExpression replacing when Active.Replaced(...)`, Spelled/OwnerSpelling/CellEmitter.Read locals, lambda HeldParameters and LifetimeLowering.Enter(lambda), EnteringTests/HoistingTests on `is`, EmitEndingArm/EmitKept on switch arms, ended initializer entries, EmitLentReceiver, LiftEmitter/EmitAsyncBlock, CompletesInPlace; the deconstruction hunk `LocalOwnership.Taken(deconstruction)` must NOT port
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: LocalOwnership.Taken (drop), PendingTasks.Settles (<- PendingLoans/OwnershipFlow.Lease), LifetimeOwners.IsView, LentValues.Within; tip line 731 reads LocalOwnership.IsView via LifetimePlan.Ownership
    - needsFromCheck: OwnershipAnnotation.Tiers (via the lifetime plan; also replaces `plan.Ownership?.IsView` at tip line 731), OwnershipAnnotation.Clones (EmitClone), Signatures.Of(member).Level (receiver drops, CanAwait by-location, cells of `this`), Signatures Reads + parameter Tiers + InvocationExpression.InAsyncContext (settle decision)
    - evidence: tip diff since base is only the SwapExpression/ReplaceExpression cases (+8); old +172/-108
- **Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs** [PORT (ReleasedThis, ReleasedReceiver, receiver arm of Moves re-based)] PARTLY
    - missing: ExitAction/DropChain over collapsed unions and optionals (`?.Drop()`), InheritedDrop, owned type parameters, EndChain/ScopeExitChain, ReleasedStorage (properties; relevant slots via HandedThroughout.Holds), deconstruction-target release, ReleasedParameters by written Tier and constructor chains, lambda parameters, ReleasedThis/ReleasedReceiver, DropsAtScopeExit over UnionMembers via OwnedTypes.DisciplineOf, ReleasesInstalled, Moves counting consumed receivers, StaysWithCaller, ForeignMembers.Taken in MovesThroughArguments, EndedValues.IsDiscardedTask
    - kind: BEHAVIOUR + NEEDS-CHECK (receiver half)
    - readsOldAnswer: LifetimeOwners.SpendsThis/SpentReceiver and LocalLifetimes.ConsumesReceiver (-> ThisTiers.Required), LocalLifetimes.Plan/IsHeld/StaysWithCaller (-> LocalOwnership.For)
    - needsFromCheck: Signatures.Of(member).Level == Owned for ReleasedThis/ReleasedReceiver/Moves receiver arm; OwnershipAnnotation.Tiers through LocalLifetimes.Plan
    - evidence: tip changed one line: DropsAtScopeExit reads OwnedTypes.Substructural (b47ab53f5), the neutral home of the old OwnershipAnalyzer.Substructural; old +196/-93 otherwise absent
- **Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.Synthesized.cs** [PORT] ABSENT
    - missing: whole file (SynthesizesDrop via DropSynthesis.Synthesizes, Drop modifiers across hierarchies, UnsharedDrop, droppable properties, generic slot via MistOwnership.Released, task slots completed)
    - kind: BEHAVIOUR
    - readsOldAnswer: none; depends on DropSynthesis (PM, absent on tip) and CloneDemand.SubclassesOf (absent); ConcreteType.SynthesizedDrop/DropsInSubclass exist on tip but nothing sets them
    - needsFromCheck: none
    - evidence: cat-file -e on tip fails
- **Source/Mist/Backends/CSharpTranspiler/Lowering/LifetimeLowering.cs** [PORT] ABSENT
    - missing: +354: plan entry for an expression root, pattern owner flags and hand-off helpers, located temporaries, LendCopy, Release, Replacing, released-at-exit tracking, MistOwnership helpers (Replaced, Released, Ended, Initialized, Lent, LendCopy, Handing, HandingRef, Bound, Kept, Ending)
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: LentValues.Once(.., LocalOwnership) (IsLoan), LocalLifetimes.Plan (-> LocalOwnership.For), PatternBindings.Sites (syntactic; ports)
    - needsFromCheck: OwnershipAnnotation.Tiers for LifetimePlan.Ownership and LentValues.Once's loan test
    - evidence: no tip diff since base; tip line 78 still calls LentValues.Once(statement, Active.Ownership)
- **Source/Mist/Backends/CSharpTranspiler/Lowering/PendingTasks.cs** [PORT-WITHOUT] ABSENT
    - missing: cells half (ByValue, InCell, CellsThis, first loop of Decide); the producer/settle half and HoldersOf/IsAssigned stay behind and need a new settle decision
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: Cells.Of/ByValue/HoldsThis (HoldsThis -> StructReceivers.Changes -> ThisTiers.Required), PendingLoans.Operands/Temporary (-> OwnershipFlow.Lease), FlowGraphs.Shared.Reads.HoldsForItsCall (old ContextReads, absent on tip), Producers.Is, TaskHomes, OwnershipAnalyzer.Parents/Unwrapped, new ThisTiers()
    - needsFromCheck: CellsThis/HoldsThis: Signatures.Of(member).Level; settle: callee parameter Tiers + Signatures.Of(callee).Level + .Reads + InvocationExpression.InAsyncContext (exists on tip)
    - evidence: cat-file -e on tip fails
- **Source/Mist/Backends/CSharpTranspiler/Lowering/TaskReleases.cs** [PORT] ABSENT
    - missing: CanAwait, OwesAwait, HeldField, Completion, Complete
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: StructReceivers.ByLocation (-> ThisTiers.Required), StructLeases.Holds (-> LocalOwnership.For), PendingTasks.SettlesIn (-> PendingLoans), LocalLifetimes.Plan
    - needsFromCheck: CanAwait: Signatures.Of(member).Level (by-location receiver) and OwnershipAnnotation.Tiers (struct lease locals); OwesAwait: the new settle decision
    - evidence: cat-file -e on tip fails
- **Source/Mist/Backends/CSharpTranspiler/Lowering/TaskCombinators.cs** [PORT] ABSENT
    - missing: MistTasks.Complete, Settle, SettleAsync
    - kind: NEUTRAL (helpers emitted only when used)
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff; grep finds no Complete/Settle
- **Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncLifts.cs** [PORT] ABSENT
    - missing: NeedsAwait over any root, DiscardsTask, ReplacesHeldField
    - kind: BEHAVIOUR
    - readsOldAnswer: none (TaskReleases.HeldField)
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncPromotion.cs** [PORT] ABSENT
    - missing: promotion via TaskReleases.CanAwait/OwesAwait; struct local functions taking the receiver (TakesReceiver); Methods internal
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: through TaskReleases (see that row)
    - needsFromCheck: through TaskReleases: Signatures Level, annotation Tiers, settle decision
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Lowering/CloneDemand.cs** [PORT-WITHOUT] ABSENT
    - missing: selected leaves of a clone source, cast/implicit-conversion operands cloned for borrowed struct parameters (LendingConvention.ClonesOperand), LendCopy constructions for owned-constrained closings, SubclassesOf; the elision case must read the annotation
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: LocalOwnership.IsElided, CallArguments.Of (-> FlowGraphs.Shared.Reads.ArgumentsOf, old ContextReads), OwnershipAnalyzer.Selected (-> Operands.Selected on tip)
    - needsFromCheck: OwnershipAnnotation.Clones[copy] == false replaces `LocalOwnership.IsElided(copy)`
    - evidence: no tip diff since base; tip still demands per CloneExpression only
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.Clones.cs** [PORT-WITHOUT] ABSENT
    - missing: EmitClone switch: elided case, lifted case (LiftedCloneEmitter), class-bound type parameter cast (CloneDerivation.ClonableBound absent on tip; OwnedTypes.ClassBound present)
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: LocalOwnership.IsElided
    - needsFromCheck: OwnershipAnnotation.Clones for the elided case
    - evidence: file absent; tip BodyEmitter.cs:1138-1149 emits CopiesOwnedFields/ClonesAsItself/plain .Clone()
- **Source/Mist/Backends/CSharpTranspiler/Emitter/LiftedCloneEmitter.cs** [PORT] ABSENT
    - missing: whole file
    - kind: BEHAVIOUR
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: file absent; CloneExpression.IsLifted exists on tip but nothing reads it
- **Source/Mist/Backends/CSharpTranspiler/Emitter/GenericStructConstruction.cs** [PORT] ABSENT
    - missing: switch to OwnedDeclarations.Holds(field) / type.IsOwned
    - kind: BEHAVIOUR
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: tip line 22 still OwnedProvenance.IsOwned; OwnedDeclarations.Holds exists on tip and answers differently (adds linear/affine and base types, drops field-level owned)
- **Source/Mist/Backends/CSharpTranspiler/Emitter/DropEmitter.cs** [PORT] ABSENT
    - missing: virtual/override/new Drop, base.Drop(), flattened struct base fields, property storage, Declared
    - kind: BEHAVIOUR
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/UnionDropEmitter.cs** [PORT] ABSENT
    - missing: whole file (Drop, DropAtScopeExit, AwaitAtScopeExit on union carriers)
    - kind: BEHAVIOUR
    - readsOldAnswer: none (UnionMembers exists on tip)
    - needsFromCheck: none
    - evidence: file absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/UnionCarrierEmitter.cs** [PORT] ABSENT
    - missing: UnionDropEmitter.Emit call; ValueTask narrowing spelled `T?` (TaskResult.IsValueTask exists on tip)
    - kind: BEHAVIOUR
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/MethodEmitter.cs** [PORT] ABSENT
    - missing: Drop modifiers and try/finally base.Drop(); static method over StrongBox for a celled this; union-specialized type parameters moved into Declared
    - kind: BEHAVIOUR + NEEDS-CHECK (cell part)
    - readsOldAnswer: PendingTasks.CellsThis (-> Cells.HoldsThis -> ThisTiers.Required)
    - needsFromCheck: Signatures.Of(method).Level for PendingTasks.CellsThis
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/TypeEmitter.cs** [PORT] ABSENT
    - missing: report UnsharedDrop
    - kind: BEHAVIOUR (new diagnostic)
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: BackendDiagnostics.UnsharedDrop is registered on tip but nothing reports it
- **Source/Mist/Backends/CSharpTranspiler/Emitter/ReadonlyEmission.cs** [PORT] ABSENT
    - missing: DropInsertion.PropertiesOwedBy check
    - kind: BEHAVIOUR
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/AmbientProvider/MethodProjector.cs** [PORT] ABSENT
    - missing: IsReadonly from IsReadOnlyAttribute
    - kind: BEHAVIOUR (readonly judgments of .NET methods)
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/AmbientProvider/StorageProjector.cs** [PORT] ABSENT
    - missing: GCHandle-family storage marked incomplete
    - kind: BEHAVIOUR (copyable judgments)
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/ArgumentKeywords.cs** [PORT] ABSENT
    - missing: no keyword for celled/by-value async parameter; `ref` for LendingConvention.ByLocation
    - kind: BEHAVIOUR
    - readsOldAnswer: none
    - needsFromCheck: none (declaration-level), but needs LendingConvention (PM, absent) and PendingTasks cells half
    - evidence: tip For() switches on Direction only
- **Source/Mist/Backends/CSharpTranspiler/Emitter/ParameterEmitter.cs** [PORT] ABSENT
    - missing: cell parameter types, `scoped ref` by-location, by-value async `readonly ref`
    - kind: BEHAVIOUR
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.LentLocations.cs** [PORT (LeaseLocation re-based)] ABSENT
    - missing: whole file
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: StructLeases.Of(LocalOwnership) (-> LocalOwnership.For/IsCandidate), LocalOwnership.Empty, FreshLeaves.All (-> LocalOwnership.Fresh/IsElided), ThisTiers.IsValue (-> OwnedTypes.IsValue on tip)
    - needsFromCheck: OwnershipAnnotation.Tiers for a struct lease local's `ref`/`ref readonly` (StructLeases.Of); OwnershipAnnotation.Clones inside FreshLeaves
    - evidence: file absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CarrierCalls.cs** [PORT] ABSENT
    - missing: struct receiver by location, handed receiver, IsBlockSibling/EmitSiblingCall (non-v3)
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: StructReceivers.ByLocation (-> ThisTiers.Required)
    - needsFromCheck: Signatures.Of(callee).Level for StructReceivers.ByLocation
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/ExtensionBlockEmitter.cs** [PORT] ABSENT
    - missing: `this ref` receiver or cell, getter receiver context, held getter body, CarrierTypeParameters internal
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: StructReceivers.ByLocation, PendingTasks.CellsThis
    - needsFromCheck: Signatures.Of(member).Level
    - evidence: tip line 155 emits `this T name` only
- **Source/Mist/Backends/CSharpTranspiler/Emitter/LocalFunctionEmitter.cs** [PORT] ABSENT
    - missing: ref/in receiver for a struct member's local function
    - kind: BEHAVIOUR
    - readsOldAnswer: ThisReach.Reaches (syntactic, absent on tip), ReadonlyInference
    - needsFromCheck: optional: Signatures.Of(localFunction).Needs/Level instead of ThisReach
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/ReceiverSpelling.cs** [PORT] ABSENT
    - missing: spelling override for a celled this, Celled, scope restore
    - kind: BEHAVIOUR (general fix: nested Enter restores outer scope; effect on existing programs unmeasured)
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.Cells.cs** [PORT] ABSENT
    - missing: whole file
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: PendingTasks.CellsThis/InCell, ThisTiers.ReceiverOf/IsValue (neutral homes Operands.ReceiverOf/OwnedTypes.IsValue exist), OwnershipAnalyzer.Unwrapped (-> Operands.Unwrapped), FreshLeaves.All, SlotBorrowArguments.Location, LifetimeLowering.LentAt/LocatedAt
    - needsFromCheck: Signatures.Of(member).Level (CellsThis)
    - evidence: file absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/CellEmitter.cs** [PORT] ABSENT
    - missing: whole file
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: LentLocationDecision.InstalledByLocation/Reinstalled (-> StructReceivers.Changes -> ThisTiers.Required), LendingConvention.PassesLocation, OwnedSlots.Clones, ThisTiers.IsValue, OwnershipAnalyzer.Unwrapped, PendingTasks.ByValue/InCell
    - needsFromCheck: Signatures.Of(member).Level via PendingTasks/LentLocationDecision
    - evidence: file absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ContextInstalls.cs** [PORT] ABSENT
    - missing: whole file
    - kind: BEHAVIOUR
    - readsOldAnswer: LentLocationDecision.Reinstalled (type and syntax), UnionMembers.Of (on tip)
    - needsFromCheck: none directly
    - evidence: file absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.EndedEntries.cs** [PORT] ABSENT
    - missing: whole file
    - kind: BEHAVIOUR
    - readsOldAnswer: LifetimePlan.Overwrite/EndGuard (Flow, absent)
    - needsFromCheck: indirect via lifetime plan
    - evidence: file absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.EndedValues.cs** [PORT] ABSENT
    - missing: whole file
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: LentValues.Once(.., Ownership) (-> LocalOwnership.IsLoan), EndedValues.Whole/StoreOf, ConstructorStores.First, Exchanges.TakeOf (on tip), ThisTiers.IsValue
    - needsFromCheck: OwnershipAnnotation.Tiers (LentValues.Once's loan test)
    - evidence: file absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.HeldValues.cs** [PORT] ABSENT
    - missing: HoldsLent/EmitHeld
    - kind: BEHAVIOUR
    - readsOldAnswer: LentValues.Within (tip has it; old adds a discarded argument)
    - needsFromCheck: none
    - evidence: file absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.LoopCarriers.cs** [PORT] ABSENT
    - missing: whole file
    - kind: BEHAVIOUR
    - readsOldAnswer: LifetimeLowering.Renewed
    - needsFromCheck: none
    - evidence: file absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PatternOwners.cs** [PORT] ABSENT
    - missing: whole file (Handing/HandingRef/Bound, Kept, Ending)
    - kind: BEHAVIOUR
    - readsOldAnswer: LifetimeOwners.Bind, PatternBindings.Sites (syntactic part of an old rule file)
    - needsFromCheck: indirect via lifetime plan
    - evidence: file absent; TypeTestPattern/TuplePattern.MovesScrutinee exist on tip, read only by FlowGraphBuilder and UsesTable.Patterns
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PendingTasks.cs** [PORT-WITHOUT] ABSENT
    - missing: EmitSettled, HeldParameters; CompletedFirst/Completed stay behind
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: PendingTasks.HoldersOf/IsAssigned (stay behind)
    - needsFromCheck: settle decision from signatures
    - evidence: file absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.RefStructLocals.cs** [PORT] ABSENT
    - missing: whole file
    - kind: BEHAVIOUR
    - readsOldAnswer: LentLocationDecision.AcrossAwait (syntactic), RefStructs.Is
    - needsFromCheck: none
    - evidence: file absent
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SpentReceivers.cs** [PORT] ABSENT
    - missing: EmitReceiverDrop, SpentReceiver
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: LocalLifetimes.ConsumesReceiver (-> ThisTiers.Required), ThisTiers.DropsReceiver (type-level; needs a neutral home)
    - needsFromCheck: Signatures.Of(callee).Level == Owned
    - evidence: file absent; tip consumes a receiver only through an explicit Drop (LocalLifetimes.cs:320, DropInsertion.IsExplicitDrop)
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.Tasks.cs** [PORT] ABSENT
    - missing: EmitSynchronousBlock, EmitInTask, Released/ReleasedField, EmitAsyncBlock
    - kind: BEHAVIOUR
    - readsOldAnswer: none (TaskResult.Awaits on tip)
    - needsFromCheck: none
    - evidence: file absent; tip emits lift and async block inline at BodyEmitter.cs:1100-1136
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.Sequencing.cs** [PORT] ABSENT
    - missing: CompletesInPlace
    - kind: BEHAVIOUR (lands with Tasks)
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: tip line 110 still passes blockingAwaits
- **Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CompoundAssignment.cs** [PORT] ABSENT
    - missing: Spelled(local)
    - kind: NEUTRAL (Spelled equals LocalNames.Of until cells/hand-offs)
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/AccessorEmitter.cs** [PORT] ABSENT
    - missing: EmitSynchronousBlock, HoldsLent/EmitHeld
    - kind: BEHAVIOUR (accessor bodies with blocking awaits; held expression bodies)
    - readsOldAnswer: LentValues.Within
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/CastOperatorEmitter.cs** [PORT] ABSENT
    - missing: EmitSynchronousMethodBody
    - kind: BEHAVIOUR (general)
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/StructInitEmitter.cs** [PORT] ABSENT
    - missing: EmitSynchronousBlock
    - kind: BEHAVIOUR (general)
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/StatementHost.cs** [PORT] ABSENT
    - missing: HoldsLent/EmitHeld
    - kind: BEHAVIOUR
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/ConstructorEmitter.cs** [PORT] ABSENT
    - missing: hoist chain arguments that hold lent values
    - kind: BEHAVIOUR
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/DefaultEmitter.cs** [PORT] ABSENT
    - missing: field default held
    - kind: BEHAVIOUR
    - readsOldAnswer: none
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/ForLowering.cs** [PORT] ABSENT
    - missing: lowering when a loop renews lent values or a pattern variable enters its body
    - kind: BEHAVIOUR
    - readsOldAnswer: LifetimeLowering.Renewed
    - needsFromCheck: none
    - evidence: no tip diff since base
- **Source/Mist/Backends/CSharpTranspiler/Emitter/LiftEmitter.cs** [PORT-WITHOUT] ABSENT
    - missing: whole file; operand choice re-based
    - kind: BEHAVIOUR + NEEDS-CHECK
    - readsOldAnswer: LiftOperands.Of(lift, new ThisTiers()) (-> ThisTiers.Required, LocalOwnership.IsElided, OwnershipFlow.Action)
    - needsFromCheck: callee parameter Tiers (declaration) + Signatures.Of(callee).Level
    - evidence: file absent
- **samples/Ownership/ExchangeDemos.mist** [PORT] ABSENT
    - missing: whole file (Req 7, 8, 9, 10, 17)
    - kind: BEHAVIOUR (baseline lines)
    - readsOldAnswer: -
    - needsFromCheck: the check must accept it; lowering needs exchange ending, PatternOwners, slot borrow
    - evidence: git diff --stat 862a73993 tip -- samples is empty
- **samples/Ownership/Program.mist, samples/Ownership/StructCopyDemo.mist (delete)** [PORT] ABSENT
    - missing: Req 1, 2, 3, 4, 15 rewrites; StructCopyDemo deletion
    - kind: BEHAVIOUR
    - readsOldAnswer: -
    - needsFromCheck: accepted by the check
    - evidence: samples unchanged on tip since base
- **samples/AsyncDropChaining, AutomaticClone, DropSemantics, NewtypeClones, OpenUnions, Purity, ReadonlyLocals, ResourceTransfer, ResultFoundation/Resources.mist, SubstructuralFieldDiscipline** [PORT] ABSENT
    - missing: all old edits
    - kind: BEHAVIOUR
    - readsOldAnswer: -
    - needsFromCheck: accepted by the check and the declaration rules
    - evidence: samples unchanged on tip since base; whether each edit compiles on the tip today is UNKNOWN (no build allowed)
- **samples/AGENTS.md, samples/__baselines__/AllFeaturesV2.out** [PORT] ABSENT
    - missing: provenance rows; +47/-71 baseline
    - kind: BEHAVIOUR
    - readsOldAnswer: -
    - needsFromCheck: -
    - evidence: unchanged on tip
- **book/src/reference/diagnostics.md** [PORT-WITHOUT] PARTLY
    - missing: rewritten text for MIST0186, 0222, 0229-0232, 0237, 0240, 0458, 0479, 0486 (rename to 'handed out shared'), 0506-0510; removal of 0233 and 0238; old-only rows 0579, 0581, 0582, 0586, 0587, 0593, 0603 (flow and backend-limit codes) must not port unless the new registry keeps them
    - kind: BEHAVIOUR-coupled (follows the registry)
    - readsOldAnswer: -
    - needsFromCheck: 0229-0232 text should describe the new reports (LeaseViolation, IncompatibleLend, ThisTierInsufficient)
    - evidence: tip +50 adds MIST0511, 0512, 0516-0520, 0531, 0532, 0536-0538, 0543, 0544, 0553-0561, 0566-0571, 0577 and its own 0613
- **book/snippets (new: ownership/exchange-operators, ownership/type-patterns, ref-parameters/slot-borrow; deleted: field-restoration, jagged-ownership, non-owned-readonly, owned-field-declaration, partial-move; renamed unrestricted -> shared-references; ~30 modified .mist)** [PORT (.mist; .cs regenerated, not copied)] ABSENT
    - missing: all
    - kind: BEHAVIOUR (regenerated .cs follows the backend)
    - readsOldAnswer: -
    - needsFromCheck: accepted by the check
    - evidence: git diff --stat 862a73993 tip -- book shows only diagnostics.md
- **book/src/advanced/{ownership,ref-parameters,substructural-field-discipline,purity,drop-semantics,nested-scoping,readonly-contexts,structured-context}.md, book/src/{introduction,standard-library/results,type-system/newtypes}.md** [PORT] ABSENT
    - missing: all chapter text
    - kind: docs
    - readsOldAnswer: -
    - needsFromCheck: -
    - evidence: unchanged on tip

## Answers to the map's questions

(0) Summary. The tip has ported only the exchange lowering from map B, in 9135cc1df. That covers ExchangeLowering, the BodyEmitter.Exchange core, the Swap/Replace cases in BodyEmitter.cs, DiscardedResult, the Discarding hunk of ConditionalLowering, the Reset in CSharpEmitterV2, the __Exchange line in RuntimeFiles and the UnitHoisting rows. One more line came from b47ab53f5: DropInsertion.DropsAtScopeExit now reads OwnedTypes.Substructural.
- Nothing else in Backends, samples or book (except diagnostics.md) differs from base 862a73993.
- The check's published types exist but nothing produces or publishes them: OwnershipAnnotation(Tiers, Clones), Signatures.Of/OfGetter/OfSetter and MemberSignature(Level, Reads, ReturnsFresh, Needs). No backend or Flow file can read them yet.
- On the tip, these PM types are present: OwnedDeclarations, UnionMembers, TaskResult.Awaits/IsValueTask, ForeignMembers.Taken, CloneExpression.IsLifted, MovesScrutinee, InvocationExpression.InAsyncContext, ConcreteType.SynthesizedDrop/DropsInSubclass (nothing sets them) and BackendDiagnostics.UnsharedDrop (nothing reports it).
- These PA types are present: OwnedTypes (ClassBound, DisciplineOf, IsValue, Substructural), Operands (Unwrapped, Selected, ReceiverOf), OwnedSlots and Exchanges.TakeOf.
- These are absent: LendingConvention, DropSynthesis, CloneDerivation.ClonableBound, CallArguments, FreshLeaves, SlotBorrowArguments, ThisReach, StructReceivers, StructLeases, Cells, LentLocationDecision, LiftOperands, HandedThroughout, PatternBindings, EndedValues, ConstructorStores, TaskHomes, Producers, ContextReads, and every Flow extension (LifetimePlan.Overwrite/Replaced/Bound/Taken/HandOffs/EndGuard, LentValues.Located/Nodes/RepeatedNodes/RepeatsBinding, LocalLifetimes.ConsumesReceiver/IsHeld/StaysWithCaller, LifetimeOwners.SpendsThis/SpentReceiver/Bind).

(1) The 21 rows: what the tip asks today, and what it must ask after the switch-over.
1. Is an inserted clone applied?
   - Tip: asks nothing. BodyEmitter.cs:1138-1149 always emits StructCopyEmitter, the source itself (ClonesAsItself) or .Clone(), and CloneDemand.cs:88-93 always demands. There is no IsPending or PendingInto on the tip model.
   - After: OwnershipAnnotation.Clones[clone], where false emits the source. Read in BodyEmitter (EmitClone), CloneDemand and the lifetime plan's move notion.
2. Does a deconstruction from a Lease clone each element?
   - Tip: asks nothing. EmitDeconstruction (BodyEmitter.cs:803) emits deconstruction.Initializer, and LeaseSplit does not exist.
   - After: no question. Release of the targets reads the targets' Tiers through the lifetime plan (tip BodyEmitter.cs:268/273 LifetimeLowering.Active.ReleaseOf(target)). LocalOwnership.Taken must not port.
3. Is a struct lease local a C# ref or ref readonly?
   - Tip: only the written ref, through RefKeywords.For(local.IsRef, local.IsReadonly) at BodyEmitter.cs:622.
   - After: OwnershipAnnotation.Tiers[local] (ReadonlyRef/Frozen/Borrowed) plus the struct type. Following the design, emit ref readonly for readonly ref wherever C# allows. "Lender written while the lease lives" is not published.
4. Which Tier did a var local get?
   - Tip: LocalOwnership.For(root), at Flow/LocalLifetimes.cs:82 (LifetimePlan.Ownership) and Flow/LifetimeOwners.cs:34 (IsLoan at :272, :371). Also LentValues.LoanedBy (LentValues.cs:45, IsLoan), called from LifetimeLowering.cs:78, and BodyEmitter.cs:731 plan.Ownership?.IsView(withBlock.Value).
   - After: OwnershipAnnotation.Tiers[local] (Holder). LifetimePlan.Ownership changes type.
5. Is a struct receiver passed by location?
   - Tip: asks nothing. CarrierCalls and ExtensionBlockEmitter:155 emit `this T`.
   - After: Signatures.Of(callee).Level (borrowed or borrowed ref on a value receiver).
6. Does a call consume its receiver? Does a member spend this or its extension receiver?
   - Tip: only an explicit Drop() call: LocalLifetimes.cs:320 and DropInsertion.IsExplicitDrop.
   - After: Signatures.Of(member).Level == Owned.
7. Is a Drop() call a consuming one?
   - Tip: method name "Drop" plus not Relevant (DropInsertion.IsExplicitDrop).
   - After: the same type-level fact. ThisTiers.DropsReceiver needs a neutral home (OwnedTypes); it is not on the tip.
8. Is a borrowed argument lent by reference, by clone or by location?
   - Tip: only Parameter.Modifier.Direction (ArgumentKeywords.For). A slot borrow reaches it as IsRef/Direction.Ref through ParameterBuilder.cs:86-100, so it is a plain ref.
   - After: the parameter's Tier and the argument's type, through LendingConvention (absent), with no check answer. FreshLeaves needs OwnershipAnnotation.Clones.
9. Which async parameters are celled or by value? Does a member cell this?
   - Tip: nothing; there are no cells.
   - After: declaration data for parameters. For this, Signatures.Of(member).Level.
10. Must a producer in a sync context be settled where it stands?
   - Tip: nothing; no settle.
   - After: the callee's parameter Tiers, Signatures.Of(callee).Level and .Reads, plus InvocationExpression.InAsyncContext (on the tip). This is a new decision replacing PendingLoans.
11. Must a task holding a lender complete first?
   - Tip: nothing.
   - After: nothing published. The design implies it is unnecessary (Req 12.5).
12. Which lift operands are evaluated at the lift?
   - Tip: none. The operand is evaluated inside Task.Run (BodyEmitter.cs:1100, AsyncLifts.NeedsAwait).
   - After: the callee's parameter Tiers plus Signatures.Of(callee).Level.
13. Is a context value held in place? Is a with a reinstall?
   - Tip: nothing. BodyEmitter.cs:159 is a cast MistContext.Peek, and :731 tests IsView.
   - After: type and syntax (LentLocationDecision, re-based off StructReceivers.Changes onto Level where that is used).
14. Where is a value dropped, and is it flagged?
   - Tip: LocalLifetimes.Plan, with moves from DropInsertion.Moves (syntactic).
   - After: the same plan reading the annotation Tiers and the Signatures Level.
15. Does an argument take the caller's obligation?
   - Tip: DropInsertion.MovesThroughArguments checks parameters[i].Modifier.IsRef only. LocalLifetimes.cs:368/396 read parameter Ownership. ForeignMembers.Taken exists but the backend does not read it.
   - After: parameter Ownership plus ForeignMembers.Taken, with no check answer.
16. Does a store, take, replace or initializer end the old value?
   - Tip: nothing; no Overwrite or Replaced in the plan.
   - After: plan extensions (EndedValues, ConstructorStores, LifetimePlan.Overwrite/Replaced). These are type-level plus constructor definite assignment, and read the Tiers.
17. Which pattern variable takes from its scrutinee?
   - Tip: the backend asks nothing. MovesScrutinee is read only by FlowGraphBuilder and UsesTable.Patterns.
   - After: MovesScrutinee (model) through the plan extension LifetimePlan.Bound/Taken/HandOffs and PatternBindings.Sites (syntactic).
18. Does a struct copy clone its owned fields?
   - Tip: CloneExpression.CopiesOwnedFields plus OwnedStructCopies.Of (BodyEmitter.cs:1139, StructCopyEmitter.cs:18, CloneDemand.cs:88).
   - After: unchanged.
19. Does a type drop at scope exit?
   - Tip: OwnedTypes.Substructural (DropInsertion.cs:383), already in a neutral home. It does not see through unions.
   - After: OwnedTypes.DisciplineOf over UnionMembers (both on the tip).
20. Is a relevant slot handed on on every path in a declared Drop?
   - Tip: DropInsertion.ReleasedFields (fields only) through LocalLifetimes.Plan(body, drop, type).
   - After: HandedThroughout.Holds (syntactic, absent) plus ReleasedStorage.
21. May a local function read this as in?
   - Tip: asks nothing.
   - After: ThisReach plus ReadonlyInference, or Signatures.Of(localFunction).Level/Readonly.

(2) Lowerings of section 2.2 on the tip.
- Req 8 exchange: PARTLY.
  - On the tip: Swap, Replace (value first), take as a replace of StorageZero, no `_ =`, hoisting rows.
  - Missing: ending a replaced value nothing holds (MistOwnership.Ended), a take ending the target's old value before its store, an unused replace result ending at its statement (EmitReplacing, EndedValues), and Spelled locals.
- Req 7 borrow: PARTLY.
  - On the tip: a slot borrow is already a plain C# ref through the existing ParameterBuilder, RefKeywords and ArgumentKeywords path.
  - Missing: a borrowed linear/affine struct as scoped ref, Lent temporaries, LendCopy and clone-for-borrowed-struct, by-location receivers (extension this ref, local function ref/in), lease ref locals, and async StrongBox cells.
- Req 10 is owned: ABSENT.
- Req 19 unions: ABSENT. UnionMembers is on the tip and unused by the backend.
- Req 12 async: ABSENT.
- Req 20 context: ABSENT.
- Req 6 clone: PARTLY. The tip already had struct copy, intrinsic-as-itself and .Clone(). Missing: elision, lifted ?.Clone(), the class-bound cast, and CloneDemand's selected leaves, cast operands and LendCopy.
- Req 11 .NET boundary: ABSENT (MethodProjector, StorageProjector, ForeignMembers.Taken in DropInsertion).
- Req 21.6 level on this: ABSENT.
- Drop hierarchies: ABSENT. UnsharedDrop is registered but not reported, and DropSynthesis is absent.
- Req 21.7: ABSENT (see 4).

(3) Samples and book changed by the old branch that the tip has not changed (no book .cs read).
- Req 1/2 (only owned types are owned; an owned value needs a tier):
  - samples: AsyncDropChaining, DropSemantics, ResourceTransfer (also 10.3), ReadonlyLocals, Ownership/Program.mist.
  - book: drop-semantics/drop-elision and path-sensitive-drop; nested-scoping/ownership-scopes; ownership/cooperation-contract, move-semantics, owned-binding, owned, value-types and field-provenance (also 4); readonly-contexts/frozen-parameter and lent-frozen; ref-parameters/borrowed and readonly-ref; introduction/ticket-desk (List of owned Seat removed, Req 2/5).
- Req 3 (no tier on an ordinary type):
  - samples: NewtypeClones, OpenUnions, Purity, AutomaticClone (also 2, 5, 6).
  - book: purity/accessor-promises, promises-on-types and owned-and-frozen; newtypes/clonable-classes and self-typed-field.
- Req 4/15 (fields of an owned type; owned fields retired):
  - samples: Ownership/StructCopyDemo.mist (delete), SubstructuralFieldDiscipline (also 9.5, 19).
  - book: delete field-restoration, jagged-ownership, non-owned-readonly, owned-field-declaration and partial-move; substructural-field-discipline/compatibility-matrix and drop-guarantee-reasoning.
- Req 5 generic code: book substructural-field-discipline/generic-constraints and constraint-satisfaction.
- Req 6 clone, no implicit clone from a shared value: book ownership/auto-derived-clone, iclonable and derived-subclass-clone.
- Req 7: book ref-parameters/slot-borrow (new). Req 8: ownership/exchange-operators (new). Req 10: ownership/type-patterns (new). Samples Req 7-10: Ownership/ExchangeDemos.mist (new).
- Req 13 inference: book ownership/ownership-inference.
- Req 21.6 level on this: book ownership/with-annotation and this-tier-inference.
- Req 19/5.2 Result to union: sample ResultFoundation/Resources.mist; book standard-library/results.md.
- Req 17 (vocabulary, provenance, baseline): book ownership/unrestricted.mist renamed to shared-references.mist; samples/AGENTS.md and AllFeaturesV2.out (+47/-71).
- Chapter text: advanced/ownership.md (518 lines), ref-parameters, substructural-field-discipline, purity, drop-semantics, nested-scoping, readonly-contexts and structured-context (Req 20); introduction.md; type-system/newtypes.md.
- diagnostics.md is PARTLY ported (see its file entry).

(4) Req 21.7 operand spilling: nothing on the tip does it.
- UnitHoisting spills EARLIER operands ahead of a later unit call or a ? propagation. It treats locals as stable and never spills them. It is not triggered by a later operand containing a call, await, assignment or exchange that reaches an owned place.
- BodyEmitter.CompoundAssignment emits C# op= / ++. It expands (binds parts once) only for carried operators and accessor-reached members (Carried, UnsafeReach.Compound), never for an owned target.
- The old branch never did this either.

## Proposed packets

### P0 Publish the check's answers (outside map B, prerequisite)  (after: the check's routine and signature pass exist; changes behaviour: True; ~200 lines)
- files: Source/Mist/ProgramAnalysis/Ownership (producer of OwnershipAnnotation per body and Signatures per program, reachable from Flow and Backends); Flow/LifetimePlan.cs (Ownership becomes the annotation), Flow/LocalLifetimes.cs:82, Flow/LifetimeOwners.cs:34/272/371, Flow/LentValues.cs:36-46; Emitter/BodyEmitter.cs:731 IsView; Lowering/LifetimeLowering.cs:78
- why: Every NEEDS-CHECK item reads one of these two results. Nothing produces them on the tip. Re-pointing the lifetime plan from LocalOwnership.For changes Tier inference and therefore drops.

### P1 .NET metadata corrections  (after: nothing; changes behaviour: True; ~20 lines)
- files: AmbientProvider/MethodProjector.cs, AmbientProvider/StorageProjector.cs
- why: Independent. They change readonly and copyable judgments of .NET members.

### P2 Type-level drops, unions, hierarchies  (after: DropSynthesis (PM, absent; also sets ConcreteType.SynthesizedDrop/DropsInSubclass); changes behaviour: True; ~560 lines)
- files: Lowering/DropInsertion.Synthesized.cs; the type half of Lowering/DropInsertion.cs (ExitAction, DropChain, EndChain, ScopeExitChain, Collapsed, Optional, InheritedDrop, DropsAtScopeExit over UnionMembers via OwnedTypes.DisciplineOf, Releases, ReleasesInstalled); Emitter/DropEmitter.cs, UnionDropEmitter.cs, UnionCarrierEmitter.cs, the drop part of MethodEmitter.cs, TypeEmitter.cs, ReadonlyEmission.cs, GenericStructConstruction.cs; TaskReleases.Completion/Complete; Lowering/TaskCombinators.cs; CloneDemand.SubclassesOf
- why: Type and declaration judgments only, so no check answer is needed. It changes emitted drops for class hierarchies and unions and reports UnsharedDrop.

### P3 Clone emission without elision  (after: P2 (SubclassesOf); CloneDerivation.ClonableBound (absent); inventory-A's OwnedProvenance arms, for the emitted C# to change: the optional held type in At (`OptionalUnion.InnerType(source.Type) is { } held && Clonable(clones, held) ? held : source.Type`) and the TypeParameter arm of Clonable; changes behaviour: True; ~90 lines)
- files: Emitter/BodyEmitter.Clones.cs without the IsElided case, plus its BodyEmitter.cs dispatch; Emitter/LiftedCloneEmitter.cs; Lowering/CloneDemand.cs selected-leaves hunk only
- why: Lifted ?.Clone() and the class-bound cast change emitted C# once the binder places a clone over an optional or a class-bound type parameter. Until inventory-A's OwnedProvenance arms land, no source program reaches either case, only the Tier 2 emission tests do, so an unchanged sample trial is no evidence for them. No check answer is needed.

### P4 Calling conventions  (after: P0, P3; LendingConvention, FreshLeaves (on annotation Clones), SlotBorrowArguments, ThisReach, StructReceivers (on Signatures Level), StructLeases (on annotation Tiers), CallArguments; changes behaviour: True; ~360 lines)
- files: Emitter/ArgumentKeywords.cs and ParameterEmitter.cs (by-location parts), BodyEmitter.LentLocations.cs, BodyEmitter.CarrierCalls.cs (including the sibling call), ExtensionBlockEmitter.cs, LocalFunctionEmitter.cs, ReceiverSpelling.cs, AsyncPromotion.TakesReceiver, the argument and receiver hunks of BodyEmitter.cs, the ClonesOperand/LendCopy hunks of CloneDemand.cs
- why: It reads the level on this and the local Tiers.

### P5 Lifetime plumbing  (after: P0, P2; the Flow extensions (LifetimePlan.Overwrite/Replaced/Bound/Taken/HandOffs/EndGuard, EndedValues, ConstructorStores, LentValues.Located/Nodes/RepeatedNodes/RepeatsBinding, HandedThroughout, PatternBindings.Sites, LifetimeOwners.Bind); changes behaviour: True; ~900 lines)
- files: Lowering/LifetimeLowering.cs; Emitter/BodyEmitter.EndedValues.cs, EndedEntries.cs, HeldValues.cs, LoopCarriers.cs, PatternOwners.cs, SpentReceivers.cs; the release half of DropInsertion.cs (ReleasedStorage, ReleasedParameters by Tier, ReleasedThis/ReleasedReceiver on Level, Moves, StaysWithCaller, ForeignMembers.Taken); the statement, pattern and lambda wiring of BodyEmitter.cs (not LocalOwnership.Taken); AccessorEmitter.cs (held part), StatementHost.cs, DefaultEmitter.cs, ConstructorEmitter.cs, ForLowering.cs; ConditionalLowering.cs (Spelled, EmitLoweredArm); BodyEmitter.CompoundAssignment.cs; BodyEmitter.Exchange.cs (Overwrite branch, Spelled)
- why: Ends overwritten and replaced values, hands is-owned values off, and releases a spent this.

### P6 Clone elision switch  (after: P0, P3; changes behaviour: True; ~15 lines)
- files: Emitter/BodyEmitter.Clones.cs (case: OwnershipAnnotation.Clones[clone] == false emits the source), Lowering/CloneDemand.cs (same case)
- why: The one emitter read of the annotation's clone answer.

### P7 Synchronous bodies and tasks  (after: P4 (StructReceivers, StructLeases for CanAwait), P5; changes behaviour: True; ~330 lines)
- files: Emitter/BodyEmitter.Tasks.cs, BodyEmitter.RefStructLocals.cs, BodyEmitter.Sequencing.cs, CastOperatorEmitter.cs, StructInitEmitter.cs, AccessorEmitter.cs (sync part); Lowering/TaskReleases.cs (CanAwait, HeldField), AsyncPromotion.cs, AsyncLifts.cs; blockingAwaits/CompletesInPlace in BodyEmitter.cs
- why: Never promotes constructors, operators, conversions, Drop, ref-parameter and struct members. This changes emitted C# for existing programs too.

### P8 Cells and context installs  (after: P0, P4, P5, P7; Cells (HoldsThis on Signatures Level), LentLocationDecision; changes behaviour: True; ~650 lines)
- files: Lowering/PendingTasks.cs (cells half only), Emitter/CellEmitter.cs, BodyEmitter.Cells.cs, BodyEmitter.ContextInstalls.cs, the cell parts of MethodEmitter.cs and ParameterEmitter.cs, the CellEmitter/PendingTasks lines of CSharpEmitterV2.cs, the __Cells line of RuntimeFiles.cs, BodyEmitter.PendingTasks.cs HeldParameters
- why: StrongBox cells for slot borrows into async members, and in-place context values.

### P9 Settle and lifts  (after: P0, P7, P8; changes behaviour: True; ~200 lines)
- files: a new settle decision (replacing PendingLoans) used by BodyEmitter.PendingTasks.EmitSettled and TaskReleases.OwesAwait; Emitter/LiftEmitter.cs with LiftOperands re-based on Signatures
- why: Req 12.2/12.3 from signatures and InAsyncContext. CompletedFirst/HoldersOf are not ported.

### P10 Req 21.7 operand order  (after: nothing from the check (owned place is a type question); best after P5; changes behaviour: True; ~150 lines)
- files: new emitter work: spill a later operand containing a call, await, assignment or exchange before an owned place named earlier; expand a compound assignment through an owned value with target parts in temporaries (BodyEmitter.CompoundAssignment.cs, UnitHoisting or a sibling)
- why: The design's one emitter ordering change. Neither branch has it.

### P11 Samples, book, baseline  (after: P0-P10, the declaration rules and the check; changes behaviour: True; ~2400 lines)
- files: the samples listed (ExchangeDemos new, StructCopyDemo deleted, the rest edited), samples/AGENTS.md, AllFeaturesV2.out, book .mist snippets (3 new, 5 deleted, 1 renamed, ~30 edited), 12 chapters, the rest of diagnostics.md; regenerate book .cs with SnippetEmitter
- why: The baseline cannot pass earlier. Book .cs files are regenerated, never copied.

### Not covered by the check
1. StructLeases (row 3): whether the lender of a readonly ref struct lease is written while the lease lives. The annotation gives only the Tier. The design's fallback is to always emit ref readonly where C# allows it.
2. PendingTasks.HoldersOf/IsAssigned (row 11, which tasks a lender's release completes first): nothing is published. The design implies the question goes away.
3. Operand-level producer selection for settling (PendingLoans.Operands/Temporary, Producers.Is, TaskHomes, old ContextReads.HoldsForItsCall): Signatures (parameter Tiers, Level, Reads) say whether a call lends. They do not say which operand temporary or implicit context argument holds the grant. That part must be rebuilt syntactically.
4. Implicit context arguments at a call site (old FlowGraphs.Shared.Reads.ArgumentsOf/OwnedReadsAt in ContextReads, read by CallArguments.Of, which CloneDemand, PendingLoans and LentValues use): MemberSignature.Reads gives the callee's (Type, Tier) reads. Nothing published pairs a call with the installed value or lender that stands for each read (old ContextCapture, heldBy, installedThrough).
5. ThisTiers.DropsReceiver, ThisTiers.ValueReceiver/IsValueHolder/Through, OwnershipAnalyzer.Parents/Resolved: type and shape helpers that old backend dependencies read. They are not check answers, but nothing on the tip gives them a neutral home. OwnershipAnalyzer.Resolved stays on the tip because it reads Place.Of.
6. Every NEEDS-CHECK item: OwnershipAnnotation and Signatures exist as types, but no producer and no publication point exist on the tip. Nothing in Flow or Backends can read them yet.

### Not read
- Book .cs files (as instructed).
- The bodies of the large old files (LifetimeLowering, PendingTasks, BodyEmitter.Cells, CellEmitter, PatternOwners, EndedValues, DropInsertion). I classified them from their old diffs' symbol references, the map and the tip's absence of every symbol they need.
- The old Flow and PA helper bodies beyond grepping which old rule answers they read.
- ExchangeDemos.mist and the large book .md diffs beyond the stat and their first lines.
- Whether each sample or book .mist edit compiles on the tip today is UNKNOWN: no build was allowed.
- Map A/C dependencies (LendingConvention, DropSynthesis, the Flow extensions) are only checked for presence on the tip, not for shape.
