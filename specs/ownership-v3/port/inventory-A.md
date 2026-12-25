# Inventory A: model, binder, diagnostics, grammar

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

- **Source/Mist/Common/Diagnostics/Descriptors/ProgramAnalysisDiagnostics.Async.cs** [PORT-WITHOUT] PORTED
    - missing: 0603 (UNSURE backend limit; lands with the emitter's cells, other map)
    - kind: (b) if ever added
    - evidence: 0600-0602 present. 0603 AsyncLocationUncapturable deliberately held (P1 4ca932d47: backend limits arrive with the emitter).
- **Source/Mist/Common/Diagnostics/Descriptors/ProgramAnalysisDiagnostics.Exchange.cs** [PORT-WITHOUT] PORTED
    - missing: 0586 (UNSURE backend limit, arrives with the emitter)
    - evidence: 0516-0520, 0583, 0584 present. 0587 StaleTarget left out (D). 0586 EndingUnsupported held (U). The tip adds its own MIST0613 TakeIntoItsSource (17373290e), reported by ExchangeAnalyzer.
- **Source/Mist/Common/Diagnostics/Descriptors/ProgramAnalysisDiagnostics.SlotBorrow.cs** [PORT-WITHOUT] PORTED
    - missing: 0581, 0582 (UNSURE backend limits, arrive with the emitter's location lends)
    - evidence: 0576-0578 and 0580 present. 0579 left out (D). 0581 and 0582 held (U).
- **Source/Mist/Common/Diagnostics/Descriptors/ProgramAnalysisDiagnostics.cs** [PORT] ABSENT
    - missing: MIST0186 description text
    - kind: (b) description text only. Moves with the IClonable/ConformanceAnalyzer change; needs TextFreezeTable and book catalog rows
    - evidence: MIST0186 still has main's description. The old text naming IClonable<T>.Clone() for owned types is not on the tip.
- **Source/Mist/Common/Diagnostics/ProgramAnalysisDiagnostics.Ownership.cs** [PORT-WITHOUT] PARTLY
    - missing: Slot changes: 0229 +reading, 0230 +target, 0231 +action with receiver as Text, 0232 +receiver, 0479 +standing, 0509 +remedy and Related without 0233. Removal of 0233/0238. Rename of 0486 to OwnedValueShared with new slots. Text changes to 0237, 0240, 0458, 0506, 0507, 0508, 0510.
    - kind: (b). Blocked until HEAD readers go: TierAnalyzer (SharedExtract, 0230/0231/0232/0509 argument counts), DisciplineAnalyzer (0238), OwnershipFlow.Stores (0486), OwnershipFlow.* (0229/0479).
    - needsFromCheck: The design's reports table decides the final slots of 0229, 0230 and 0232 (LeaseViolation names the grant's Tier, its holder and where it was made). The old slot shapes may not match the new reports mapping. Settle this while writing the reports.
    - evidence: Tip has the additive 0531, 0532, 0566-0569 and 0571 (P1). Still main's: 0229, 0230, 0231, 0232, 0479, 0509 slots. 0233 SharedExtract and 0238 OwnedSubstructuralBinding still defined. 0486 is still OwnedValueInNonOwningField.
- **Source/Mist/Common/Diagnostics/ProgramAnalysisDiagnostics.PatternsAndStorage.cs** [PORT] ABSENT
    - missing: 0222 description: an exchange reads a field
    - kind: (a)-like: description text only. Needs the TextFreezeTable and catalog updated
    - evidence: MIST0222 still has main's description.
- **Source/Mist/Common/Diagnostics/DiagnosticTombstones.cs** [PORT] ABSENT
    - missing: Tombstones for 0233 and 0238
    - kind: (b). Only together with the PA.Ownership.cs removals
    - evidence: All = [] on the tip.
- **Source/Standard/IClonable.mist** [PORT, amended] ABSENT
    - missing: Drop 'owned' from Clone(). Req 6.8 asks for 'with readonly ref'. The map wrote 'readonly T Clone()', and Req 6.8's text says 'written with readonly ref'.
    - kind: (b). Every derived and declared Clone conformance changes. Needs ConformanceAnalyzer to accept an owned T filler (other map) and CloneSynthesis.
    - readsOldAnswer: none
    - evidence: Tip still declares 'owned T Clone();'.
    - held: A4 declares 'T Clone();' with no level. Req 6.8's 'with readonly ref' is held until TierAnalyzer is unregistered and calls are judged from Signatures.Of(member).Level: while TierAnalyzer runs, a slot with that level makes every Clone() through IClonable<T> on an ordinary receiver fail MIST0231 (StandardClonableTests, Tier 3).
- **Source/Mist/ProgramModel/Model/Scopes/CandidateSet.cs** [PORT] ABSENT
    - missing: A nearer derived Clone stands over an inherited derived one (hunk +5/-2).
    - kind: (b). Changes which Clone a call on a subclass binds to, and so the emitted C#.
    - evidence: No IsDerivedClone exception on the tip.
- **Source/Mist/ProgramModel/Model/Scopes/TypeMemberLookup.cs** [PORT] ABSENT
    - missing: Also find ConcreteType.SynthesizedDrop
    - kind: (b). Only with DropSynthesis and the emitter's synthesized-drop hunks.
    - evidence: Lookup appends only DerivedClone.
- **Source/Mist/ProgramModel/Construction/CloneDerivation.cs** [PORT-WITHOUT] ABSENT
    - missing: Additive: SubclassesOf, Concretes, static ClonableBound, Copied, public Unwrapped and ConformsToClonable. Behavioural: IsOwned through OwnedDeclarations.IsOwned/Holds; Meets returning CloneRefusal with Remedied; ArgumentsUnchangeable and ImportedStorageUnchangeable for .NET structs; constructed-newtype unwrap; the refusal remedy text. Left out: the excused Judge overload and its Session parameter.
    - kind: Additive members (a). The rest (b): clonability verdicts, MIST0506 texts, derived Clone of ordinary types.
    - readsOldAnswer: none (the excused overload's only reader is OwnedDestinations, NO)
    - evidence: diff aa16b2f07..tip is +16/-116. The tip is main's file: IsOwned(slot) still reads OwnedProvenance.IsOwned(field/property).
- **Source/Mist/ProgramModel/Construction/CloneSynthesis.cs** [PORT] ABSENT
    - missing: IsOwned = OwnedDeclarations.IsOwned(type)
    - kind: (b). A derived Clone of an ordinary type stops being owned. Goes with the IClonable change.
    - evidence: Tip sets IsOwned = true on every derived Clone.
- **Source/Mist/ProgramModel/Construction/DropSynthesis.cs** [PORT] ABSENT
    - missing: whole file (+206)
    - kind: (b). Bound Drop() calls and emitted C# change. Needs the emitter's DropInsertion.Synthesized and TypeEmitter (other map) and MIST0572.
    - evidence: cat-file: not on the tip.
- **Source/Mist/ProgramModel/Construction/Members/DelegateResolver.cs** [PORT] ABSENT
    - missing: Report MIST0561 with RefThisTierRemedy(host), which reads OwnedDeclarations (on the tip). Nullable ThisTier.
    - kind: (b). Lands a diagnostic. Only programs that crash the compiler today are affected.
    - evidence: Tip MapOwnershipSpecifierToThisTier still throws InvalidOperationException on 'with ref'.
- **Source/Mist/ProgramModel/Construction/OwnedStructCopies.cs** [PORT] ABSENT
    - missing: Tuple element owned when OwnedTypes.IsOwnedValue(element) (OwnedTypes is on the tip); owns from OwnedDeclarations.Holds(field); removal of HoldsOwnedObjects.
    - kind: Body change (b): CopiesOwnedFields clones change. The removal waits for Rules/OwnershipAnalyzer.cs:191 and Rules/Place.cs:65 to go.
    - evidence: Tip is main's: HoldsOwnedObjects is present, and storage ownership reads OwnedProvenance.IsOwned.
- **Source/Mist/ProgramModel/Construction/ProgramModelBuilder.cs** [PORT] ABSENT
    - missing: one line after CloneSynthesis
    - kind: (b) with DropSynthesis
    - evidence: No DropSynthesis.Run.
- **Source/Mist/ProgramModel/Construction/Resolution/BaseTypeResolver.cs** [PORT] ABSENT
    - missing: MarkSite on an implements-list name
    - kind: (b) with ConstraintClosureRegistry
    - evidence: No MarkSite.
- **Source/Mist/ProgramModel/Construction/Resolution/CompositeApplicationRegistry.cs** [PORT] ABSENT
    - missing: CompositeKind.Function, ThroughAlias
    - kind: (b). Needs the RefStructPositionAnalyzer filter, or RefStructPositions.Element throws.
    - evidence: No CompositeKind.Function or ThroughAlias (grep).
- **Source/Mist/ProgramModel/Construction/Resolution/ConformanceBuilder.cs** [PORT] ABSENT
    - missing: MarkSite for a conformance's abstract (+6)
    - kind: (b)
    - evidence: No MarkSite.
- **Source/Mist/ProgramModel/Construction/Resolution/ConstraintClosureRegistry.cs** [PORT] ABSENT
    - missing: MarkSite, ClosingSite, TypeArgumentClosing.Site/Subject, newtype closings, removal of RecordStampableType
    - kind: (b). ConstraintAnalyzer sees every closing. Breaks DependentClosingSiteTests.
    - evidence: RecordStampableType is still present, and there is no MarkSite/ClosingSite.
- **Source/Mist/ProgramModel/Construction/Resolution/ConstraintResolver.cs** [PORT] ABSENT
    - missing: ResolveConstraintList takes the TypeParameter; MarkSite on a bound
    - kind: (b). Breaks OwnedConstraintResolutionTests.
    - evidence: Old ResolveConstraintList signature.
- **Source/Mist/ProgramModel/Construction/Resolution/ScopeResolver.cs** [PORT] ABSENT
    - missing: Record function types as CompositeKind.Function
    - kind: (b)
    - evidence: No CompositeKind.Function.
- **Source/Mist/ProgramModel/Construction/Types/TypeSlotBuilder.cs** [PORT] ABSENT
    - missing: Follow the new ResolveConstraintList signature
    - kind: (b) with ConstraintResolver
    - evidence: Old call signature.
- **Source/Mist/ProgramModel/Construction/Binding/BodyBinder.cs** [PORT-WITHOUT] PARTLY
    - missing: The callee and ArgumentBinder.RefFlags arguments to AtParameters. Design 6.5/11.1 now has the binder place a CloneExpression at a parameter a .NET member declares, so they are wanted.
    - kind: (b) and (c)
    - needsFromCheck: The emitter must read OwnershipAnnotation.Clones for the new CloneExpressions.
    - evidence: IsClauseBound, ChainWrittenRef and Settle() are on the tip. Chain arguments call main's AtParameters(clones, args, parameters), without callee or RefFlags.
- **Source/Mist/ProgramModel/Construction/Binding/Expressions/ExpressionBinder.cs** [PORT-WITHOUT] PARTLY
    - missing: OwnershipOf(target, clones) on assignment (a field of an Owned_Value is a 6.5 destination; main's OwnershipOf reads the field's owned modifier). The callee argument to AtParameters for new. UNSURE: whether StoreTier's .NET setter arm counts as Req 11.1's .NET-declared parameter.
    - kind: (b) and (c)
    - needsFromCheck: OwnershipAnnotation.Clones
    - evidence: =: dispatch, DeclaredTier and NewExpression.WrittenRef are on the tip. MarkTargets, MarkSplit, StoreTier, Referred and into: are left out, as the map asks. Assignment keeps main's `if(!isCoalescing) At(OwnershipOf(target))`. new-expression AtParameters lacks the callee.
- **Source/Mist/ProgramModel/Construction/Binding/Expressions/GenericTypeMemberBinder.cs** [PORT] ABSENT
    - missing: RecordType, skipping aliases
    - kind: (b) with ConstraintClosureRegistry
    - evidence: Still calls RecordStampableType.
- **Source/Mist/ProgramModel/Construction/Binding/Expressions/OperatorBinder.cs** [PORT-WITHOUT] PORTED
    - missing: OwnedProvenance.Lent on operator operands (needs LendingConvention)
    - kind: (b) and (c)
    - needsFromCheck: OwnershipAnnotation.Clones
    - evidence: partial and IsTargetTyped are on the tip. OwnedProvenance.Lent is left out, as the map asks. Design (who places a CloneExpression) now says the binder places one at a borrowed struct parameter lent by copy (7.1), so Lent may be wanted back.
- **Source/Mist/ProgramModel/Construction/Binding/Expressions/PatternBinder.Bindings.cs** [PORT] PARTLY
    - missing: InfersOwnership = !moves && !ctx.PatternOwnsPayload
    - kind: (b). HEAD's LocalOwnership would infer pattern bindings. Land it with the check, whose routine needs to know which names write no Tier.
    - evidence: BindMovingTypeTest and MIST0512 are on the tip. The LocalVariable initializer lacks InfersOwnership.
- **Source/Mist/ProgramModel/Construction/Binding/Expressions/PatternBinder.cs** [PORT] PARTLY
    - missing: moves: movesScrutinee on named-tuple element bindings (one hunk). UNSURE whether the P8 omission was deliberate.
    - kind: (a) for existing programs: only new 'owned' pattern syntax is affected
    - evidence: Switch BindPrimary, BindNamedTypeTest and MovesScrutinee are on the tip, plus the tip's own Indexer/Count/PredicateOfTest work. BindNamedTupleDeconstruction calls DeclareNamed for elements without moves: movesScrutinee.
- **Source/Mist/ProgramModel/Construction/Binding/Expressions/PostfixBinder.cs** [PORT-WITHOUT] PARTLY
    - missing: The RecordType hunk (closing sites). The callee and RefFlags arguments to AtParameters.
    - kind: RecordType (b). AtParameters (b) and (c)
    - needsFromCheck: OwnershipAnnotation.Clones for .NET-parameter clones
    - evidence: partial, WrittenRef, InAsyncContext and Block are on the tip. Still RecordStampableType. AtParameters lacks the callee and RefFlags.
- **Source/Mist/ProgramModel/Construction/Binding/LendingConvention.cs** [PORT-WITHOUT] ABSENT
    - missing: Whole file without ClonesOperand. Relocate IsValueHolder (IsValue || Unwrapped is ITupleType) into OwnedTypes.
    - kind: (a) on its own, with no caller. Its callers (LendsClone, the emitter) are (b).
    - readsOldAnswer: ClonesOperand reads FreshLeaves.All, then LocalOwnership.IsElided (not wanted)
    - needsFromCheck: Instead of ClonesOperand: OwnershipAnnotation.Clones on the CloneExpression the binder places at the borrowed struct parameter
    - evidence: cat-file: not on the tip. ThisTiers.IsValue has a home in OwnedTypes.IsValue. IsValueHolder exists nowhere on the tip.
- **Source/Mist/ProgramModel/Construction/Binding/MemberBinder.cs** [PORT] ABSENT
    - missing: Removal of AtSlot (field, property and default-block initializers not cloned)
    - kind: (b). Emitted clones disappear. Goes with the removal of OwnedProvenance.IsOwned (Req 15).
    - evidence: AtSlot(OwnedProvenance.IsOwned(field/property)) is still on the tip (lines 102, 112, 161).
- **Source/Mist/ProgramModel/Construction/Binding/OwnedProvenance.cs** [PORT-WITHOUT (mostly NO)] PARTLY
    - missing: OwnershipOf(target, clones) and OwnershipOf(member, holder, clones). IsOwnedSlot (the tip's OwnedSlots.IsOwned(field, holder, clones) and OwnedSlots.IsOwned(target, clones) are the equivalent home). Owns arms for TupleLiteral, VoidLiteral and Default. The TypeParameter arm of Clonable (needs CloneDerivation.ClonableBound and OwnedTypes.ClassBound). AtParameters(callee, writtenRef) with ForeignMembers.Taken and CallArguments.ParameterAt (not on the tip). LendsClone and Lent, which the design now wants. Removals of IsOwned(Field), IsOwned(Property) and SharedExtraction.
    - kind: New overloads (a) if unused. Using them (b) and (c). Removals blocked by TierAnalyzer:166/200, OwnershipFlow.Stores:139/148, ThisTiers:213, OwnedSlots.OwnedSlot:22-23, GenericStructConstruction:22, CloneDerivation:114, MemberBinder, OwnedProvenanceTests.
    - readsOldAnswer: Not wanted: At(into:) reads LocalOwnership.IsCandidate. Pending reads IsCandidate. IsView, ReadsSlot and ThroughView read the Tiers of locals and this.
    - needsFromCheck: OwnershipAnnotation.Clones replaces Pending, IsView, ReadsSlot and ThroughView.
    - evidence: Tip is main's file plus one arm (P5): Owns treats ReplaceExpression as owned.
- **Source/Mist/ProgramModel/Construction/Binding/ResultTransfers.cs** [PORT] ABSENT
    - missing: UnionMembers.Strictest for payloads. Union members. A type parameter's discipline from its constraint.
    - kind: (b). Changes what HEAD discipline rules see for unions
    - evidence: Tip Discipline is main's. The tip has its own PA-side equivalent for new readers, OwnedTypes.DisciplineOf (unions, tuples, type parameters through UnionMembers.Strictest). HEAD's discipline rules still read ResultTransfers.Discipline.
- **Source/Mist/ProgramModel/Construction/Binding/StatementBinder.cs** [PORT-WITHOUT] PARTLY
    - missing: Uninitialized local: Ownership = ownership and InfersOwnership = OwnershipSpecifier is null. Declared local: InfersOwnership = specifier is null (the tip keeps main's `declared is null &&`). Deconstruction targets: InfersOwnership = true.
    - kind: (b). HEAD's LocalOwnership and rules read Ownership/InfersOwnership. Land with the check's Tier routine.
    - evidence: Exchange, take and for-take dispatch, ref Forget, WrittenOwnership, DeclarationNode, Referent and Alias are on the tip. into:, TupleSplits, MarkSplit and the struct-return At are left out, as the map asks.

## Answers to the map's questions

(1) Model properties and node kinds the map says the binder computes from a body judgment:
- CloneExpression.PendingInto, PendingFrom, PendingSelf, IsPending (hooks into LocalOwnership.IsCandidate/IsElided).
- TupleDeconstructionStatement.LeaseSplit (LocalOwnership.IsCandidate/Taken).
- BindingContext.SplitLiterals is binding state, not a model property; it fed the same judgment.
Nothing on the tip carries any of them. A grep of Source and Test for PendingInto|PendingFrom|PendingSelf|IsPending|LeaseSplit|SplitLiterals|MarkSplit|MarkTargets|TupleSplits finds nothing.
What replaces them is not on the tip either. The check's OwnershipAnnotation(Tiers, Clones) is declared in Ownership/OwnershipAnnotation.cs, but nothing constructs it and nothing outside Ownership/ references it.
LocalVariable.InfersOwnership is a record in the map, but its broadening is not on the tip: pattern bindings, uninitialized locals, typed locals with no Tier and deconstruction targets are still missing it.

(2) Binder or model files on the tip that call a class the switch-over deletes:
- None. A grep of Source/Mist/ProgramModel, Common, Grammar and Parsing for LocalOwnership|ThisTiers|OwnershipFlow|OwnershipAnalyzer|TierAnalyzer|OwnedDestinations|RefAliases|HandOuts|FreshLeaves finds nothing.
- ForeignMembers.Moves now calls Operands.Selected, not Rules.OwnershipAnalyzer.Selected.
- Reverse dependencies that block this map's removals:
  - OwnedProvenance.IsOwned is read by TierAnalyzer (via SharedExtraction, lines 166 and 200), OwnershipFlow.Stores:139/148, ThisTiers:213, OwnedSlots.OwnedSlot:22-23 (P4 file on the tip), GenericStructConstruction:22, CloneDerivation:114-115 and MemberBinder:102/112/161.
  - OwnedStructCopies.HoldsOwnedObjects is read by Rules/OwnershipAnalyzer.cs:191 and Rules/Place.cs:65.

(3) Diagnostics.
Named by the map but not in the tip registry:
- D (dropped by design): MIST0579 OperandChangedInCall, MIST0587 StaleTarget, MIST0593 GuardEndsTestedValue.
- U (held for the emitter): MIST0581 LentLocationInAsync, MIST0582 LentLocationUnsupported, MIST0586 EndingUnsupported, MIST0603 AsyncLocationUncapturable.
- Rename not applied: MIST0486 is still OwnedValueInNonOwningField, not OwnedValueShared.
- Still registered although the map removes them: 0233 SharedExtract and 0238 OwnedSubstructuralBinding (no tombstones).
- Old slot and text changes not applied: 0229, 0230, 0231, 0232, 0479, 0509 (slots); 0186, 0222, 0237, 0240, 0458, 0506, 0507, 0508, 0510 (text).
- The tip adds MIST0613 TakeIntoItsSource, which the map does not name.

Registered on the tip with no reporter. The Ownership/ check names some only as RowReason enum members and reports nothing:
- 0531 OwnedValueInOrdinaryType, 0532 OwnedCompositeMember
- 0536 OwnedValueTypeArgument, 0537 TypeArgumentNotHoldable, 0538 OwnedValueElement
- 0543 CloneReturnNotFresh, 0544 CloneSlotConsumesReceiver
- 0553-0558 (OrdinaryBaseOfOwnedType, TierOnOrdinaryType, ParameterNeedsTier, ResultNotOwned, NoTierPosition, LeaseField)
- 0561 RefThisTier
- 0566 UnprovenOwnedValue, 0567 TupleDisciplineGap
- 0568 LeaseOfUnownedValue (RowReason only)
- 0569 NoTierFits, 0570 WriteThroughReadingLease, 0571 AccessorChangesThis
- 0572 UnsharedDrop, 0573 BaseDropObligation
- 0576 NotAnOwningSlot (RowReason only)
- 0577 SlotBorrowTypeDiffers, 0578 SlotBorrowWithoutRef, 0580 ReceiverReplaced
- 0584 MoveOutOfOwningSlot, 0585 RefReturnOfOwnedValue
- 0591 OwnedMemberBoundByPattern, 0592 MovingPatternSourceNotOwner
- 0596 ClrMemberOnOwnedValue, 0597 ClrResultUnproven, 0598 ObligationPassedToClr (RowReason only)
- 0599 ClrCallbackTier, 0600 AsyncOwnedResult
- 0601 PendingTaskEscapes (RowReason only)
- 0602 LinearTaskOutlivesLender, 0606 OwnedPassedByRefToClr, 0612 OwnedContextReadBySlotFill

Reported on the tip:
- 0511, 0559, 0560 by DeclarationPlacementAnalyzer
- 0512 by PatternBinder.Bindings
- 0516, 0519, 0583, 0613 by ExchangeAnalyzer
- 0517, 0520 by AssignabilityAnalyzer
- 0518 by DefaultabilityAnalyzer

## Proposed packets

### A1 Neutral type helpers  (after: tip; changes behaviour: False; ~180 lines)
- files: LendingConvention.cs (new, without ClonesOperand); OwnedTypes.IsValueHolder relocated (PA); CloneDerivation additive members only (SubclassesOf, Concretes, ClonableBound, Copied, public Unwrapped/ConformsToClonable); OwnedProvenance.OwnershipOf(target, clones) and OwnershipOf(member, holder, clones) added beside main's, built on OwnedSlots.IsOwned; PatternBinder.cs moves: movesScrutinee on named-tuple elements
- why: Every member is a type or declaration answer with no caller yet, or touches only new 'owned' pattern syntax. Tier 1 tests at their decisions.

### A2 RefThisTier  (after: tip; changes behaviour: True; ~25 lines)
- files: Construction/Members/DelegateResolver.cs
- why: Replaces a compiler crash on 'with ref' with MIST0561. No valid program changes. Proven at Tier 1/2 on the resolver.

### A3 Closing sites and function composites  (after: tip; changes behaviour: True; ~130 lines)
- files: ConstraintClosureRegistry, ConstraintResolver, TypeSlotBuilder, BaseTypeResolver, ConformanceBuilder, CompositeApplicationRegistry, ScopeResolver, GenericTypeMemberBinder and PostfixBinder RecordType hunks; plus Rules/RefStructPositionAnalyzer filter and the ConstraintAnalyzer hunk (other map); tests DependentClosingSiteTests, OwnedConstraintResolutionTests
- why: Self-contained. It does not build without the two test updates. ConstraintAnalyzer sees every closing, so check the AllFeaturesV2 baseline.

### A4 Clone and discipline type judgments  (after: A1; changes behaviour: True; ~220 lines)
- files: CloneDerivation behavioural hunks (OwnedDeclarations-based IsOwned, Remedied refusals, .NET struct storage, newtype unwrap), CloneSynthesis, CandidateSet, Standard/IClonable.mist (with 'with readonly ref' per Req 6.8), ResultTransfers union discipline, OwnedStructCopies tuple-element and Holds hunks (keep HoldsOwnedObjects), MIST0186 description; plus ConformanceAnalyzer acceptance of an owned T filler (other map)
- why: Every answer is about a type, none about a use. It changes derived Clone ownership of ordinary types, union disciplines and clonability verdicts, so it can land before the check with a baseline review.

### A5 Synthesized drops  (after: A4; changes behaviour: True; ~230 lines)
- files: DropSynthesis.cs, ProgramModelBuilder, TypeMemberLookup; plus emitter DropInsertion.Synthesized/TypeEmitter and the MIST0572 reporter (other map)
- why: Declaration-level. It must land with the emitter half, or a bound synthesized Drop() has no body in the C# output.

### A6 Clone placement per design (binder marks, check decides)  (after: A1, A4, and the emitter reading OwnershipAnnotation.Clones from a wired check; changes behaviour: True; ~150 lines)
- files: OwnedProvenance AtParameters(callee, writtenRef) with ForeignMembers.Taken and CallArguments.ParameterAt, LendsClone, Lent, Owns arms (TupleLiteral, VoidLiteral, Default), Clonable TypeParameter arm; callers BodyBinder, ExpressionBinder (new and assignment via OwnershipOf(target, clones)), PostfixBinder, OperatorBinder; decide IndexBinder/ObjectInitializerBinder against Req 11.1
- why: New CloneExpressions only mark positions. Without the check's Clones answer the emitter would run every one and change output. NEEDS-CHECK: OwnershipAnnotation.Clones.

### A7 Tier records for inference  (after: the check's Tier routine wired, and LocalOwnership deleted (lifetime plan reads OwnershipAnnotation.Tiers); changes behaviour: True; ~15 lines)
- files: StatementBinder (uninitialized Ownership/InfersOwnership, declared InfersOwnership = specifier is null, deconstruction targets InfersOwnership), PatternBinder.Bindings InfersOwnership
- why: Pure records, but HEAD's LocalOwnership infers from InfersOwnership, so landing earlier changes HEAD's answers.

### A8 Req 15 removals and descriptor switch-over  (after: A6, A7, and deletion of TierAnalyzer, DisciplineAnalyzer, OwnershipFlow.*, OwnershipAnalyzer, Place, ThisTiers, with the check's reports mapping in place; changes behaviour: True; ~200 lines)
- files: OwnedProvenance removals (IsOwned(Field/Property), SharedExtraction), MemberBinder AtSlot removal, OwnedStructCopies.HoldsOwnedObjects removal, PA.Ownership.cs removals/rename/slot and text changes, DiagnosticTombstones, MIST0222 text, OwnedSlots.OwnedSlot rewrite, GenericStructConstruction rewrite, OwnedProvenanceTests, TextFreezeTable and catalog
- why: Every removed symbol still has HEAD readers. Final slot shapes should follow the reports table of the design, not the old branch.

### Not covered by the check
- Tuple-literal element clones (old LiteralBinder At(Owned) per element and TupleSplits.Into). The check publishes Clones only for CloneExpressions the binder placed, and design 6.5 places none inside a tuple literal. A Lease element moved into an owned tuple destination therefore gets no clone and is refused as a Move from a Lease. Whether Req 6.5 auto-clone should reach it is UNSURE.
- The old At(into:) pending clone into an untiered local (LocalOwnership.IsCandidate) has no published replacement. Design 6.5/21.9 says no clone at a local with no Tier, so nothing is owed.
- The struct-return clone for an owned-returning member (StatementBinder At(Owned) with OwnedTypes.Unwrapped) is not covered. Design: no clone at a return; the developer calls Clone().
- OwnedProvenance.StoreTier's arms (an Owned_Value stored into 'this'; a .NET setter through ForeignMembers.Setter/Moves) and EntryTier (a .NET property in an object initializer) are declaration and type answers, not check answers. The design's destination list names only an owned local, a field of an Owned_Value, an owned parameter and a parameter a .NET member declares, so whether these are destinations is unsettled. Nothing published covers them either way.
- OwnedProvenance.Referred (stores through a ref local clone as the named place would) reads LocalVariable.Referent, a record. No published answer is needed, but the design's list does not say whether a store through a ref local is a 6.5 destination.
- ThisTiers.IsValueHolder, which LendingConvention.Of needs, is a type question. No check answer covers it; it must be relocated (OwnedTypes on the tip has IsValue only).
Everything else maps onto a published answer:
- LocalOwnership.For maps to OwnershipAnnotation.Tiers.
- LocalOwnership.IsElided and FreshLeaves.All (via ClonesOperand) map to OwnershipAnnotation.Clones.
- PendingSelf maps to Clones at a 'this' source.
- ThisTiers.Required maps to MemberSignature.Level.
- InAsyncContext readers (12.2) map to MemberSignature.Level and Reads.
- LeaseSplit and TupleSplits.Lease map to the check's deconstruction row together with Tiers.
None of these is produced yet: OwnershipAnnotation and Signatures have no producer and no caller outside Ownership/.

### Not read
- Generated Storm output. Parsing/MistPrettyPrinter.cs (outside this map).
- Emitter, lowering and PA rule files, except the greps named above (reverse readers of OwnedProvenance.IsOwned and HoldsOwnedObjects, and the reporters of each descriptor).
- Tests, apart from naming the ones the map says break.
- For files whose aa16b2f07..tip diff is empty, I relied on diff identity and did not re-read the hunks.
- I did not read the tip's OwnedTypes.cs, CloneCalls.cs, ClrBoundary.cs or WrittenTiers.cs beyond IsValue/DisciplineOf. I did not read the TextFreezeTable or book catalog to confirm which description texts are frozen.
- I did not check whether the omission of moves: movesScrutinee on named-tuple elements in P8 was deliberate.
- The map's packet 4 risk (registry and catalog tests) was not re-examined.
