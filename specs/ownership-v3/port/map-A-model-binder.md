# Port map A: grammar, program model and binder, shared diagnostics

Range: `git diff 862a73993 aa16b2f07` over `Source/Mist/Grammar` (2 files), `Source/Mist/ProgramModel`
(66 files), `Source/Mist/Common` (19 files) and `Source/Standard` (1 file). Every hunk was read.

Verdicts by file: **PORT 65, PORT-WITHOUT 16, NO 7, UNSURE 0** (88 files). The UNSURE points are
member-level and are named inside the rows and lists below.

Main's one change under `Source/Mist/Common` between `862a73993` and `a994f64e8` is
`Diagnostics/DiagnosticRegistry.cs`. It replaces the reflection scan with an explicit list of descriptor
classes. The old branch never touched that file, so there is no textual conflict. Every descriptor file the
old branch adds is a `partial` of `ProgramAnalysisDiagnostics`, which the list names. The other changed
descriptors sit in `BackendDiagnostics`, `DeclarationModifierDiagnostics` and `ProgramModelDiagnostics`, which
the list names too. No new descriptor class exists, so none would be skipped silently.

## 1. Per-file table

Requirement numbers are those of `specs/ownership-v3/requirements.md`. "PA" is `Source/Mist/ProgramAnalysis`.

### Grammar and Standard

| File | +/- | What it does | Req | Verdict | Depends on outside its folder |
|---|---|---|---|---|---|
| Grammar/Mist.storm | +22/-2 | `ParameterOwnershipSpecifier` (`borrowed ref` as `SlotBorrowSpecifier`, else `WrittenOwnershipSpecifier`); `TakeDeclarationStatement` (typed and `var` with `:=`); `ExchangeStatement` (`:=:` and `:=`); `=:` as an assignment operator; `for` initializers with `:=`; `owned T name?` as `MovingTypePattern`. | 7.8, 8.1, 10.3 | PORT | Changes the type of `ParameterNode.OwnershipSpecifier`, so `ParameterBuilder` and `Parsing/MistPrettyPrinter.cs` (+8/-1 on the old branch, outside this area) must land with it. Parser tests at HEAD that read the specifier of a local are unaffected. |
| Grammar/tokens/operators.storm | +3 | Tokens `=:`, `:=:`, `:=` placed before `=` and `:`. | 8.1 | PORT | none |
| Standard/IClonable.mist | +1/-1 | `owned T Clone();` becomes `T Clone();`. | 6.1, 6.8 | PORT, amended | Req 6.8 and design point 5 want `readonly T Clone();`; the old branch has no `readonly`. Needs `CloneSynthesis` (owned only for owned types) and the old branch's `ConformanceAnalyzer` acceptance of `owned T` filling `T` (PA, other map). |

### Common (diagnostics)

| File | +/- | What it does | Req | Verdict | Depends on |
|---|---|---|---|---|---|
| Descriptors/BackendDiagnostics.cs | +10 | MIST0572 `UnsharedDrop`. | 19, drop-semantics 10.1 | PORT | Reported by the emitter (`TypeEmitter`, `DropInsertion.Synthesized`). |
| Descriptors/DeclarationModifierDiagnostics.cs | +30 | MIST0511 `SlotBorrowWrittenRefFirst`, MIST0559 `ReadonlySlotBorrow`, MIST0560 `RefWithOwned`. | 7.8 | PORT | Reporter `DeclarationPlacementAnalyzer` (PA), reads `Parameter.RefPrecedesOwnership`. |
| Descriptors/PA.Async.cs (new) | +46 | MIST0600-0603. | 12 | PORT-WITHOUT | Keep 0600. 0601/0602 are check candidates. 0603 is UNSURE: a backend limit tied to the emitter's cells. |
| Descriptors/PA.Boundary.cs (new) | +57 | MIST0596-0599, 0606. | 11 | PORT | 0596 is a check candidate; the rest are judged from declarations and types. |
| Descriptors/PA.Clone.cs (new) | +28 | MIST0543 `CloneReturnNotFresh`, MIST0544 `CloneSlotConsumesReceiver`. | 6.2, 6.8 | PORT | none |
| Descriptors/PA.Context.cs | +10 | MIST0612 `OwnedContextReadBySlotFill`. | 20 | PORT | none |
| Descriptors/PA.Declarations.cs (new) | +76 | MIST0553-0558, 0585. | 1, 3, 4, 9.4 | PORT | none |
| Descriptors/PA.Drops.cs (new) | +16 | MIST0573 `BaseDropObligation`. | 19 | PORT | none |
| Descriptors/PA.Exchange.cs (new) | +100 | MIST0516-0520, 0583, 0584, 0586, 0587. | 8, 9 | PORT-WITHOUT | Leave out 0587 `StaleTarget`: under 21.7 and design point 11 the store finds its place again. 0586 is UNSURE (backend limit). |
| Descriptors/PA.GenericArguments.cs (new) | +36 | MIST0536-0538. | 2, 4.5, 5 | PORT | none |
| Descriptors/PA.Leases.cs (new) | +16 | MIST0570 `WriteThroughReadingLease`. | 21.3 | PORT | A check candidate. |
| Descriptors/PA.Patterns.cs (new) | +39 | MIST0591-0593. | 10 | PORT-WITHOUT | Leave out 0593 `GuardEndsTestedValue`: a pattern grant spans the guard, so the grant row refuses the move. |
| Descriptors/PA.SlotBorrow.cs (new) | +76 | MIST0576-0582. | 7 | PORT-WITHOUT | Leave out 0579 `OperandChangedInCall`: 21.7 has no "evaluated but not yet used" state and the emitter reorders. 0581/0582 are UNSURE (backend location-lend limits). |
| Descriptors/PA.cs | +1/-1 | MIST0186 description names `IClonable<T>.Clone()` for owned types. | 6.1 | PORT | none |
| Descriptors/ProgramModelDiagnostics.cs | +10 | MIST0561 `RefThisTier`. | 21.6 | PORT | Reported by `DelegateResolver`. |
| DiagnosticTombstones.cs | +5/-1 | Tombstones MIST0233 and MIST0238. | 15 | PORT | Only together with the removals in PA.Ownership.cs. |
| PA.Ownership.cs | +101/-51 | Removes `SharedExtract` (0233) and `OwnedSubstructuralBinding` (0238). Renames 0486 to `OwnedValueShared` with new slots. Adds 0531, 0532, 0566-0569, 0571 (0571 takes the freed `SharedExtract` slot in the file). Changes the slots of 0229, 0230, 0231, 0232, 0479 and 0509. Changes the text of 0237, 0240, 0458, 0506, 0507, 0508 and 0510. | 1, 2, 4, 13, 15, 20 | PORT-WITHOUT | Removing and renaming breaks HEAD readers: `Rules/TierAnalyzer.cs:216` (`SharedExtract`), `Rules/DisciplineAnalyzer.cs:55` (`OwnedSubstructuralBinding`) and `Rules/OwnershipFlow.Stores.cs:18` (`OwnedValueInNonOwningField`). The slot changes change argument counts for main's reporters. Hold both parts until those rules are deleted. |
| PA.PatternsAndStorage.cs | +1/-1 | MIST0222 description: an exchange reads a field. | 8 | PORT | none |
| ProgramModelDiagnostics.Patterns.cs | +9 | MIST0512 `MovingPatternWithoutVariable`. | 10.3 | PORT | Reported by `PatternBinder.Bindings`. |

### Program model: `Model/` and root helpers

| File | +/- | What it does | Req | Verdict | Depends on |
|---|---|---|---|---|---|
| Model/Expressions/AsyncBlockExpression.cs | +2 | `IsTargetTyped`. | 12 | PORT | none |
| Model/Expressions/AsyncExpression.cs | +2 | `IsTargetTyped`. | 12 | PORT | none |
| Model/Expressions/CloneExpression.cs | +12 | `PendingInto`, `PendingFrom`, `PendingSelf`, `IsPending`, `IsLifted`; doc cref to `ProgramAnalysis.LocalOwnership.IsElided`. | 6.5 | PORT-WITHOUT | Keep `IsLifted`. Leave out the four `Pending*` members and the cref, which would be CS1574 without `LocalOwnership.IsElided`. |
| Model/Expressions/ExtensionPropertyAccessExpression.cs | +2 | `Block`. | 21.6 | PORT | none |
| Model/Expressions/InvocationExpression.cs | +9 | `WrittenRef`, `InAsyncContext`. | 7.6, 12.2 | PORT | none |
| Model/Expressions/LambdaExpression.cs | +8 | `IsTargetTyped`, `ResultInferred`. | 12, 5 | PORT | none |
| Model/Expressions/NewExpression.cs | +2 | `WrittenRef`. | 7.6 | PORT | none |
| Model/Expressions/ReplaceExpression.cs (new) | +21 | Node `slot =: value`, with `IsTake` for the replace a take stands on. | 8 | PORT | Needs a `BodyWalker` row (PA, +2 lines on the old branch), flow-graph support and emission in the same packet. |
| Model/Expressions/SwapExpression.cs (new) | +13 | Node `a :=: b`. | 8 | PORT | As for `ReplaceExpression`. |
| Model/Expressions/ThisExpression.cs | +3 | `DeclaredTier`. | 21.6 | PORT | none |
| Model/LocalVariable.cs | +16 | `IsReceiver`, `WrittenOwnership`, `DeclarationNode`, `Referent`, `IsClauseBound`. | 3, 9.4, 13, 20 | PORT | none |
| Model/Members/Constructor.cs | +2 | `ChainWrittenRef`. | 7.6 | PORT | none |
| Model/Members/Method.cs | +2 | `IsSynthesizedDrop`. | 19 | PORT | With `DropSynthesis`. |
| Model/Members/Parameter.cs | +4 | `OfIndexer`, `RefPrecedesOwnership`. | 7.8 | PORT-WITHOUT | Leave out `OfIndexer`: it is set and never read. |
| Model/Members/Property.cs | +2 | `DeclaringBlock`. | 21.6 | PORT | none |
| Model/Patterns/TuplePattern.cs | +2 | `MovesScrutinee`. | 10.3 | PORT | none |
| Model/Patterns/TypeTestPattern.cs | +2 | `MovesScrutinee`. | 10.3 | PORT | none |
| Model/Scopes/BodyScope.cs | +146/-1 | Ref aliases of locals (`Alias`), and forgetting `??=` narrowings at writes the binder cannot see (`Forget`, `ForgetInside`, `Settle`). | 7.3 | PORT | none |
| Model/Scopes/CandidateSet.cs | +5/-2 | A nearer derived `Clone` stands over an inherited derived one. | 6 (v2 8.10) | PORT | none |
| Model/Scopes/TypeMemberLookup.cs | +1/-1 | Member lookup also finds `ConcreteType.SynthesizedDrop`. | 19 | PORT | Only with `DropSynthesis` and its emitter. |
| Model/Statements/TupleDeconstructionStatement.cs | +7 | `LeaseSplit`, the per-element clone initializer chosen by inference; doc cref to `LocalOwnership.Taken`. | 6.5, 10.5 | NO | An inference judgment. The design table says a deconstruction from a Lease gives Leases of the elements, not clones. |
| Model/Types/ConcreteType.cs | +4 | `SynthesizedDrop`, `DropsInSubclass`. | 19 | PORT | none |
| TaskResult.cs | +11 | `Awaits` (a task, or a union holding one) and `IsValueTask`. | 12, 19 | PORT | `UnionMembers` |
| UnionMembers.cs (new) | +46 | A union's members and the strictest discipline among them. | 19 | PORT | `ResultTransfers.Inspection` |
| ForeignMembers.cs (new) | +157 | Whether a member is .NET's (projected, intrinsic, ambient, Standard's `extension(unknown)`). `Taken` makes a .NET parameter an owned Move when the argument is an Owned_Value. Setter and indexer lookup. | 11 | PORT | `Rules.OwnershipAnalyzer.Selected` (main file, to be deleted) and `OwnedTypes` (new on the old branch, PA). Relocate both before porting. |

### Program model: `Construction/` other than `Binding/`

| File | +/- | What it does | Req | Verdict | Depends on |
|---|---|---|---|---|---|
| CloneDerivation.cs | +116/-16 | Owned fields come from `OwnedDeclarations`. Adds `SubclassesOf`, `Concretes`, `ClonableBound` (an `IClonable` a type parameter is constrained to), `Copied`. .NET struct storage counts toward "unchangeable". Unwraps a generic newtype. Refusals say whether declaring the type owned fixes them. Adds a `Judge(type, excused)` overload. | 4, 6 | PORT-WITHOUT | Leave out the `excused` overload and its `Session` parameter: its only reader is `Rules/OwnedDestinations.cs` (NO). |
| CloneSynthesis.cs | +1/-1 | A derived `Clone` is `owned` only for an Owned_Type. | 6.1, 6.2 | PORT | `OwnedDeclarations`. Changes main's derived Clone of ordinary types. |
| DropSynthesis.cs (new) | +206 | Which types get a `Drop` they never declared, and the empty top-of-hierarchy one (`DropsInSubclass`). | 19, drop-semantics 10.1 | PORT | `OwnedDeclarations`, `UnionMembers`, `TaskResult.Awaits`. Needs emitter `DropInsertion.Synthesized` and `TypeEmitter`, or a bound call to the synthesized `Drop()` has no body in the C# output. |
| Members/DelegateResolver.cs | +20/-4 | `with ref` reports MIST0561 instead of throwing; remedy text from the host's ownedness. | 21.6 | PORT | `OwnedDeclarations` |
| Members/IndexerBuilder.cs | +5 | Sets `Parameter.OfIndexer`. | none | NO | Dead: nothing reads it. |
| Members/ParameterBuilder.cs | +6/-2 | Reads `ParameterOwnershipSpecifier`: `borrowed ref` is Borrowed with `IsRef`. Records `RefPrecedesOwnership`. | 7.3, 7.8 | PORT | The grammar |
| Members/PropertyBuilder.cs | +2 | Sets `Property.DeclaringBlock`. | 21.6 | PORT | none |
| OwnedDeclarations.cs (new) | +40 | `IsOwned(type)`: `owned`, `linear` or `affine`, or a subclass of one. `Holds(field)`. | 1.2, 1.5 | PORT | none |
| OwnedStructCopies.cs | +3/-9 | A tuple element of an Owned_Value type counts as owned. Fields count as owned from `OwnedDeclarations.Holds`. Removes `HoldsOwnedObjects`. | 6.6 | PORT | `OwnedTypes.IsOwnedValue` (PA, new). Removing `HoldsOwnedObjects` breaks HEAD `Rules/OwnershipAnalyzer.cs:202` and `Rules/Place.cs:65`. |
| ProgramModelBuilder.cs | +1 | Runs `DropSynthesis.Run` after `CloneSynthesis`. | 19 | PORT | `DropSynthesis` |
| Resolution/BaseTypeResolver.cs | +2 | Marks an implements-list name as a closing site. | 5 | PORT | `ConstraintClosureRegistry.MarkSite` |
| Resolution/CompositeApplicationRegistry.cs | +4/-2 | `CompositeKind.Function`. `ThroughAlias` on applications recorded through an alias. | 2, 4.5 | PORT | Port the old branch's one-line filter in `Rules/RefStructPositionAnalyzer.cs`. Without it, HEAD's rule judges function types and its `RefStructPositions.Element` throws on an unknown kind. |
| Resolution/ConformanceBuilder.cs | +6 | Marks a conformance's abstract as a closing site. | 5 | PORT | as above |
| Resolution/ConstraintClosureRegistry.cs | +33/-31 | `MarkSite`, `ClosingSite`, and `Site`/`Subject` on `TypeArgumentClosing`. Newtype closings are recorded. `RecordStampableType` is removed, so every closing at an expression site is recorded, not only stampable or dependent ones. | 5 | PORT | Behaviour change: HEAD's `ConstraintAnalyzer` sees more closings. The old branch also rewrote that analyzer (+39/-52, other map). Breaks HEAD test `DependentClosingSiteTests`. |
| Resolution/ConstraintResolver.cs | +14/-9 | `ResolveConstraintList` takes the `TypeParameter`. Marks a constraint bound as a closing site. | 5 | PORT | Breaks HEAD test `OwnedConstraintResolutionTests` (old branch updated it). |
| Resolution/ScopeResolver.cs | +3/-1 | Records function types as `CompositeKind.Function`. | 2, 4.5 | PORT | as for `CompositeApplicationRegistry` |
| Scaffolding/ExtensionBuilder.cs | +1/-1 | Sets `IsReceiver` on an extension block's receiver. | 21.6 | PORT | none |
| Types/TypeSlotBuilder.cs | +1/-1 | Follows the `ResolveConstraintList` signature. | 5 | PORT | none |

### Program model: `Construction/Binding/`

| File | +/- | What it does | Req | Verdict | Depends on |
|---|---|---|---|---|---|
| BindingContext.cs | +2 | `SplitLiterals`. | 6.5 | NO | Its only use is tuple-literal clone insertion. |
| BodyBinder.cs | +4/-2 | `IsClauseBound` on clause bindings, `ChainWrittenRef`, `Settle()` after each statement, extra arguments to `AtParameters`. | 7.3, 20 | PORT-WITHOUT | Leave out the `AtParameters` callee and written-ref arguments unless `OwnedProvenance.AtParameters` keeps them. |
| Expressions/ArgumentBinder.cs | +59/-8 | `Lent`: a `ref` argument ends narrowings of its storage. `StorageRoot`. `ResultInferred` on an async lambda whose result infers a type parameter. | 7.3, 5 | PORT | `BodyScope`, `LambdaExpression.ResultInferred` |
| Expressions/ExchangeBinder.cs (new) | +138 | Binds `=:`, `:=:`, `:=` and take declarations. A take is `source =: default` (or `void`). Operands bind as read-write locations at their declared type. | 8 | PORT-WITHOUT | Leave out `OwnedProvenance.At` in `Stored`: Req 6.5 says an exchange's stored value is no clone destination. Keep the conversions. |
| Expressions/ExpressionBinder.cs | +13/-7 | Dispatches `=:`. Records `ThisExpression.DeclaredTier` and `NewExpression.WrittenRef`. Assignment value goes through `At(StoreTier(Referred(target)), into: local)`. `MarkTargets`/`MarkSplit`. | 8, 21.6 | PORT-WITHOUT | Leave out `MarkTargets`, `MarkSplit`, `StoreTier`, `Referred` and `into:`. |
| Expressions/GenericTypeMemberBinder.cs | +5/-1 | `RecordType` instead of `RecordStampableType`, skipping aliases. | 5 | PORT | `ConstraintClosureRegistry` |
| Expressions/IndexBinder.cs | +3/-1 | Indexer arguments go through `OwnedProvenance.AtParameters`. | 6.5 | NO | Clone insertion |
| Expressions/LambdaBinder.cs | +2 | `IsTargetTyped`. | 12 | PORT | none |
| Expressions/LiteralBinder.cs | +76/-2 | An unsplit tuple literal's Owned_Value elements go through `At(Owned)`. `MarkTargets`/`MarkSplit` decide from syntax which literals are split. | 6.5, 10.5 | NO | `OwnedTypes` (PA). The uses table makes a tuple literal a Move of each element; a clone there is the check's. |
| Expressions/ObjectInitializerBinder.cs | +1/-1 | `EntryTier`: a .NET property given an Owned_Value is an owned destination. | 6.5, 11.1 | NO | Clone insertion |
| Expressions/OperatorBinder.Async.cs (new) | +73 | `BindAsyncBlock` and `Suppressed` moved here; an async block records `IsTargetTyped`. | 12 | PORT | none |
| Expressions/OperatorBinder.cs | +14/-67 | `partial`. `async` lift records `IsTargetTyped`. Operator operands go through `OwnedProvenance.Lent`. | 7.1, 12 | PORT-WITHOUT | Leave out `Lent`: the design lists "a borrowed struct argument is a `Clone()` call" under the check. |
| Expressions/PatternBinder.Bindings.cs | +31/-4 | `BindMovingTypeTest`; reports MIST0512. A moving binding is Owned; any other binding has `InfersOwnership` unless the payload is owned. | 10.3, 13 | PORT | none |
| Expressions/PatternBinder.cs | +55/-73 | `BindPrimary` as a switch expression. `BindNamedTypeTest` shared by `T n` and `owned T n`. `MovesScrutinee` set. | 10.3 | PORT | none |
| Expressions/PostfixBinder.Switch.cs (new) | +98 | `BindSwitch`, `BindArm`, `CommonArmType` moved unchanged. | none | PORT | none |
| Expressions/PostfixBinder.cs | +13/-90 | `partial`. `RecordType`. `WrittenRef`, `InAsyncContext`, `ExtensionPropertyAccessExpression.Block`. Extra `AtParameters` arguments. | 5, 7.6, 12.2 | PORT-WITHOUT | Leave out the extra `AtParameters` arguments. |
| LendingConvention.cs (new) | +86 | How a `borrowed` argument is lent: by reference, copy, clone or location, from the parameter's declaration and the argument's type. `ClonesOperand` also asks whether the operand is fresh. | 7.1 | PORT-WITHOUT | Leave out `ClonesOperand`, which reads `FreshLeaves.All`, which reads `LocalOwnership.IsElided`. The rest needs `ThisTiers.IsValue` and `ThisTiers.IsValueHolder` (PA; `ThisTiers` is to be deleted, so relocate them) and `Refinements.Requirement.Unrefined`. |
| MemberBinder.cs | +3/-12 | Removes `AtSlot`: field, property and default-block initializers are no longer cloned by the binder. | 15, 21.10 | PORT | Goes with the removal of `OwnedProvenance.IsOwned`. |
| OperandFacts.cs | +35 | `RefArgumentNames`. Exchange and take operands count as assigned names. | 7.3, 8 | PORT | none |
| OwnedProvenance.cs | +235/-42 | Rewrites clone insertion (list 2). Changes `OwnershipOf` to take `clones` and a holder. `IsOwnedSlot` via `OwnedSlots`. Removes `IsOwned(Field)`, `IsOwned(Property)` and `SharedExtraction`. `Owns` learns new fresh kinds. `Clonable` covers constrained type parameters. | 6, 7.1, 9, 11, 15 | PORT-WITHOUT (mostly NO) | Keep only the declaration and type answers: `OwnershipOf`, `IsOwnedSlot` (moved off `OwnedSlots`, which reads `FlowGraphs.Shared`), the new `Owns` arms for `ReplaceExpression`, `TupleLiteralExpression`, `VoidLiteralExpression` and `DefaultExpression`, the `TypeParameter` arm of `Clonable`, and the three removals. Every member listed in section 3 stays behind. The removals break HEAD `TierAnalyzer`, `OwnershipFlow.Stores`, `OwnershipFlow.cs`, `OwnershipFlow.Escapes`, `OwnershipFlow.Judge`, `ThisTiers.cs:214`, the emitter's `GenericStructConstruction.cs:22` and test `OwnedProvenanceTests`. |
| ResultTransfers.cs | +18/-4 | `Discipline` of a union is the strictest of its members', a type parameter's from its constraint. | 19 | PORT | `UnionMembers`. Changes what HEAD's discipline rules see for unions. |
| StatementBinder.cs | +46/-6 | Dispatches exchange, take and `for` take. Loops forget narrowings of names passed by `ref`. Uninitialized locals get `Ownership`, `WrittenOwnership`, `DeclarationNode`, `InfersOwnership`. Declared locals get `WrittenOwnership`, `DeclarationNode`, `Referent`, `Alias`; `InfersOwnership` is `specifier is null` (was also `declared is null`). Deconstruction targets infer. Pending clone `into: local`. `MarkSplit`. `TupleSplits`. An owned-returning member clones a returned struct. | 8, 7.3, 13, 21.9 | PORT-WITHOUT | Leave out `into: local`, `MarkSplit`, `TupleSplits.Into`/`Lease` and the struct-return `At(Owned)` with `IsStruct`, which needs `OwnedTypes.Unwrapped` (PA). |
| TupleSplits.cs (new) | +62 | Clones each owned element of a split literal per target, a lease tuple's elements, and a candidate local's elements as `LeaseSplit`. | 6.5, 10.5 | NO | `OwnedTypes`, `LocalOwnership.IsCandidate` (PA). Contradicts the design's deconstruction row. |

## 2. Lists

### 2.1 Node kinds and properties added to the model

"Record" means it records what was written or what the binder resolved. "Judgment" means it carries an
ownership decision or a hook for one. Folders: PA = `ProgramAnalysis`, PA/Rules, PA/Flow; BE =
`Backends/CSharpTranspiler`.

| Member | Records | Computed from | Old-branch readers | Kind | Verdict |
|---|---|---|---|---|---|
| `ReplaceExpression` (Slot, Value, IsTake) | `slot =: value`; a take as `source =: default` | written syntax | PA (Exchanges, EndedValues, LeaseWrites, ValueTargets, OwningUses …), PA/Rules (Exchange, Assignability, OwnershipFlow.*, StaleTarget, …), PA/Flow, BE Emitter | record | PORT |
| `SwapExpression` (Left, Right) | `a :=: b` | written syntax | PA, PA/Rules, PA/Flow, BE Emitter | record | PORT |
| `AsyncBlockExpression.IsTargetTyped` | whether the target type is exactly the task built | resolved types | PA/Rules/OwnedTypeArgumentAnalyzer, RefStructPositionAnalyzer | record | PORT |
| `AsyncExpression.IsTargetTyped` | the same for an `async` lift | resolved types | as above, PA/LocalOwnership | record | PORT |
| `LambdaExpression.IsTargetTyped` | a lambda bound against a target with a return type | resolved types | PA/Rules/OwnedTypeArgumentAnalyzer | record | PORT |
| `LambdaExpression.ResultInferred` | an async lambda argument whose result inferred a type parameter | resolved types (overload inference) | PA/Rules/OwnedTypeArgumentAnalyzer | record | PORT |
| `CloneExpression.IsLifted` | a whole clone of an optional's value | resolved types (`CopiesOwnedFields` and the source type) | BE Emitter/BodyEmitter.Clones | record | PORT |
| `CloneExpression.CopiesOwnedFields` | (existed at base) a struct copy that clones only its owned slots | resolved types | PA (many), BE Lowering/CloneDemand, BE Emitter | record | unchanged |
| `CloneExpression.PendingInto` | the inferred local the clone goes into; the clone is dropped unless inference makes it owned | binder hook into `LocalOwnership.IsCandidate` | PA/LocalOwnership(.StructLeases), ThisTiers, ThisEscapes, LocalDemands, PA/Flow/InferenceUses | judgment | NO |
| `CloneExpression.PendingFrom` | the inferred local the clone copies from; the clone stays only if that local turns out a Lease | binder hook | PA/LocalOwnership, PA/Flow/InferenceUses, ThisTiers, ThisEscapes, `TupleSplits` | judgment | NO |
| `CloneExpression.PendingSelf` | a clone of `this` or a receiver, kept only if `this`'s inferred level is a Lease | binder hook | PA/ThisEscapes, PA/LocalOwnership | judgment | NO |
| `CloneExpression.IsPending` | any of the three | derived | PA/LocalOwnership, PA/Flow (FlowGraphs, Temporaries, StructLeases), ThisTiers, PA/Rules (OwnershipFlow, SlotBorrow) | judgment | NO |
| `ExtensionPropertyAccessExpression.Block` | the extension block that declared the property | resolved names | PA/HandOuts, PA/ThisEscapes | record | PORT |
| `InvocationExpression.WrittenRef` | which arguments were written `ref`, by position | written syntax | PA/SlotBorrowArguments, CallArguments, PA/Rules (Position, SlotBorrow, DeclarationPlacement) | record | PORT |
| `InvocationExpression.InAsyncContext` | whether the call was bound in an async member, lambda or block | binding context | PA/TaskHomes | record | PORT |
| `NewExpression.WrittenRef` | as for an invocation | written syntax | PA/SlotBorrowArguments, CallArguments | record | PORT |
| `Constructor.ChainWrittenRef` | as for an invocation, on `: this(...)`/`: base(...)` | written syntax | PA/SlotBorrowArguments | record | PORT |
| `ThisExpression.DeclaredTier` | the enclosing member's written `with` tier | written syntax | `OwnedProvenance.IsView` (NO), PA/Rules/PatternOwnershipAnalyzer | record | PORT |
| `LocalVariable.IsReceiver` | an extension block's receiver local | the declaration | PA (ThisTiers, LocalOwnership, ThisEscapes, PatternBindings), PA/Rules (StaleTarget, RootTier, OwnershipFlow, OwnedDestinations) | record | PORT |
| `LocalVariable.WrittenOwnership` | the Tier written, before a Result local is promoted to `owned` | written syntax | PA/WrittenTiers (declaration rule), PA/Flow/LifetimeOwners | record | PORT |
| `LocalVariable.DeclarationNode` | the declaring syntax | written syntax | PA (declaration rules, sites) | record | PORT |
| `LocalVariable.Referent` | a `ref` local's initializer | written syntax | PA (LocalDemands, RefAliases, Origins, FrameScopes, ReadonlyInference, Purity), PA/Rules (Exchange, PatternOwnership, OwnershipFlow.Slots), PA/Flow | record | PORT |
| `LocalVariable.IsClauseBound` | a binding from the member's own `with` clause | the declaration | PA/LocalOwnership, PA/Rules (OwnershipAnalyzer, OwnershipFlow.Actions) | record | PORT |
| `LocalVariable.Ownership` (existed) | now also set from the specifier on uninitialized and take declarations, and `Owned` for an `is owned` binding | written syntax | everywhere | record | PORT |
| `LocalVariable.InfersOwnership` (existed) | now true for any local with no Tier written (typed or `var`), deconstruction targets, take declarations, and non-moving pattern bindings | written syntax | PA/LocalOwnership | record | PORT, but it changes what HEAD's `LocalOwnership` infers; land it with the check |
| `Parameter.OfIndexer` | an indexer's parameter | the declaration | none | record | NO (dead) |
| `Parameter.RefPrecedesOwnership` | `ref` written before a Tier | written syntax | PA/Rules/DeclarationPlacementAnalyzer | record | PORT |
| `Property.DeclaringBlock` | the extension block that declared the property | the declaration | PA (ThisTiers and others) | record | PORT |
| `Method.IsSynthesizedDrop` | a `Drop` the compiler made | `DropSynthesis` over declarations | PA/ThisEscapes, PurityJudge.Calls, PurityInference | record (declaration-level) | PORT |
| `ConcreteType.SynthesizedDrop` | that method | `DropSynthesis` | `TypeMemberLookup`, PA (ThisEscapes, Purity), PA/Rules/ConformanceAnalyzer, BE Lowering | record (declaration-level) | PORT |
| `ConcreteType.DropsInSubclass` | a class whose subclass releases something | `DropSynthesis` over the class hierarchy | `DropSynthesis` | record (declaration-level) | PORT |
| `TypeTestPattern.MovesScrutinee` | `owned` written in the pattern | written syntax | PA/TaskHomes, DeclarationSites, PatternBindings | record | PORT |
| `TuplePattern.MovesScrutinee` | `owned` on a named-tuple type pattern | written syntax | as above | record | PORT |
| `TupleDeconstructionStatement.LeaseSplit` | an alternative initializer of per-element clones, chosen when inference makes the source a Lease | binder hook into `LocalOwnership.IsCandidate` | PA/BodyWalker, LocalOwnership, LocalDemands, Deconstructions, PA/Flow/InferenceUses | judgment | NO |
| `CastOperator.CopiesClone` | not added by the old branch: it exists at `862a73993`, and the old branch has no hunk on it | | BE Emitter (`CastOperatorEmitter`, `IntrinsicCloneEmitter`) | existing record | unchanged |

`BodyScope`'s `aliases` and `forgotten` are binding-time scope state, not model properties. They record
which locals share storage and which narrowings a write ended (Req 7.3). PORT.

### 2.2 Binder decisions about ownership that read more than the declaration being bound

1. `OwnedProvenance.At` reads several things to decide whether to wrap the value in a `CloneExpression`:
   - `LocalOwnership.IsCandidate(into)` (PA inference);
   - the leaves of a `switch` or `??` through `OwnershipAnalyzer.Selected`;
   - `Owns(source)` (provenance of the source expression);
   - `OwnedTypes.IsCopyable`, `ThisTiers.IsValue`, and `ReadsSlot`/`ThroughView`, which read the Tiers
     of the locals and the `this` a field path starts from.
   It decides whether the value is cloned, cloned per leaf (`Leafwise`), or cloned pending inference.
2. `OwnedProvenance.Pending` reads `LocalOwnership.IsCandidate(from)`, untiered context bindings, and
   leaves that are `this` or a receiver. It attaches `PendingInto`, `PendingFrom` or `PendingSelf`.
3. `OwnedProvenance.AtParameters` decides per argument:
   - `ForeignMembers.Taken` reads the callee, the argument's type and the written `ref`, and turns a
     .NET parameter into an `owned` Move;
   - `LendsClone` reads the parameter, `LendingConvention.Of(argument.Type)` and the argument's shape
     (`DefaultExpression`, owned provenance), and inserts a `CopiesOwnedFields` clone for a `borrowed`
     struct.
4. `OwnedProvenance.Lent` applies the same `LendsClone` to declared-operator operands.
5. `OwnedProvenance.StoreTier` makes the destination `owned` when an Owned_Value is stored into `this`
   or into a .NET setter (`ForeignMembers.Setter`, `ForeignMembers.Moves`).
6. `OwnedProvenance.Referred` follows `LocalVariable.Referent` through `ref` locals. A store through a
   `ref` local then clones as the named place would.
7. `OwnedProvenance.EntryTier` makes a .NET property in an object initializer an owned destination.
8. `OwnedProvenance.Owns` treats as owned: `ReplaceExpression`, tuple literals, `void`, `default`,
   `TaskSources.Consumed` (a linear task's `Drop()`, through `OwnershipAnalyzer.Substructural`), a
   `ref` local whose referent owns, and a spread member of an owned local.
9. `OwnedProvenance.OwnershipOf(target, clones)` reads the target local's `Ownership`, a non-parameter
   `ref` alias of an Owned_Value (owned), a `borrowed ref` parameter (owned), and `OwnedSlots.IsOwned`
   for a field with its holder's type. These are declaration answers. Before inference, a `var` local
   reads `Unrestricted`.
10. `ExpressionBinder` (assignment) calls `At(StoreTier(Referred(target)), into: local)`. It also
    dropped main's `if(!isCoalescing)` guard, so `??=` now clones too.
11. `ExchangeBinder.Stored` calls `At(OwnershipOf(slot))`, which clones an exchanged value.
12. `LiteralBinder.BindTupleLiteral` puts every Owned_Value element of a literal not in
    `SplitLiterals` through `At(Owned)`. `MarkTargets` and `MarkSplit` read the enclosing assignment
    or deconstruction syntax.
13. `StatementBinder.BindLocalDeclaration` calls `At(ownership, initializer, IsRef, into: local)`.
14. `StatementBinder.BindReturn` calls `At(Owned)` on a struct value returned from an `owned`-returning
    member. It reads the enclosing member's return ownership and the value's type through
    `OwnedTypes.Unwrapped`.
15. `StatementBinder` deconstruction calls:
    - `TupleSplits.Into`, which clones a split literal's owned elements per target, and every owned
      element when the source is a `borrowed`, `frozen` or `readonly ref` local;
    - `TupleSplits.Lease`, which builds `LeaseSplit` for an inferred source (`LocalOwnership.IsCandidate`).
16. `IndexBinder` puts indexer arguments through `AtParameters`.
17. `ObjectInitializerBinder` uses `EntryTier`.
18. `LendingConvention.ClonesOperand` reads `FreshLeaves.All(operand)`, which reads
    `LocalOwnership.IsElided` and `LocalOwnership.Fresh`. Its readers are PA and BE, not the binder.

Not decisions beyond the declaration: `PatternBinder.DeclareNamed` (Owned from the written `owned` or from
the existing `PatternOwnsPayload`), `ParameterBuilder`, `DelegateResolver`, and the `InfersOwnership` and
`WrittenOwnership` settings. These record what was written.

### 2.3 Diagnostics added or changed, by reporter on the old branch

Key: K = keep (judged at a declaration, from types, from syntax, or by the backend). C = a check
candidate (a body refusal that the new check could report with the same descriptor, if its reports reuse
it). D = drop (a refusal the design no longer makes). U = unsure.

**Binder or model construction**
- MIST0561 `RefThisTier` (new): "A 'with ref' clause gives 'this' no tier; {remedy}." `DelegateResolver`. K.
- MIST0512 `MovingPatternWithoutVariable` (new): an `owned` type pattern must name its variable.
  `PatternBinder.Bindings`. K.

**Backend**
- MIST0572 `UnsharedDrop` (new): a Drop that returns a value in a hierarchy with another Drop.
  `TypeEmitter`, `DropInsertion.Synthesized`. K.

**Declaration-level rules (PA/Rules)**
- MIST0511 `SlotBorrowWrittenRefFirst`, MIST0559 `ReadonlySlotBorrow`, MIST0560 `RefWithOwned`:
  `DeclarationPlacementAnalyzer`. K.
- MIST0553 `OrdinaryBaseOfOwnedType`, MIST0554 `TierOnOrdinaryType`, MIST0555 `ParameterNeedsTier`,
  MIST0556 `ResultNotOwned`, MIST0557 `NoTierPosition`, MIST0558 `LeaseField`, MIST0585
  `RefReturnOfOwnedValue`: `DeclarationTierAnalyzer` / `DeclarationTiers`. 0554 also judges locals from
  `WrittenOwnership`. K.
- MIST0573 `BaseDropObligation`, MIST0510 `StaticOwnedField` (text changed), MIST0240
  `FieldDisciplineContainment` (template changed): `DisciplineAnalyzer`, `ClosedContainment`. K.
- MIST0237 `OwnedFieldType` (text changed), MIST0531 `OwnedValueInOrdinaryType` (new):
  `OwnedFieldTypeAnalyzer`. K.
- MIST0532 `OwnedCompositeMember` (new): `OwnedCompositeAnalyzer`. K.
- MIST0536 `OwnedValueTypeArgument`, MIST0537 `TypeArgumentNotHoldable`, MIST0538 `OwnedValueElement`
  (new), and MIST0458 `ArrayElementDiscipline` (text): `OwnedTypeArguments`. K.
- MIST0543 `CloneReturnNotFresh`: `CloneFreshnessAnalyzer`. It reads the `Clone()`'s own body. K.
- MIST0544 `CloneSlotConsumesReceiver` (new) and MIST0186 `SlotReturnNotOwned` (text):
  `ConformanceAnalyzer`. 0544 reads "what its body does with this", which is the signature pass's level. K.
- MIST0612 `OwnedContextReadBySlotFill`: `ContextAnalyzer`. K.
- MIST0600 `AsyncOwnedResult`: `AsyncResultAnalyzer`. K.
- MIST0599 `ClrCallbackTier`: `ClrBoundaryAnalyzer` (declaration part). K.
- MIST0567 `TupleDisciplineGap`: `TupleDisciplineAnalyzer`. K.
- MIST0506 `NotClonable` (text): `ConstraintAnalyzer`, `OperatorAnalyzer`, `OwnedDestinations`. K.

**Body rules (PA, PA/Rules)**
- Type and shape rules, not ownership judgments:
  - MIST0517 `SwapTypesDiffer` and MIST0520 `TakeDeclarationTypeDiffers`: `AssignabilityAnalyzer`. K.
  - MIST0518 `TakeSourceNotDefaultable`: `DefaultabilityAnalyzer`. K.
  - MIST0516 `ExchangeOperandNotALocation` and MIST0519 `TakeFromItself`: `ExchangeAnalyzer`. K.
  - MIST0577 `SlotBorrowTypeDiffers`: `SlotBorrowAnalyzer`. K.
  - MIST0222 `FieldReadBeforeAssignment` (text): `DefiniteAssignmentAnalyzer`. K.
  - MIST0566 `UnprovenOwnedValue`: `HandOuts`. It is judged from the from- and to-types. K.
- .NET boundary, from types at the call:
  - MIST0597 `ClrResultUnproven` and MIST0598 `ObligationPassedToClr`: `ClrBoundaryAnalyzer`. K.
  - MIST0606 `OwnedPassedByRefToClr`: `TierAnalyzer`. K, or C.
  - MIST0596 `ClrMemberOnOwnedValue`: `ClrBoundaryAnalyzer`. C (the uses table refuses an owned receiver).
- Ownership use refusals:
  - MIST0229 `LeaseViolation` (optional `reading` slot added): `OwnershipFlow.*`. C.
  - MIST0230 `IncompatibleLend` (`target` slot added): `TierAnalyzer`. C.
  - MIST0231 `ThisTierMismatch` (`action` slot added; `receiver` is now text): `TierAnalyzer`,
    `OwnershipFlow`, `ClrBoundaryAnalyzer`. C.
  - MIST0232 `ThisTierInsufficient` (`receiver` slot added): `TierAnalyzer`. C (signature pass).
  - MIST0571 `AccessorChangesThis` (new): `TierAnalyzer`. C (design point 9).
  - MIST0479 `InstalledValueConsumed` (`standing` slot added): `OwnershipFlow.Actions`. C.
  - MIST0486 `OwnedValueShared` (renamed from `OwnedValueInNonOwningField`, new slots): `HandOuts`. C (Req 2).
  - MIST0507 `LentConstructionNotFresh` (text): `TierAnalyzer`. C.
  - MIST0508 `LentReferenceEscapes` (text): `OwnershipFlow.Escapes`. C.
  - MIST0509 `OwnedPassedByRef` (`remedy` slot added; `Related` loses 0233): `TierAnalyzer`. C.
  - MIST0568 `LeaseOfUnownedValue`: `OwnedDestinations`. C (21.9).
  - MIST0569 `NoTierFits`: `TierInferenceAnalyzer`. C (13.2).
  - MIST0570 `WriteThroughReadingLease`: `LeaseWriteAnalyzer`. C.
  - MIST0576 `NotAnOwningSlot`: `OwningSlots`, `ExchangeAnalyzer`, `SlotBorrowAnalyzer`. C (7.4).
  - MIST0578 `SlotBorrowWithoutRef`: `SlotBorrowAnalyzer`. K or C (7.6 is a syntax rule).
  - MIST0580 `ReceiverReplaced`: `SlotBorrowAnalyzer`. C.
  - MIST0583 `ExchangeOperandHoldsTheOther`: `ExchangeAnalyzer`. C (8.3).
  - MIST0584 `MoveOutOfOwningSlot`: `SlotMoveAnalyzer`, `SlotMoves`. C (Req 9).
  - MIST0591 `OwnedMemberBoundByPattern` and MIST0592 `MovingPatternSourceNotOwner`:
    `PatternOwnershipAnalyzer`. C (10.4, 10.3).
  - MIST0601 `PendingTaskEscapes` and MIST0602 `LinearTaskOutlivesLender`: `OwnershipFlow.Tasks`. C
    (12.5, 12.6, design point 7).
  - MIST0579 `OperandChangedInCall`: `OwnershipFlow.Pins`. D (21.7).
  - MIST0587 `StaleTarget`: `StaleTargetAnalyzer`. D (21.7, design point 11).
  - MIST0593 `GuardEndsTestedValue`: `OwnershipFlow.Patterns`. D (the grant row covers it).
- Backend limits reported by body rules:
  - MIST0586 `EndingUnsupported`: `StaleTargetAnalyzer`. U.
  - MIST0581 `LentLocationInAsync`: `LentLocationDecision`, `HeldCellLends`, `LocationLimitAnalyzer`,
    `SlotBorrowAnalyzer`. U.
  - MIST0582 `LentLocationUnsupported`: `LentLocationDecision`, `LocationLimitAnalyzer`,
    `SlotBorrowAnalyzer`. U.
  - MIST0603 `AsyncLocationUncapturable`: `SlotBorrowAnalyzer`. U.
  They stay only if the emitter's location lends and cells are ported (other map).

**Removed and tombstoned**
- MIST0233 `SharedExtract` and MIST0238 `OwnedSubstructuralBinding`. Their HEAD reporters
  (`TierAnalyzer`, `DisciplineAnalyzer`) must go first.

No number minted on the old branch is in use on HEAD.

### 2.4 Symbols in this area that depend on PA code the old branch added or changed

| Symbol (this area) | PA dependency | State of the dependency |
|---|---|---|
| `OwnedProvenance.At`, `Pending`, `TupleSplits.Lease` | `LocalOwnership.IsCandidate` | added; `LocalOwnership.cs` +502/-172; NO file |
| `OwnedProvenance` (`At`, `Leafwise`, `LeafType`, `IsView`, `ReadsSlot`, `Selects`), `ForeignMembers.Moves` | `Rules.OwnershipAnalyzer.Selected` | exists at base; file +122/-36; the design deletes `OwnershipAnalyzer` |
| `OwnedProvenance.At`, `Pending`, `StoreTier`, `Clonable`; `ForeignMembers`; `LiteralBinder`; `TupleSplits`; `StatementBinder.IsStruct`; `OwnedStructCopies.Read` | `OwnedTypes` (`IsOwnedValue`, `IsCopyable`, `Unwrapped`, `ConstrainedOwned`, `ClassBound`) | new file (+183). It answers type questions and is PORT material, but it lives in PA and reads `PurityJudge.Drops` |
| `OwnedProvenance.At`/`ThroughView`; `LendingConvention.Located`/`Of` | `ThisTiers.IsValue`, `ThisTiers.IsValueHolder` | `IsValue` at base; `IsValueHolder` new; `ThisTiers.cs` +521/-85; the design deletes `ThisTiers` |
| `OwnedProvenance.AtParameters` | `CallArguments.ParameterAt` | new file (+105) |
| `OwnedProvenance.Owns` | `TaskSources.Consumed` → `OwnershipAnalyzer.Substructural`, `ClrBoundary.OwnsResult` | new file (+33) |
| `OwnedProvenance.IsOwnedSlot` | `OwnedSlots.IsOwned(field, holder, clones)` | new file (+62); reads `FlowGraphs.Shared` for its default `Clones` |
| `LendingConvention.ClonesOperand` | `FreshLeaves.All` → `LocalOwnership.IsElided`, `ClrBoundary` | new file (+36) |
| `LendingConvention` | `Refinements.Requirement.Unrefined` | unchanged |
| `CloneExpression` doc cref | `LocalOwnership.IsElided` | added; the cref is CS1574 without it |
| `TupleDeconstructionStatement` doc cref | `LocalOwnership.Taken` | added |
| `CompositeKind.Function` (registry) | `Rules/RefStructPositionAnalyzer` filter | +1/-1 on the old branch; needed with it |
| `ClosingSite`, `TypeArgumentClosing.Site`/`Subject`, all-closings recording | `Rules/OwnedTypeArguments`, `OwnedTypeArgumentAnalyzer`, `ConstraintAnalyzer` (+39/-52) | readers changed or new on the old branch |
| `DropSynthesis.Droppable`, `Synthesizes` | read by PA `PurityJudge.Exits` and BE | readers changed |
| PA.Ownership.cs removals and slot changes | HEAD `TierAnalyzer`, `DisciplineAnalyzer`, `OwnershipFlow.*` | HEAD readers break |
| `OwnedStructCopies.HoldsOwnedObjects` removal | HEAD `Rules/OwnershipAnalyzer.cs`, `Rules/Place.cs` | HEAD readers break |

`CastOperator.CopiesClone` exists at `862a73993` and is not changed in this range.

## 3. What stays behind (one place)

- `TupleSplits.cs`
- `BindingContext.SplitLiterals`
- the `LiteralBinder` element clone, `MarkTargets` and `MarkSplit`
- `TupleDeconstructionStatement.LeaseSplit`
- `CloneExpression.PendingInto`, `PendingFrom`, `PendingSelf` and `IsPending`
- `Parameter.OfIndexer` and its setter in `IndexerBuilder`
- `LendingConvention.ClonesOperand`
- the `excused` `CloneDerivation.Judge` overload
- the clone-insertion hunks of `IndexBinder`, `ObjectInitializerBinder` and `OperatorBinder` (`Lent`)
- in `ExchangeBinder.Stored`: the `OwnedProvenance.At` call
- in `ExpressionBinder`: `StoreTier`/`Referred`/`into:`
- in `StatementBinder`: `into:`, `TupleSplits` and the struct-return `At`
- in `OwnedProvenance`, these members: `Leafwise`, `Bare`, `Rewrapped`, `LeafType`, `Pending`,
  `ThroughView`, `HolderRoot`, `IsView`, `ReadsSlot`, `Selects`, `Unwrapped`, `Lent`, `LendsClone`,
  `StoreTier`, `Referred`, `EntryTier`, the `into` and copyable paths of `At`, the `ForeignMembers.Taken`
  path of `AtParameters`, and the `TaskSources`, ref-alias and spread arms of `Owns`.
- the descriptors marked D in 2.3.

One open point is UNSURE: whether the binder keeps any clone insertion at all in v3. The design puts
"a Move from a Lease's name is a `Clone()` call" (6.5) and "a borrowed struct argument is a `Clone()` call"
(7) under the check. The emitter then needs the check's decision on where to call `Clone()`. Main's
`OwnedProvenance.At` still inserts clones at bind time. Settle this before the binder packet. The old
branch's answer (pending clones decided by inference) contradicts 21.9: "never made owned by a clone".

## 4. Packets, in dependency order

Each packet is meant to build alone against HEAD plus the packets before it.

1. **Records only** (~180 lines; 15 files).
   - New model properties: `LocalVariable` fields except the `InfersOwnership` change, `RefPrecedesOwnership`,
     `DeclaringBlock`, `IsSynthesizedDrop`, `ChainWrittenRef`, `WrittenRef` and `InAsyncContext`,
     `DeclaredTier`, `Block`, `IsTargetTyped`/`ResultInferred`, `CloneExpression.IsLifted`,
     `ConcreteType.SynthesizedDrop`/`DropsInSubclass`, `MovesScrutinee`.
   - Their setters: `BodyBinder` (`IsClauseBound`, `ChainWrittenRef`), `ExpressionBinder`
     (`DeclaredTier`, `NewExpression.WrittenRef`), `PostfixBinder` (`WrittenRef`, `InAsyncContext`,
     `Block`, partial split), `PostfixBinder.Switch.cs`, `OperatorBinder` split and
     `OperatorBinder.Async.cs`, `LambdaBinder`, `ArgumentBinder.ResultInferred`, `ExtensionBuilder`,
     `PropertyBuilder`, and the record fields in `StatementBinder` (`WrittenOwnership`, `DeclarationNode`,
     `Referent`).
   - Builds alone: yes. Behaviour: none.

2. **Declaration and type helpers** (~520 lines).
   - `OwnedDeclarations`, `UnionMembers`, `TaskResult`, `ResultTransfers`, `CloneDerivation` (without
     `excused`), `CloneSynthesis`, `IClonable.mist` (with `readonly`), `CandidateSet`, `ForeignMembers`,
     `LendingConvention` (without `ClonesOperand`).
   - Also `OwnedTypes`, plus `ThisTiers.IsValue`/`IsValueHolder` and `OwnershipAnalyzer.Selected`
     relocated out of files the design deletes (other map).
   - Keep `OwnedStructCopies.HoldsOwnedObjects` and `OwnedProvenance.IsOwned` here. Port the
     `OwnedStructCopies` body change.
   - Builds alone: only with `OwnedTypes` and the relocated helpers.
   - The `IClonable` change needs the old branch's `ConformanceAnalyzer` acceptance of an `owned T`
     filler, or every owned type's derived `Clone` fails MIST0186 on HEAD.
   - Changes main's behaviour for derived `Clone` of ordinary types, for union disciplines, and for
     fields marked `owned` on ordinary types (Req 15).

3. **Closing sites and function composites** (~90 lines + 2 test fixes).
   - `ConstraintClosureRegistry`, `ConstraintResolver`, `TypeSlotBuilder`, `BaseTypeResolver`,
     `ConformanceBuilder`, the `RecordType` hunks of `GenericTypeMemberBinder` and `PostfixBinder`,
     `CompositeApplicationRegistry`, `ScopeResolver`.
   - Also the `RefStructPositionAnalyzer` filter, and the HEAD tests `DependentClosingSiteTests` and
     `OwnedConstraintResolutionTests`.
   - Builds alone: no. Without those two tests it fails, as `RecordStampableType` and the old
     `ResolveConstraintList` signature are gone.
   - Behaviour: `ConstraintAnalyzer` sees every closing at an expression site. Check the `AllFeaturesV2`
     baseline for new or duplicated constraint errors, or bring the old branch's `ConstraintAnalyzer` hunk.

4. **Diagnostics, additive** (~560 lines).
   - Every new descriptor except the D ones, plus 0186, 0222 and the text-only changes.
   - Not the removals, renames or slot changes in `PA.Ownership.cs`.
   - Builds alone: yes. Risk: registry or catalog tests at HEAD that want every descriptor reported or
     documented (not read).

5. **Surface syntax** (~720 lines + generated).
   - Grammar, `MistPrettyPrinter` hunk, `ParameterBuilder`, `ReplaceExpression`, `SwapExpression`,
     `ExchangeBinder` (without the clone), the `=:` dispatch, the `StatementBinder` dispatch and `for`
     takes.
   - Also `PatternBinder*` with `MovingPatternWithoutVariable`, `DelegateResolver` (`RefThisTier`),
     `OperandFacts`, and the narrowing work (`BodyScope`, `ArgumentBinder.Lent`/`StorageRoot`, loop
     `Forget`, `Alias`, `Settle`).
   - Needs packet 4 for MIST0512 and MIST0561.
   - Builds alone: the C# compiles. But `BodyWalker` throws on an unknown node kind, so any program
     using `=:`/`:=:`/`:=` fails at Stage 5 unless the `BodyWalker` rows (+2) land too.
   - It also needs flow-graph support (`FlowGraphBuilder`, +90/-20 on the old branch), emitter support
     for the two nodes and the moving pattern, and `DeclarationPlacementAnalyzer` for 0511/0559/0560.
     Without them, `ref borrowed` parses and nothing refuses it.

6. **Synthesized drops** (~215 lines).
   - `DropSynthesis`, `ProgramModelBuilder`, `TypeMemberLookup`.
   - Builds alone: the C# compiles. But a `Drop()` call bound to a synthesized method has no emitted body
     unless the emitter's `DropInsertion.Synthesized`/`TypeEmitter` hunks land with it.

7. **Removals (Req 15) and InfersOwnership** (~170 lines).
   - Removes `OwnedProvenance.IsOwned`/`SharedExtraction`, the new `OwnershipOf` signature,
     `MemberBinder` `AtSlot`, `OwnedStructCopies.HoldsOwnedObjects` and the old `CloneDerivation.IsOwned`
     path.
   - Applies the `PA.Ownership.cs` removals, renames and slot changes, the tombstones, and the broader
     `InfersOwnership`.
   - Builds only after HEAD's `TierAnalyzer`, `DisciplineAnalyzer`, `OwnershipFlow.*`,
     `OwnershipAnalyzer`, `Place`, `ThisTiers` and the emitter's `GenericStructConstruction` are deleted
     or rewritten, and `OwnedProvenanceTests` is updated. This is the packet that lands with the new
     check replacing them.

## 5. Not read, and surprises

Not read:
- generated Storm output;
- PA files beyond the helpers named in 2.4 (`OwnedTypes`, `OwnedSlots`, `TaskSources`, `FreshLeaves`,
  `LocalOwnership.IsCandidate`), and the `ConstraintAnalyzer`, `RefStructPositionAnalyzer` and
  `BodyWalker` hunks;
- tests, except to see which HEAD tests break;
- the emitter.

Surprises:
1. Seven files under `ProgramModel` import `Mist.ProgramAnalysis` (`OwnedProvenance`, `LendingConvention`,
   `LiteralBinder`, `StatementBinder`, `TupleSplits`, `OwnedStructCopies`, `ForeignMembers`). The binder
   calls Stage 5 inference: `LocalOwnership.IsCandidate`, and through `OwnedSlots` the static
   `FlowGraphs.Shared`.
2. Three old-branch binder behaviours contradict the current spec:
   - pending clones into a `var` local (21.9 "never made owned by a clone");
   - clones of the value an exchange stores (6.5);
   - per-element clones when a deconstruction's source is a Lease (the design's
     `TupleDeconstructionStatement` row).
3. `IClonable.mist` lacks the `readonly` that Req 6.8 and design point 5 require.
4. `Parameter.OfIndexer` is written and never read.
5. Two changes that look like plumbing change what HEAD's main rules report:
   - `CompositeKind.Function` without the `RefStructPositionAnalyzer` filter would make that rule judge
     function types, and its `RefStructPositions.Element` would throw on the new kind;
   - dropping `RecordStampableType` makes `ConstraintAnalyzer` judge every closing at a static-member
     access.
6. Two doc crefs in model files point at `LocalOwnership` members that the port will not carry. Ported
   verbatim, they produce CS1574 warnings and break the zero-warnings rule.
