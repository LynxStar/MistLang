# Map C: analysis stage and tests

Range: `git diff 862a73993 aa16b2f07`. Area: `Source/Mist/ProgramAnalysis/` (167 files: 94 added, 72 modified, 1 deleted) and `Test/` (360 files: 232 added, 127 modified, 1 deleted).

Categories: TYPE = type judgment, DECL = declaration rule (Reqs 1, 3, 4, 5, 14, 19, 20.7, also 6 and 12.1 where judged at a declaration), BODY = body rule, EMIT = emitter support, SHAPE = plumbing (exchange nodes as writes, walker rows, registry), MIXED = both kinds in one file, OTHER = not ownership.

Verdict counts: PORT 56, PORT-WITHOUT 22, UNSURE 20, NO 69.
Category counts: BODY 68, SHAPE 27, EMIT 24, DECL 20, MIXED 18, TYPE 8, OTHER 2.

## 1. Per-file table (paths relative to `Source/Mist/ProgramAnalysis/`)

| Path | +/- | What | Req | Cat | Verdict | Depends on outside its folder |
|---|---|---|---|---|---|---|
| Anchors.cs | +26/-0 | Anchor sites for lease/loan facts in a body. | - | BODY | NO | LocalOwnership |
| AsyncResults.cs | +34/-0 | Decides whether an async member's result type may be owned. | 12.1 | DECL | PORT | OwnedTypes |
| AsyncUses.cs | +141/-0 | Judges owned/lease uses across await points. | 12 | BODY | NO | LocalOwnership, ThisTiers |
| BodyWalker.cs | +3/-1 | Walker rows for Replace, Swap, LeaseSplit nodes. | 8 | SHAPE | PORT | ReplaceExpression, SwapExpression, LeaseSplit |
| CallArguments.cs | +105/-0 | Maps call arguments to parameters; WithContext (context reads) stays behind. | - | EMIT | PORT-WITHOUT | ContextReads (WithContext only); used by OwnedProvenance, CloneDemand |
| CallOperands.cs | +48/-0 | Operand ownership per call. | - | BODY | NO | LocalOwnership |
| Cells.cs | +45/-0 | Decides which values the backend must keep in cells; HoldsThis needs a level on this. | - | EMIT | PORT-WITHOUT | ThisTiers (HoldsThis); used by CellEmitter, PendingTasks |
| CloneCalls.cs | +48/-0 | IsSlot, IsTrusted, YieldsOwned, IsClone on a Clone() call target. | 6 | TYPE | PORT | ThisTiers.ReceiverOf (relocate) |
| ClrBoundary.cs | +230/-0 | Obligation(type), ResultRefused, OwnsResult, CallbackFault port; Obligations, ReceiverRefused, FormatRefused are use-site and stay. | 19 | TYPE | PORT-WITHOUT | tiers.Required, ForeignMembers |
| ConformanceAnswers.cs | +1/-1 | Interner made nullable. | - | SHAPE | PORT | - |
| Consumers.cs | +27/-0 | Who consumes a moved value. | - | BODY | NO | LocalOwnership |
| ContextCalls.Sites.cs | +79/-23 | Sites gain Closure/Anchor, exchanges as writes, initializers walked in constructors, ContextHeld Owner/Scope. Mostly for ContextReads; initializer walking is a policy change. | 20 | MIXED | UNSURE | Exchanges, ContextReads |
| ContextCalls.cs | +49/-7 | Dispatch, DeclarationOf, PropertyAnswers for context calls. Mostly for ContextReads. | 20 | MIXED | UNSURE | ContextReads |
| ContextReads.Lending.cs | +216/-0 | Context reads lent per call; replaced by the signature pass. | 20.3 | BODY | NO | LocalOwnership |
| ContextReads.Solve.cs | +111/-0 | Fixpoint of context reads over callees. | 20.3 | BODY | NO | - |
| ContextReads.cs | +243/-0 | Context-read summary per member; readers ContextAnalyzer 20.7, EscapeAnalyzer, Producers, backend PendingTasks. | 20.3 | BODY | NO | FlowGraphs.Shared.Reads |
| DeclarationSites.cs | +222/-0 | Lists declaration sites that need or refuse a Tier. | 1, 3, 4 | DECL | PORT | model declarations |
| DeclarationTiers.cs | +294/-0 | Judge, GivesOwned, OrdinaryBase, Declarable, DeclarableAlone, UndeclarableBase, Bases, OrdinaryBaseRemedy, Declaration, AlsoNeeded, Constraint, Capitalised, DeclaredName. | 1, 3, 4, 5 | DECL | PORT | OwnedTypes, OwnedDeclarations, ConstraintBound |
| Deconstructions.cs | +102/-7 | IsSplit, Elements, Spreads are shape; Splits uses LocalOwnership.Taken and stays. | 8.3 | MIXED | PORT-WITHOUT | LocalOwnership.Taken |
| Exchanges.cs | +42/-0 | Stores, Written, TakeOf, Unconverted over exchange nodes. | 8 | SHAPE | PORT | SwapExpression, ReplaceExpression; used by BodyEmitter.EndedValues, HandBuiltModel, ~12 rules |
| Flow/ConstructorStores.cs | +119/-0 | Stores a constructor makes to fields, in order. | 21.1 | EMIT | PORT | - |
| Flow/EndedValues.cs | +378/-0 | Where a value's life ends, for drop insertion. | - | EMIT | PORT | Exchanges |
| Flow/FlowGraphBuilder.cs | +90/-20 | Enter/Leave steps for pattern scopes, Replace evaluation order, operator-call target. | - | SHAPE | PORT | PatternBindings (structure), FlowStep.Enter |
| Flow/FlowGraphs.cs | +149/-2 | Keep Model, Clones, MemberOf and the pending-clone root registry; drop Reads, HandOuts, Kept, Refused, Forget. | - | MIXED | PORT-WITHOUT | ContextReads, HandOuts |
| Flow/FlowStep.cs | +3/-1 | Adds the Enter step kind. | - | SHAPE | PORT | - |
| Flow/HandedThroughout.cs | +60/-0 | Values handed through a whole scope. | - | EMIT | PORT | - |
| Flow/InferenceUses.cs | +316/-46 | Uses for local Tier inference. | - | BODY | NO | LocalOwnership |
| Flow/LaterUses.cs | +179/-0 | Later-use queries for move legality. | - | BODY | NO | - |
| Flow/LendingSlots.cs | +140/-0 | Slots a lend must occupy in emitted code. | - | EMIT | PORT | - |
| Flow/LentValues.cs | +280/-22 | Lent-value lifetimes for emission; depends on LocalOwnership and ThisTiers answers. | - | EMIT | UNSURE | LocalOwnership, ThisTiers |
| Flow/LifetimeOwners.cs | +182/-60 | Which scope owns a lifetime for drops; depends on body answers. | - | EMIT | UNSURE | LocalOwnership |
| Flow/LifetimePlan.cs | +68/-6 | Carries Ownership=LocalOwnership.For(root); needs the check's per-local answer instead. | - | EMIT | PORT-WITHOUT | LocalOwnership.For |
| Flow/LocalLifetimes.cs | +321/-48 | Local lifetimes, ConsumesReceiver; depends on body answers. | - | EMIT | UNSURE | LocalOwnership, ThisTiers |
| Flow/StructLeases.cs | +126/-0 | Struct leases the backend materialises; reads LocalOwnership. | - | EMIT | UNSURE | LocalOwnership; used by BodyEmitter.LentLocations |
| Flow/Temporaries.cs | +106/-0 | Temporaries needing drops; reads LocalOwnership. | - | EMIT | UNSURE | LocalOwnership |
| Flow/ThisPlaces.cs | +58/-0 | Places rooted at this for tier inference. | - | BODY | NO | ThisTiers |
| FrameScopes.cs | +1/-0 | Replace opens a frame scope. | - | SHAPE | PORT | ReplaceExpression |
| FreshLeaves.cs | +36/-0 | Fresh leaves for LendingConvention; reads LocalOwnership. | - | EMIT | UNSURE | LocalOwnership; used by binder LendingConvention |
| FreshReturns.cs | +250/-0 | Whether a member returns fresh; summarises callees and reads LocalOwnership and Origins, which breaks "never read another member's body". | 6.2 | DECL | UNSURE | LocalOwnership, Origins |
| HandOuts.cs | +376/-0 | Hand-out sites and judgments. | - | BODY | NO | OwnershipFlow |
| HeldCellLends.cs | +91/-0 | Lends from held cells. | - | BODY | NO | LocalOwnership |
| LeaseViews.cs | +106/-0 | Lease view legality. | - | BODY | NO | ThisTiers |
| LeaseWrites.cs | +141/-0 | Writes through leases. | - | BODY | NO | LocalOwnership |
| LentLocationDecision.AsyncRegions.cs | +89/-0 | Backend stand-in for lent locations across await. | - | EMIT | UNSURE | levels on this |
| LentLocationDecision.cs | +281/-0 | Backend shortfall decision; Receiver and CelledValue need levels. | - | EMIT | UNSURE | ThisTiers |
| LiftOperands.cs | +172/-0 | Lifted operands for LiftEmitter; needs this levels. | - | EMIT | UNSURE | ThisTiers; used by LiftEmitter |
| LocalDemands.cs | +442/-0 | Local Tier demands. | - | BODY | NO | LocalOwnership |
| LocalOwnership.FieldLeases.cs | +143/-0 | Local Tier inference partial. | - | BODY | NO | - |
| LocalOwnership.Patterns.cs | +55/-0 | Local Tier inference partial. | - | BODY | NO | - |
| LocalOwnership.Refused.cs | +35/-0 | Local Tier inference partial. | - | BODY | NO | - |
| LocalOwnership.StructLeases.cs | +72/-0 | Local Tier inference partial. | - | BODY | NO | - |
| LocalOwnership.cs | +502/-172 | Local Tier inference and IsElided/Taken. Deleted with v3; IsCandidate and IsClauseLease are declaration-level and must be relocated. | - | BODY | NO | binder OwnedProvenance, TupleSplits; backend BodyEmitter |
| Origins.Survey.cs | +140/-6 | Purity origin survey: SpreadEscapes, operator MarkHanded, ErrorExpression no longer Own port; IsElided, Retains stay. | purity | MIXED | PORT-WITHOUT | LocalOwnership.IsElided |
| Origins.cs | +52/-27 | Purity origins; IsClauseLease, IsElided, Retains stay behind. | purity | MIXED | PORT-WITHOUT | LocalOwnership |
| OwnedSlots.cs | +62/-0 | IsOwned(field, holder[, clones]), IsOwned(target), IsOwnedValue. | 6, 9 | TYPE | PORT | FlowGraphs.Shared.Clones; used by OwnedProvenance, CellEmitter, DropInsertion |
| OwnedTargets.cs | +89/-0 | Owned destinations in a body. | - | BODY | NO | - |
| OwnedTypes.cs | +183/-0 | IsOwnedType, IsCopyable, IsOwnedValue, ConstrainedOwned, ClassBound, Unwrapped, DisciplineOf, UndroppedTuple, Holdable, IsPlaceholder. | 1, 5 | TYPE | PORT | PurityJudge.Drops, UnionMembers, OwnedDeclarations |
| OwningSlots.cs | +44/-0 | Owning slots in a body. | - | BODY | NO | - |
| OwningUses.cs | +137/-0 | Owning uses in a body. | - | BODY | NO | - |
| PatternBindings.cs | +365/-0 | Sites, Entries, ScopeEnd, EnterAt, Homes, Guarded are structure; Role, MoveSource, Cap, Takes, OwnedByRole, HandsOff are judgments. | - | MIXED | PORT-WITHOUT | used by FlowGraphBuilder, PatternOwners, LifetimeLowering, PendingTasks |
| PatternHandOffs.cs | +90/-0 | Pattern hand-off judgments. | - | BODY | NO | - |
| PendingLoans.cs | +177/-0 | Pending loans for task emission; depends on body rules. | - | EMIT | NO | LocalOwnership; used by PendingTasks |
| Producers.cs | +32/-0 | Producers of context values; built on ContextReads. | 20 | EMIT | UNSURE | ContextReads |
| ProgramAnalysisRunner.cs | +21/-0 | Registers 17 analyzers and counts exchange writes in assignedBy; register only ported analyzers. | - | SHAPE | PORT-WITHOUT | every new analyzer |
| PurityInference.cs | +42/-0 | Promises for derived Clone and synthesized Drop. | purity | SHAPE | PORT | CloneDerivation, SynthesizedDrop |
| PurityJudge.Calls.cs | +28/-13 | Purity of calls; removes TierAnalyzer.RefusesReceiver/RefusesLend. | purity | MIXED | UNSURE | TierAnalyzer |
| PurityJudge.Exits.cs | +172/-21 | Drops at exits for unions, exchanges, synthesized drops; leans on emitter support. | purity | EMIT | UNSURE | EndedValues, LocalLifetimes |
| PurityJudge.cs | +17/-17 | Drops(type) used by OwnedTypes. | purity | MIXED | UNSURE | - |
| ReadonlyInference.cs | +9/-9 | IsElided and StructReceivers.Changed(tiers) stay; the rest ports. | - | MIXED | PORT-WITHOUT | LocalOwnership, StructReceivers |
| ReadonlyStorage.cs | +123/-0 | Readonly/position refactor with lease hooks. | - | OTHER | PORT | - |
| ReceiverSites.cs | +165/-0 | Receiver sites for this-tier inference. | - | BODY | NO | ThisTiers |
| RefAliases.cs | +4/-2 | Deleted with v3. | - | BODY | NO | - |
| RefLoans.cs | +84/-0 | Ref loan tracking. | - | BODY | NO | - |
| Refinements/BodyHolders.cs | +1/-0 | Exchanges count as writes. | - | SHAPE | PORT | Exchanges |
| Refinements/FieldEffects.cs | +8/-0 | Exchanges count as writes. | - | SHAPE | PORT | Exchanges |
| Refinements/ReturnedStorage.cs | +1/-0 | Exchanges count as writes. | - | SHAPE | PORT | Exchanges |
| Refinements/UnseenWrites.cs | +1/-0 | Exchanges count as writes. | - | SHAPE | PORT | Exchanges |
| RefusedLeaves.cs | +31/-0 | Refused leaves. | - | BODY | NO | - |
| Rules/AccessorAnalyzer.cs | +19/-1 | Skips exchange operands that ExchangeAnalyzer reports: one rule quiet for another. | - | MIXED | UNSURE | ExchangeAnalyzer |
| Rules/Assignability.cs | +5/-0 | Identical(type, type). | 8 | SHAPE | PORT | - |
| Rules/AssignabilityAnalyzer.cs | +27/-230 | Pairs moved to ValueTargets; TakeDeclarationTypeDiffers, SwapTypesDiffer port; skip of lent args stays. | 8 | SHAPE | PORT-WITHOUT | ValueTargets |
| Rules/AsyncResultAnalyzer.cs | +44/-0 | Reports AsyncOwnedResult. | 12.1 | DECL | PORT | AsyncResults |
| Rules/ClosedContainment.cs | +3/-3 | DisciplineOf; ErrorType guard removed (policy). | 5 | DECL | PORT | OwnedTypes |
| Rules/ClrBoundaryAnalyzer.cs | +288/-0 | Callback checks port; obligations, receivers, formatting go to the check. | 19 | DECL | PORT-WITHOUT | TierAnalyzer.PassedByBareRef, HandOuts.Spelled |
| Rules/CloneFreshnessAnalyzer.cs | +37/-0 | Reports a Clone() that is not fresh. | 6.2 | DECL | UNSURE | FreshReturns |
| Rules/ConformanceAnalyzer.cs | +20/-16 | SlotReturnNotOwned, SynthesizedDrop as filler port; CloneSlotConsumesReceiver waits for levels. | 6 | DECL | PORT-WITHOUT | SlotSignatures, tiers.Required |
| Rules/ConstraintAnalyzer.cs | +39/-52 | Owned/Linear/Affine constraint keywords judged by OwnedTypes; Satisfies. | 5.1 | DECL | PORT | OwnedTypes |
| Rules/ConstraintEntailment.cs | +7/-10 | Entailment over discipline constraints. | 5 | DECL | PORT | OwnedTypes |
| Rules/ContextAnalyzer.cs | +72/-2 | Exchange on a context-bound local ports; JudgeNativeFills needs the context reads the signature pass gives. | 20.7 | MIXED | PORT-WITHOUT | FlowGraphs.Shared.Reads |
| Rules/DeclarationPlacementAnalyzer.cs | +57/-0 | SlotBorrowWrittenRefFirst, ReadonlySlotBorrow, RefWithOwned. | 14 | DECL | PORT | RefPrecedesOwnership |
| Rules/DeclarationTierAnalyzer.cs | +191/-0 | Reports declaration-Tier errors. | 1, 3, 4 | DECL | PORT | DeclarationTiers, DeclarationSites |
| Rules/DefaultabilityAnalyzer.cs | +26/-1 | TakeSourceNotDefaultable. | 8 | SHAPE | PORT | ReplaceExpression |
| Rules/DefiniteAssignmentAnalyzer.cs | +96/-0 | Exchange writes and slot-borrowed fields port; JudgeConstruction reads a callee's ThisTiers.FieldUses and stays. | 21.1 | MIXED | PORT-WITHOUT | ThisTiers.FieldUses |
| Rules/DisciplineAnalyzer.cs | +61/-49 | Static field of owned value, BaseDropObligation, linear holds relevant, InstanceStorage. | 1.10, 5 | DECL | PORT | OwnedTypes |
| Rules/EscapeAnalyzer.Frames.cs | +13/-0 | Frame helpers. | - | SHAPE | PORT | - |
| Rules/EscapeAnalyzer.cs | +98/-18 | Owned/lease captures, task bodies, context capture; the check covers these. | 2.5, 20.6 | BODY | NO | ContextReads, LocalOwnership |
| Rules/ExchangeAnalyzer.cs | +250/-0 | Exchange judgments; its 8.2 operand-shape report is worth keeping. | 8.2 | BODY | NO | LocalOwnership |
| Rules/ExchangeDecision.cs | +223/-0 | NotAnOperand, SameLocation, Holds port; HolderStored, Stale stay. | 8.2 | MIXED | PORT-WITHOUT | - |
| Rules/FactFlow.LoopChanges.cs | +10/-1 | Exchanges as writes, ByLocation. | - | SHAPE | PORT | Exchanges |
| Rules/FactFlow.cs | +27/-3 | Exchanges as writes. | - | SHAPE | PORT | Exchanges |
| Rules/HandOutAnalyzer.cs | +21/-0 | Reports hand-outs. | - | BODY | NO | HandOuts |
| Rules/LeaseWriteAnalyzer.cs | +50/-0 | Reports lease writes. | - | BODY | NO | LeaseWrites |
| Rules/LocationLimitAnalyzer.cs | +107/-0 | Backend stand-in refusal. | - | EMIT | UNSURE | OwnershipFlow.Spelled |
| Rules/OwnedCompositeAnalyzer.cs | +85/-0 | OwnedCompositeMember. | 1 | DECL | PORT | OwnedFieldTypes |
| Rules/OwnedDestinations.cs | +233/-68 | Deleted with v3. | 2 | BODY | NO | - |
| Rules/OwnedFieldTypeAnalyzer.cs | +36/-4 | OwnedValueInOrdinaryType plus remedy. | 1.6 | DECL | PORT | OwnedFieldTypes |
| Rules/OwnedFieldTypes.cs | +62/-53 | Of, WhyRefused, OrdinaryHolds, CompositeRefusal. | 1 | TYPE | PORT | OwnedTypes |
| Rules/OwnedTypeArgumentAnalyzer.cs | +196/-0 | OwnedValueTypeArgument, TypeArgumentNotHoldable, OwnedValueElement. | 1, 5 | DECL | PORT | OwnedTypeArguments, ClosingSite |
| Rules/OwnedTypeArguments.cs | +347/-0 | Slot, Element, Expansion, RefusesWithin, HoldsOnlyHoldable, Elements, Parts, IsArray. | 1, 5 | TYPE | PORT | OwnedTypes, CompositeApplication.ThroughAlias |
| Rules/OwnershipAnalyzer.cs | +122/-36 | Deleted with v3; statics Unwrapped, Resolved, Selected, Parents, Tracked, Substructural, ReturnsOwned must be relocated. | - | BODY | NO | - |
| Rules/OwnershipFlow.Actions.cs | +347/-0 | Ownership flow partial. | - | BODY | NO | - |
| Rules/OwnershipFlow.Calls.cs | +82/-9 | Deleted with v3. | - | BODY | NO | - |
| Rules/OwnershipFlow.Context.cs | +33/-0 | Ownership flow partial. | - | BODY | NO | - |
| Rules/OwnershipFlow.Escapes.cs | +26/-91 | Deleted with v3. | - | BODY | NO | - |
| Rules/OwnershipFlow.Holders.cs | +150/-0 | Ownership flow partial. | - | BODY | NO | - |
| Rules/OwnershipFlow.Judge.cs | +287/-346 | Deleted with v3. | - | BODY | NO | - |
| Rules/OwnershipFlow.Loans.cs | +30/-8 | Deleted with v3. | - | BODY | NO | - |
| Rules/OwnershipFlow.Locals.cs | +274/-0 | Ownership flow partial. | - | BODY | NO | - |
| Rules/OwnershipFlow.Patterns.cs | +284/-0 | Ownership flow partial. | - | BODY | NO | - |
| Rules/OwnershipFlow.Pins.cs | +310/-0 | Ownership flow partial. | - | BODY | NO | - |
| Rules/OwnershipFlow.RefLoans.cs | +130/-0 | Ownership flow partial. | - | BODY | NO | - |
| Rules/OwnershipFlow.Slots.cs | +192/-0 | Ownership flow partial. | - | BODY | NO | - |
| Rules/OwnershipFlow.Stores.cs | +0/-159 | Deleted on the old branch already. | - | BODY | NO | - |
| Rules/OwnershipFlow.Tasks.cs | +280/-0 | Ownership flow partial. | - | BODY | NO | - |
| Rules/OwnershipFlow.Tuples.cs | +134/-0 | Ownership flow partial. | - | BODY | NO | - |
| Rules/OwnershipFlow.Values.cs | +65/-33 | Deleted with v3. | - | BODY | NO | - |
| Rules/OwnershipFlow.cs | +272/-251 | Deleted with v3; Spelled is used by LocationLimitAnalyzer. | - | BODY | NO | - |
| Rules/PatternOwnershipAnalyzer.cs | +143/-0 | Pattern move/lease judgments. | - | BODY | NO | - |
| Rules/Place.cs | +76/-11 | Place model of the old flow; HEAD has its own Ownership/Place. | - | BODY | NO | - |
| Rules/PositionAnalyzer.cs | +75/-14 | Exchange operands, extension receiver readonly, by-location lends port; .NET in-param moved arg reads IsElided and stays. | - | MIXED | PORT-WITHOUT | LocalOwnership.IsElided, ReadonlyStorage |
| Rules/PositionDecision.cs | +16/-0 | Position decisions for exchange operands. | - | SHAPE | PORT | - |
| Rules/PurityAnalyzer.cs | +3/-2 | Small plumbing. | purity | SHAPE | PORT | - |
| Rules/ReadonlyAnalyzer.Frame.cs | +5/-22 | Exchanges port; IsElided stays. | - | MIXED | PORT-WITHOUT | LocalOwnership.IsElided |
| Rules/ReadonlyAnalyzer.cs | +32/-44 | Exchanges, take, field-escape moved port; IsElided stays. | - | MIXED | PORT-WITHOUT | LocalOwnership.IsElided |
| Rules/RefStructPositionAnalyzer.cs | +1/-1 | Skips Function composites. | - | SHAPE | PORT | - |
| Rules/RefinementAnalyzer.Sites.cs | +1/-0 | Exchanges as writes. | - | SHAPE | PORT | Exchanges |
| Rules/RefinementAnalyzer.cs | +9/-0 | Exchanges as writes. | - | SHAPE | PORT | Exchanges |
| Rules/RefinementFindings.cs | +7/-0 | Snapshot handles exchanges. | - | SHAPE | PORT | Exchanges |
| Rules/ResultErrorFlow.cs | +22/-0 | Exchanges as writes. | - | SHAPE | PORT | Exchanges |
| Rules/RootTier.cs | +87/-0 | Root Tier of a place. | - | BODY | NO | - |
| Rules/SlotBorrowAnalyzer.cs | +314/-0 | Slot-borrow judgments; written-ref and type-identical checks are shape and worth keeping. | 14 | BODY | NO | LocalOwnership |
| Rules/SlotMoveAnalyzer.cs | +54/-0 | Reports slot moves. | - | BODY | NO | SlotMoves |
| Rules/StaleTargetAnalyzer.cs | +282/-0 | Stale-target refusals. | - | BODY | NO | - |
| Rules/StorageDefaults.cs | +5/-0 | Fills handle exchanges. | - | SHAPE | PORT | Exchanges |
| Rules/TierAnalyzer.cs | +244/-111 | Deleted with v3; PassedByBareRef, BareRefRemedy must be relocated. | - | BODY | NO | - |
| Rules/TierInferenceAnalyzer.cs | +147/-0 | Reports inferred Tier problems. | - | BODY | NO | LocalOwnership |
| Rules/TupleDisciplineAnalyzer.cs | +94/-0 | TupleDisciplineGap stand-in. | 5 | DECL | PORT | OwnershipAnalyzer.Parents (relocate) |
| Rules/WithScopes.cs | +16/-12 | Only the ownership flow reads it. | - | BODY | NO | - |
| SlotBorrowArguments.cs | +101/-0 | Arguments that borrow a slot. | 14 | EMIT | PORT | - |
| SlotFillers.cs | +118/-0 | Of, CanBe, IsSlot, Answers port; ChangesInPlace waits for levels. | 6 | TYPE | PORT-WITHOUT | tiers.Required |
| SlotMoves.cs | +214/-0 | Slot move judgments. | - | BODY | NO | - |
| SlotRoot.cs | +149/-0 | Slot root of a place. | - | BODY | NO | - |
| SlotSignatures.cs | +10/-9 | OwesOwnedReturn; ErrorType filter removed (policy). | 6 | DECL | PORT | - |
| StorageLocations.cs | +1/-1 | HoldsElements made public. | - | SHAPE | PORT | - |
| StructReceivers.cs | +100/-0 | Struct receivers changed in place; needs tiers.Required. | - | EMIT | UNSURE | ThisTiers; used by CarrierCalls, ExtensionBlockEmitter, TaskReleases |
| SwitchTests.cs | +51/-0 | Switch tests for pattern moves. | - | BODY | NO | - |
| TaskHomes.cs | +166/-0 | Where a task lives in emitted code. | - | EMIT | PORT | - |
| TaskSources.cs | +33/-0 | Fresh, Consumed task sources. | 12 | TYPE | PORT | ClrBoundary.OwnsResult, OwnershipAnalyzer statics; used by OwnedProvenance, Origins |
| ThisEscapes.cs | +168/-47 | Purity freshness ports; Retains reads a constructor body, LeaksReceiver, ReachesThis stay or need review. | 1.3, purity | MIXED | PORT-WITHOUT | ThisTiers |
| ThisReach.cs | +47/-0 | Whether a local function reaches this. | - | EMIT | PORT | used by LocalFunctionEmitter |
| ThisTiers.Accessors.cs | +199/-0 | This-tier inference partial. | - | BODY | NO | - |
| ThisTiers.FieldLeases.cs | +163/-0 | This-tier inference partial. | - | BODY | NO | - |
| ThisTiers.Requirements.cs | +192/-0 | This-tier inference partial. | - | BODY | NO | - |
| ThisTiers.Views.cs | +68/-0 | This-tier inference partial. | - | BODY | NO | - |
| ThisTiers.cs | +521/-85 | Deleted with v3; statics IsValue, IsValueHolder, ReceiverOf, ValueReceiver, ExtensionReceiver, DropsReceiver, Through, IsSelection, Display, OwnedSlot, UncopiedStruct must be relocated. | - | BODY | NO | binder, backend |
| ValueTargets.cs | +439/-0 | Value targets extracted from AssignabilityAnalyzer; Conversions read only by HandOuts. | 8 | OTHER | PORT | - |
| WrittenTiers.cs | +117/-0 | Tier the author wrote on a declaration. | 3 | DECL | PORT | LocalVariable.WrittenOwnership |

### Main files the old branch modified: why, and whether needed without the old body rules

- BodyWalker, FrameScopes, Flow/FlowStep, Flow/FlowGraphBuilder: rows and steps for the exchange nodes (`Replace`, `Swap`, `LeaseSplit`) and for pattern scopes. The new check walks the same flow graph, so these are needed.
- Refinements/*, Rules/FactFlow*, Rules/RefinementAnalyzer*, Rules/RefinementFindings, Rules/ResultErrorFlow, Rules/StorageDefaults, Rules/DefaultabilityAnalyzer: they count exchanges as writes. They are needed as soon as the exchange nodes exist, or refinements become unsound over `:=:`.
- Rules/AssignabilityAnalyzer, Rules/Assignability: these move the pairs to ValueTargets and add the `TakeDeclarationTypeDiffers` and `SwapTypesDiffer` checks. Needed. The skip of lent arguments is a body-rule hand-off and stays behind.
- Rules/ConstraintAnalyzer, Rules/ConstraintEntailment, Rules/ClosedContainment, Rules/DisciplineAnalyzer, Rules/OwnedFieldTypeAnalyzer, Rules/OwnedFieldTypes, SlotSignatures, Rules/ConformanceAnalyzer: these are declaration judgments over owned types and disciplines. Needed. The ErrorType guards these files remove come from commit 4e54825c5, a separate cascade policy that the port should decide on its own.
- Rules/DeclarationPlacementAnalyzer: three placement refusals (Req 14). Needed.
- Rules/ContextAnalyzer: the refusal of an exchange on a context-bound local is needed. JudgeNativeFills (Req 20.7) is needed, but it reads `FlowGraphs.Shared.Reads` and must be fed from the new signature pass.
- Rules/DefiniteAssignmentAnalyzer: exchange writes and slot-borrowed fields are needed. JudgeConstruction reads a callee's `ThisTiers.FieldUses`, which reads another member's body. It does not port; Req 21.1 and 21.10 move to the check.
- Rules/PositionAnalyzer, PositionDecision, Rules/ReadonlyAnalyzer(.Frame), ReadonlyInference: the exchange and readonly-storage hunks are needed. The hunks that call `LocalOwnership.IsElided` are not.
- Rules/AccessorAnalyzer: it skips exchange operands so that ExchangeAnalyzer reports them. That is one rule staying quiet for another, which memory forbids. UNSURE; the likely answer is to leave this out.
- Rules/EscapeAnalyzer: the capture, task, context and `this` hunks are body rules covered by the check (2.5, 20.6). Not needed. EscapeAnalyzer.Frames is a helper and ports.
- Origins, Origins.Survey, PurityInference, PurityJudge*: these are purity changes for exchanges, unions, derived Clone and synthesized Drop, plus soundness fixes (SpreadEscapes, operator MarkHanded, ErrorExpression no longer Own). The soundness fixes are needed. `IsElided`, `Retains` and `IsClauseLease` are not. PurityJudge.Exits leans on emitter support.
- ThisEscapes: the purity freshness part is needed. `Retains` (Req 1.3) reads the constructor body and `LeaksReceiver`/`ReachesThis` serve the body rules; review them before porting.
- ContextCalls, ContextCalls.Sites: mostly for ContextReads. The new signature pass needs context-read sites (Req 20.3), so some of this may be needed. Walking instance initializers inside constructors is a behaviour change. UNSURE.
- Deconstructions: IsSplit, Elements and Spreads are needed. Splits (`LocalOwnership.Taken`) is not.
- Flow/FlowGraphs: Model, Clones, MemberOf and the pending-clone root registry are needed. Reads, HandOuts, Kept, Refused and Forget are not.
- Flow/LentValues, LifetimeOwners, LifetimePlan, LocalLifetimes: emitter support that reads `LocalOwnership.For` and ThisTiers. They are needed by the backend, but only after the check publishes per-local Tiers and levels.
- ProgramAnalysisRunner: registers 17 analyzers. Register only the ported ones.
- StorageLocations (HoldsElements public), ConformanceAnswers (interner nullable), Rules/RefStructPositionAnalyzer, Rules/PurityAnalyzer: small plumbing changes. Needed.
- Rules/WithScopes, Rules/Place: only the old flow reads them. Not needed.

### Changes to files that v3 deletes

| File | +/- | Change on the old branch | What must survive |
|---|---|---|---|
| LocalOwnership.cs (+4 new partials) | +502/-172 | Local Tier inference, elided clones, Taken. | `IsCandidate`, `IsClauseLease` (declaration-level, read by binder OwnedProvenance and TupleSplits). The check must supply `IsElided`/`Taken` (read by BodyEmitter:846, Origins, Readonly*, PositionAnalyzer). |
| ThisTiers.cs (+4 new partials) | +521/-85 | Level of `this` inferred from bodies. | Statics `IsValue`, `IsValueHolder`, `ReceiverOf`, `ValueReceiver`, `ExtensionReceiver`, `DropsReceiver`, `Through`, `IsSelection`, `Display`, `OwnedSlot`, `UncopiedStruct`. `tiers.Required` comes from the signature pass. |
| Rules/OwnershipAnalyzer.cs | +122/-36 | Old judge entry point. | Statics `Unwrapped`, `Resolved`, `Selected`, `Parents`, `Tracked`, `Substructural`, `ReturnsOwned`. |
| Rules/TierAnalyzer.cs | +244/-111 | Tier refusals. | `PassedByBareRef`, `BareRefRemedy` (ClrBoundaryAnalyzer). `RefusesReceiver`/`RefusesLend` already removed from PurityJudge. |
| Rules/OwnedDestinations.cs | +233/-68 | Req 2 destinations. | Nothing; Req 2 moves to the check. |
| RefAliases.cs | +4/-2 | Small. | Nothing. |
| Rules/OwnershipFlow.cs and .Calls/.Escapes/.Judge/.Loans/.Values (modified), .Stores (deleted), 10 added partials | +272/-251 and more | The old flow. | `OwnershipFlow.Spelled` and `HandOuts.Spelled` (LocationLimitAnalyzer, ClrBoundaryAnalyzer): move them to a display helper. |

## 2. Lists

### 2a. TYPE-JUDGMENT and DECLARATION-RULE files

| File | Public members | Depends on (outside body rules) | Callers |
|---|---|---|---|
| OwnedTypes | IsOwnedType, IsCopyable, IsOwnedValue, ConstrainedOwned, ClassBound, Unwrapped, DisciplineOf, UndroppedTuple, Holdable, IsPlaceholder | PurityJudge.Drops, UnionMembers.Strictest, OwnedDeclarations, ConcreteType.SynthesizedDrop | binder LiteralBinder, OwnedProvenance, StatementBinder, TupleSplits, OwnedStructCopies, ForeignMembers; backend BodyEmitter.Clones, DropInsertion; rules Constraint*, Discipline*, ClosedContainment, OwnedFieldTypes, AsyncResults |
| OwnedSlots | IsOwned(field, holder[, clones]), IsOwned(target), IsOwnedValue, Clones | FlowGraphs.Shared.Clones, CloneExpression.IsPending | binder OwnedProvenance; backend CellEmitter, DropInsertion |
| CloneCalls | IsSlot, IsTrusted, YieldsOwned, IsClone | ThisTiers.ReceiverOf (relocate) | ConformanceAnalyzer, binder clone binding |
| Rules/OwnedFieldTypes | Of, WhyRefused, OrdinaryHolds, CompositeRefusal | OwnedTypes | OwnedFieldTypeAnalyzer, OwnedCompositeAnalyzer |
| Rules/OwnedTypeArguments | Slot, Element, Expansion, RefusesWithin, HoldsOnlyHoldable, Elements, Parts, IsArray | CompositeApplication.ThroughAlias, ClosingSite | OwnedTypeArgumentAnalyzer |
| SlotFillers | Of, CanBe, IsSlot, Answers (ChangesInPlace waits) | CloneDerivation.Concretes, SynthesizedDrop; tiers.Required for ChangesInPlace | ConformanceAnalyzer |
| TaskSources | Fresh, Consumed | ClrBoundary.OwnsResult, OwnershipAnalyzer statics, ForeignMembers.ReturnsFreshTask | binder OwnedProvenance, Origins |
| ClrBoundary (part) | Obligation(type), ResultRefused, OwnsResult, CallbackFault | ForeignMembers (SuppliesContract, Taken) | ClrBoundaryAnalyzer, TaskSources |
| WrittenTiers | Tier written on a declaration | LocalVariable.WrittenOwnership | DeclarationTiers |
| DeclarationSites, DeclarationTiers | see table | OwnedDeclarations, ConstraintBound, ImplementsList | DeclarationTierAnalyzer, OwnedDeclarationAdvice |
| Rules/DeclarationTierAnalyzer | Analyze | DeclarationTiers | runner |
| AsyncResults + Rules/AsyncResultAnalyzer | result-type refusal (12.1) | LambdaExpression.ResultInferred | runner |
| Rules/OwnedTypeArgumentAnalyzer | Analyze | ClosingSite, diagnostics OwnedValueTypeArgument, TypeArgumentNotHoldable, OwnedValueElement | runner |
| Rules/OwnedCompositeAnalyzer | Analyze | OwnedCompositeMember | runner |
| Rules/TupleDisciplineAnalyzer | Analyze (stand-in) | OwnershipAnalyzer.Parents | runner |
| Rules/DisciplineAnalyzer, ClosedContainment, ConstraintAnalyzer, ConstraintEntailment, OwnedFieldTypeAnalyzer, DeclarationPlacementAnalyzer, SlotSignatures, ConformanceAnalyzer | modified rules | RefPrecedesOwnership, BaseDropObligation, OwnedValueInOrdinaryType, SlotBorrowWrittenRefFirst, ReadonlySlotBorrow, RefWithOwned, CloneSlotConsumesReceiver | runner |
| FreshReturns + Rules/CloneFreshnessAnalyzer | Req 6.2 (UNSURE) | LocalOwnership, Origins; summarises callees | runner |
| Rules/ClrBoundaryAnalyzer (part) | callback checks (19) | TierAnalyzer.PassedByBareRef, HandOuts.Spelled | runner |

Model and binder symbols these need that are absent at HEAD: OwnedDeclarations, UnionMembers (Strictest), CloneDerivation.Concretes, ConstraintClosureRegistry.ClosingSite, ConstraintBound, ImplementsList, LambdaExpression.ResultInferred, CompositeApplication.ThroughAlias, LocalVariable.WrittenOwnership, TuplePattern.MovesScrutinee, ForeignMembers (ReturnsFreshTask, SuppliesContract, Taken), ConcreteType.SynthesizedDrop, DropSynthesis, RefPrecedesOwnership, Constructor.ChainWrittenRef, Replace/SwapExpression (IsTake), LeaseSplit, CloneExpression IsPending/PendingInto, IsClauseBound; and the descriptors LeaseField, NoTierPosition, ParameterNeedsTier, RefReturnOfOwnedValue, ResultNotOwned, TierOnOrdinaryType, OrdinaryBaseOfOwnedType, OwnedValueTypeArgument, TypeArgumentNotHoldable, OwnedValueElement, OwnedCompositeMember, TupleDisciplineGap, AsyncOwnedResult, BaseDropObligation, OwnedValueInOrdinaryType, ReadonlySlotBorrow, RefWithOwned, SlotBorrowWrittenRefFirst, CloneSlotConsumesReceiver, MIST0573. All are computed from written syntax or resolved types except IsPending/PendingInto, whose decision on the old branch is `LocalOwnership.IsElided`, a body judgment.

### 2b. Tests

Per folder (files changed or added): ProgramAnalysis 235, Backend 53, Helpers 35, Semantics 22, Construction 5, Parsing 4, Integration 2, Generators 2, Lexing 1, Common/Diagnostics 1. Tier traits on changed files: T1 106, T2 205, T3 17, T4 7, T5 1. 296 use HandBuiltModel.

ProgramAnalysis test classes (234, per class referenced; list in `c-pa-test-class.txt`):

| Class | Count | Verdict |
|---|---|---|
| T (type judgment) | 9 | PORT |
| D (declaration rule) | 24 | PORT (FreshCloneTests UNSURE with FreshReturns) |
| P (shape, exchange plumbing, purity, readonly, origins) | 42 | PORT; drop the hunks that assert elided clones |
| E (emitter support) | 33 | PORT with their files; about half wait for the check's per-local answers |
| B (body rule) | 126 | NO; re-derive the cases as Tier 1/2 tests of the new walk and uses table |

Tests that port now: OwnedTypeJudgmentTests, OwnedJudgmentAgreementTests, OwnedSlotDecisionTests, CloneCallDecisionTests, WrittenTierTests, UnionDisciplineDecisionTests, OwnedCompositeDecisionTests, OwnedTypeArgumentDecisionTests, ClrBoundaryDecisionTests (part), DeclarationTier{Decision,Site,Cascade}Tests, DeclarationShapeDecisionTests, OrdinaryBaseDecisionTests, OwnedDeclarationAdviceTests, RefusalRemedyTests (mixed), OwnedFieldTypeDecisionTests, OrdinaryHoldsTests, OwnedCompositeTests, OwnedTypeArgumentSiteTests, AsyncResultDecisionTests, ContainmentMatrixDecisionTests, BaseDropObligationTests, StaticOwnedFieldTests, DeclarationPlacementTests, ConstraintRefusalTests, ConstraintEntailmentTests, SlotSignatureDecisionTests, CloneConformanceTests, SynthesizedDropConformanceTests, ClrCallbackSiteTests, ForeignMemberDecisionTests, Exchange{Decision,OverlapDecision,Fact,Flow}Tests, ExchangeRefusalTests and ExchangeAdmissionTests (mixed), SlotBorrowFactTests, FactFlowTests, PatternEntryGraphTests, ReadonlyStorageTests, ReceiverRebindingTests, LendingConventionTests, ConstructorStorageAssignmentTests, FrameEscapeSiteTests, the Purity* and Readonly* suites, OriginsClassificationTests, ReplaceOriginTests.

Backend tests whose expectations rest on body-rule answers (wait for the check): PendingCloneEmissionTests, ElidedStructCopyDemandTests, ImplicitCloneTests, LiftEmissionTests, LiftedCloneEmissionTests, PendingTaskEmissionTests (ContextReads), TaskReleaseEmissionTests, InstalledLocationEmissionTests, LentLocationBodyEmissionTests, StructReceiverEmissionTests, CellEmissionTests.

Helpers and fixtures:

| Helper | State | Users | Note |
|---|---|---|---|
| HandBuiltModel | modified +21 | 296 tests | Marks primitives and String `IsOwned = true`; adds OwnedClass/OwnedStruct; its assignment index calls `Exchanges.Written`, so it needs packet C3. |
| OwnedSlotFragments | new | 118 | Port with C1. |
| LifetimeFragments.Tasks, .Unions | new | 82 | Port with C4/C5. |
| LifetimeFragments.DisciplinedValues | modified | lifetime tests | References OwnershipFlow and ThisTiers; rewrite. |
| CloneFragments | new | 9 | C1. |
| DeclarationTierFragments | new | 7 | C2. |
| FieldLeaseFragments | new | 8 | Body rule; NO. |
| FreshCloneFragments (+.Survey) | new | 1 | With FreshReturns; UNSURE. |
| PendingTaskFragments | new | 8 | C5. |
| PurityFragments.SynthesizedDrops | new | purity tests | C3. |
| OwnershipDeclarations | modified | OwnershipFragments only | Follows OwnershipFragments. |
| OwnedFieldFragments | -115 | none left | Delete with the port. |
| CallBoundaryFragments | -118 | CLR boundary tests | With ClrBoundary. |

Bulk compile or generation: none that builds many programs. Generators/MistOwnershipGenerator is changed to declare owned types and feeds Parsing/OwnershipRoundTripPropertyTests (Tier 3, MaxTest lowered from 100 to 50). Tier 4 classes: CloneConversionEmissionTests, PendingCloneEmissionTests, ResourceTransferRuntimeBoundaryTests, ExchangeBindingTests, UninitializedGenericLocalParseTests, ClonableNewtypeConversionDecisionTests (5 methods at T4), DeclarationTierCascadeTests. Tier 5: CultureInvariantEmissionTests (calls CompilerDriver). Check each against the pyramid before porting.

## 3. Packets in dependency order

| Packet | Files | Rough size | Would not compile alone because |
|---|---|---|---|
| C0 Relocate statics | New homes for OwnershipAnalyzer, ThisTiers, LocalOwnership (IsCandidate, IsClauseLease), TierAnalyzer (PassedByBareRef, BareRefRemedy) and OwnershipFlow/HandOuts `Spelled` statics | ~300 lines | It compiles on HEAD if the statics take only HEAD types; binder files that call them come with the model packets. |
| C1 Type judgments | OwnedTypes, OwnedSlots, CloneCalls, WrittenTiers, Rules/OwnedFieldTypes, Rules/OwnedTypeArguments, SlotFillers (no ChangesInPlace), TaskSources, ClrBoundary (type part), FlowGraphs Clones hunk, PurityJudge.Drops; tests T class + OwnedSlotFragments, CloneFragments | ~1,400 src, ~40 test files | Needs UnionMembers, OwnedDeclarations, DropSynthesis/SynthesizedDrop, ForeignMembers, LocalVariable.WrittenOwnership, CompositeApplication.ThroughAlias, CloneExpression.IsPending (model/binder maps A) and C0. |
| C2 Declaration rules | DeclarationSites, DeclarationTiers, DeclarationTierAnalyzer, AsyncResults+Analyzer, OwnedTypeArgumentAnalyzer, OwnedCompositeAnalyzer, OwnedFieldTypeAnalyzer, TupleDisciplineAnalyzer, DisciplineAnalyzer, ClosedContainment, ConstraintAnalyzer, ConstraintEntailment, DeclarationPlacementAnalyzer, SlotSignatures, ConformanceAnalyzer (no tiers check), ClrBoundaryAnalyzer callbacks, runner registrations; D-class tests + DeclarationTierFragments | ~2,000 src, ~30 test files | Needs C1, the diagnostics registry entries, ClosingSite, ConstraintBound, ImplementsList, RefPrecedesOwnership, LambdaExpression.ResultInferred. |
| C3 Exchange and shape plumbing | BodyWalker, FrameScopes, FlowStep, FlowGraphBuilder (Replace, Enter), Exchanges, ExchangeDecision shape part, ValueTargets, Assignability(+Analyzer), Defaultability, Refinements/*, FactFlow*, Refinement*, ResultErrorFlow, StorageDefaults, DefiniteAssignment exchange hunk, Position*, Readonly* (without IsElided), AccessorAnalyzer (decide), ReadonlyStorage, Deconstructions shape, PatternBindings structure, CallArguments (no WithContext), SlotBorrowArguments, StorageLocations, ConformanceAnswers, purity soundness hunks; P-class tests, HandBuiltModel change | ~1,800 src, ~50 test files | Needs Swap/Replace/LeaseSplit model nodes and their binder. HandBuiltModel fails to compile without Exchanges. |
| C4 Emitter support without body dependencies | Flow/EndedValues, Flow/ConstructorStores, Flow/HandedThroughout, Flow/LendingSlots, TaskHomes, ThisReach; E-class tests over these | ~900 src | Needs C3 (Exchanges, PatternBindings) and the backend packet that reads them. |
| C5 After the signature pass and the walk | Cells.HoldsThis, StructReceivers, LiftOperands, LentLocationDecision(+AsyncRegions), Flow/StructLeases, Flow/Temporaries, FreshLeaves, Flow/LentValues, LifetimeOwners, LifetimePlan, LocalLifetimes, Producers, PendingLoans replacement, SlotFillers.ChangesInPlace, ConformanceAnalyzer CloneSlotConsumesReceiver, ClrBoundary obligations, ContextAnalyzer 20.7, FreshReturns/CloneFreshness (if kept), PurityJudge.Exits, elided-clone answer for BodyEmitter, Origins, Readonly, Position | ~2,500 src | Needs the check to publish: level on `this` per member (tiers.Required), inferred Tier per local, elided clones (IsPending decision), context reads per member. None exist at HEAD. |

## 4. What I did not read, and surprises

Not read in full: the bodies of most BODY files (classified from member heads and callers), PurityJudge.cs and PurityJudge.Exits.cs internals, backend test contents beyond names and references, Common/Diagnostics TextFreezeTable, and design.md after it changed on disk mid-task.

Surprises:
- HandBuiltModel marks primitives and String `IsOwned = true`. Every Tier 1/2 test that uses it inherits that.
- The binder (OwnedProvenance, LendingConvention, TupleSplits) calls ProgramAnalysis body-rule classes: LocalOwnership.IsCandidate, ThisTiers.IsValue, FreshLeaves.All. This crosses a stage boundary and blocks deleting those classes.
- The emitter reads the pending-clone decision from `LocalOwnership.IsElided`. The check must publish that answer, or every clone emission test changes.
- AccessorAnalyzer stays quiet for ExchangeAnalyzer.
- Commit 4e54825c5 removed ErrorType guards across rules. That is a cascade policy change mixed into the ownership work.
- DefiniteAssignmentAnalyzer.JudgeConstruction and ThisEscapes.Retains read another member's body (a callee's or the constructor's).
- FreshReturns (Req 6.2) summarises callees from their bodies, which breaks the signature-only rule.
- ContextCalls walks instance initializers inside constructors. That is a behaviour change.
