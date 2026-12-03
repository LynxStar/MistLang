# Port map B: the C# backend, samples and book

Range `862a73993..aa16b2f07`. Main has not changed `Source/Mist/Backends`, `samples`, `book`,
`Source/Mist/Driver` or `Source/Mist.CLI` since `862a73993` (`git diff --shortstat 862a73993 HEAD` is
empty for them), so every hunk below applies to HEAD as it stood on the old base.
`Source/Mist/Driver` and `Source/Mist.CLI` have no changes in the range.

Folder shorthand: `PA/` = `Source/Mist/ProgramAnalysis/`, `PA/Flow/`, `PM/` = `Source/Mist/ProgramModel/`,
`Em/` = `Backends/CSharpTranspiler/Emitter/`, `Lo/` = `Backends/CSharpTranspiler/Lowering/`.
"new" after a symbol means it does not exist on main.

## 1. Per-file table

### Backend (57 files, +3,423 / -281)

| File | +/- | What the change does | Req | Verdict | Depends on outside its folder |
|---|---|---|---|---|---|
| AmbientProvider/MethodProjector.cs | 1/0 | Sets `IsReadonly` on a projected .NET method that carries `IsReadOnlyAttribute`. | 21.4 row "member on a copyable value in a field", 11 | PORT | `MemberModifiers.IsReadonly` (main) |
| AmbientProvider/StorageProjector.cs | 19/0 | Marks GCHandle-family structs' storage incomplete, so a copy of one is never judged unchangeable. | glossary Copyable_Value, 2 | PORT | none new |
| Em/AccessorEmitter.cs | 3/3 | Block bodies emitted with blocking awaits; an expression body that makes a lent value is held and released (`EmitHeld`). | drop-semantics, 19.1 | PORT | `LentValues.Within` (PA/Flow, extended) |
| Em/ArgumentKeywords.cs | 4/1 | No keyword for a celled or by-value async parameter; `ref` for an argument lent by location. | 7.1, 12 | PORT | `LendingConvention.ByLocation` (PM/Construction/Binding, new), `PendingTasks` |
| Em/BodyEmitter.CarrierCalls.cs | 42/3 | Struct receiver passed by location; a handed (consumed) receiver; a bare call of an extension-block sibling routed through the carrier. | 7.2, 21.6; sibling part is not v3 | PORT | `StructReceivers.ByLocation` (PA, new; reads `ThisTiers.Required`), `CellEmitter.ExtensionReceiver` |
| Em/BodyEmitter.Cells.cs | 260/0 | A call to an async member lends each location into a `StrongBox` cell; receivers and indexes are pinned once; write-back or settle before the task completes. | 7.1-7.3 with 12.2 | PORT | `PendingTasks.CellsThis/InCell`, `ThisTiers.ReceiverOf/IsValue` (PA), `OwnershipAnalyzer.Unwrapped` (PA/Rules), `FreshLeaves.All` (PA, new), `SlotBorrowArguments.Location` (PA, new), `LifetimeLowering.LentAt/LocatedAt` |
| Em/BodyEmitter.Clones.cs | 44/0 | One switch for clone emission: elided pending clone, struct copy, lifted (optional) clone, intrinsic, class-bound type parameter cast, plain `.Clone()`. | 6 | PORT-WITHOUT: the first case, `LocalOwnership.IsElided(pending)`, stays behind; it becomes a read of the check's clone annotation | `LocalOwnership.IsElided` (PA, NO), `CloneDerivation.ClonableBound` (PM/Construction, new), `OwnedTypes.ClassBound` (PA, new), `CloneExpression.IsLifted` (PM, new) |
| Em/BodyEmitter.CompoundAssignment.cs | 1/1 | Local target spelled through `Spelled` (cell or hand-off). | 7, 10 | PORT | none |
| Em/BodyEmitter.ContextInstalls.cs | 33/0 | `with` installs: a reinstalled binding's box, a value filed under a union key, or a boxed value held in place. | 20.1, 20.8, 19 | PORT | `LentLocationDecision.Reinstalled` (PA, new), `UnionMembers.Of` (PM, new) |
| Em/BodyEmitter.EndedEntries.cs | 78/0 | An object-initializer entry that overwrites what the constructor stored ends the old value, through `MistOwnership.Initialized`. | 8.6, 19.1 | PORT | `LifetimePlan.Overwrite` / `EndGuard` (PA/Flow, new), `AnonymousReach` (Lo, main) |
| Em/BodyEmitter.EndedValues.cs | 183/0 | A statement assignment to an owning location: make the new value, read the old, store, end the old (a take ends it before the store, 8.4); replace results a declaration only lends end after it. | 8.4-8.6, 19.1 | PORT | `LifetimePlan.Replaced/Overwrite/Covers`, `EndedValues.Whole/StoreOf`, `ConstructorStore` (PA/Flow, new), `LentValues.Once(.., Ownership)`, `Exchanges.TakeOf` (PA, new), `TaskReleases.HeldField`, `ThisTiers.IsValue` |
| Em/BodyEmitter.Exchange.cs | 45/0 | Emits `:=:` and `=:` (and a take's replace) through `ExchangeLowering`; ends the replaced value where the plan says nothing holds it. | 8 | PORT | `DefaultSynthesis.StorageZero` (Lo, main), `LifetimePlan.Overwrite` |
| Em/BodyEmitter.HeldValues.cs | 26/0 | `HoldsLent`/`EmitHeld`: a value with no statement of its own that makes a lent value holds and releases it. | drop-semantics | PORT | `LentValues.Within`, `LifetimeLowering.Enter(Expression)` |
| Em/BodyEmitter.LentLocations.cs | 121/0 | By-location arguments (`MistOwnership.Lent` into a temporary or a one-element array), lent struct receivers, `LendCopy` for owned-constrained generics, a cast operand cloned for a `borrowed` struct parameter, `ref`/`ref readonly` for a struct lease local, a local function's receiver argument. | 7.1, 7.2, 6 | PORT; `LeaseLocation` must be re-based (it passes `LocalOwnership` to `StructLeases.Of`) | `LendingConvention` (PM), `FreshLeaves`, `StructLeases.Of` (PA/Flow, new; reads inferred Tiers), `OwnedStructCopies` (PM, main), `CloneDemand.Clones` |
| Em/BodyEmitter.LoopCarriers.cs | 37/0 | try/finally that releases a loop's renewed lent values when the loop re-binds a pattern variable. | 10, drop-semantics | PORT | `LifetimeLowering.Renewed(Statement)` |
| Em/BodyEmitter.PatternOwners.cs | 179/0 | Lowers the `is owned` hand-off: `MistOwnership.Handing/HandingRef/Bound`, flags moved from holder to pattern variable, guard and switch-arm releases (`Kept`, `Ending`). | 10.3 | PORT | `LifetimePlan.Bound/Taken/HandOffs` (PA/Flow, new), `PatternBindings.Sites` (PA, new) |
| Em/BodyEmitter.PendingTasks.cs | 46/0 | `EmitSettled` (settle a producer in a sync context), `HeldParameters` (lambda parameters released at exit), `CompletedFirst` (complete a task holding a lender before the lender's release). | 12.2, 12.5 | PORT-WITHOUT: `CompletedFirst`/`Completed` stay behind with `PendingTasks.HoldersOf` (see PendingTasks row); `EmitSettled` and `HeldParameters` port | `PendingTasks.HoldersOf/IsAssigned`, `TaskReleases.Completion` |
| Em/BodyEmitter.RefStructLocals.cs | 60/0 | A ref struct local's scope completes awaited tasks in place (C# holds no ref struct across an await). | 12, drop-semantics 4.1 | PORT | `RefStructs.Is` (PA, main) |
| Em/BodyEmitter.Sequencing.cs | 1/1 | `blockingAwaits` replaced by `CompletesInPlace`. | 12 | PORT | none |
| Em/BodyEmitter.SpentReceivers.cs | 55/0 | A call that consumes its receiver hands the receiver's flag (`EmitReceiverDrop`); a member that consumes an extension receiver releases it at exit (`SpentReceiver`). | 21.6 (`owned` on `this`), drop-semantics | PORT | `ThisTiers.DropsReceiver` (PA, type-level), `LocalLifetimes.ConsumesReceiver` and `DropInsertion.ReleasedReceiver` -> `LifetimeOwners.SpentReceiver` (both read `ThisTiers.Required`) |
| Em/BodyEmitter.Tasks.cs | 104/0 | `EmitSynchronousBlock`, `EmitInTask`, `Released`/`ReleasedField` (task completion vs drop), `EmitAsyncBlock` (async lambda when the body owes an await). | 12, 19.1 | PORT | `TaskResult.Awaits` (PM, new member), `TaskReleases`, `AsyncLifts` |
| Em/BodyEmitter.cs | 172/108 | Wiring for every lowering below: scoped blocks, blocking awaits per member, released `this`/receiver/storage at exit, replacing statements, own-statement ends, ref struct scopes, cell/located/lent-copy arguments, lease `ref` locals, in-place `with` installs and their drop, loop endings, settled producers, swap marks, receiver drops, clone dispatch, sibling calls, cast lent operands, swap/replace cases, spelled locals, lambda parameter releases, `is` entering tests, switch-arm endings, ended initializer entries, lent receivers. | 6, 7, 8, 10, 12, 19, 20 | PORT-WITHOUT: the deconstruction hunk `LocalOwnership.Taken(deconstruction)` (reads `TupleDeconstructionStatement.LeaseSplit`) stays behind; `plan.Ownership?.IsView` is re-based on the Tier annotation | everything named in the rows above |
| Em/CSharpEmitterV2.cs | 3/0 | Resets `ExchangeLowering`/`CellEmitter`; enters `PendingTasks` per compile. | - | PORT | `PendingTasks.Enter` |
| Em/CastOperatorEmitter.cs | 1/1 | A conversion body is emitted as a synchronous method body, so the lifetime plan and blocking awaits apply. | not v3 (general) | PORT | none |
| Em/CellEmitter.cs | 167/0 | Cell types and the `MistCells` runtime file; a context value held in place is read through `Unsafe.Unbox` or `MistCells.Located`; `Capturable` decides whether a location can be captured by the write-back delegate. | 7, 12.2, 20 | PORT | `PendingTasks`, `LentLocationDecision.InstalledByLocation/Reinstalled` (PA, new), `LendingConvention.PassesLocation`, `OwnedSlots.Clones` (PA, new), `ThisTiers.IsValue`, `OwnershipAnalyzer.Unwrapped` |
| Em/ConditionalLowering.cs | 3/3 | Spelled local target; lowered switch arm releases its owners; swap/replace not discarded with `_ =`. | 8, 10 | PORT | none |
| Em/ConstructorEmitter.cs | 2/2 | Chain arguments that hold lent values are hoisted. | drop-semantics | PORT | none |
| Em/DefaultEmitter.cs | 6/0 | A field default that holds lent values is emitted held. | drop-semantics | PORT | none |
| Em/DiscardedResult.cs | 1/1 | Swap/replace statements get no `_ =`. | 8 | PORT | `SwapExpression`/`ReplaceExpression` (PM, new) |
| Em/DropEmitter.cs | 40/3 | Synthesized `Drop`: `virtual`/`override`/`new`, `base.Drop()`, a struct's flattened base fields dropped first, properties' backing storage dropped; `Declared` for the diagnostic. | drop-semantics 10, 1 (owned class hierarchies) | PORT | `DropInsertion.*`, `TypeDisplay`, `DiagnosticSnapshot` (main) |
| Em/ExtensionBlockEmitter.cs | 13/5 | Extension receiver `ref` (by location) or a cell; receiver context for getters; getter expression body held; `CarrierTypeParameters` made internal. | 7.2, 12 | PORT | `StructReceivers.ByLocation`, `PendingTasks.CellsThis` |
| Em/ForLowering.cs | 15/8 | A for loop is lowered when it renews lent values or a pattern variable enters at its body, which then lives through the step. | 10.3 | PORT | `LifetimeLowering.Renewed` |
| Em/GenericStructConstruction.cs | 1/2 | `OwnedProvenance.IsOwned` replaced by `OwnedDeclarations.Holds`. | 15 (owned fields retired), 1 | PORT | `OwnedDeclarations.Holds` (PM/Construction, new) |
| Em/LiftEmitter.cs | 42/0 | A lift evaluates the call's operands at the lift and passes them to a delegate around `Task.Run`. | 12.3, 12.6 | PORT-WITHOUT: the operand choice `LiftOperands.Of(lift, new ThisTiers())` must be re-based on signatures; the emission ports | `LiftOperands.Of` (PA, new; reads `ThisTiers.Required` and parameter Tiers) |
| Em/LiftedCloneEmitter.cs | 21/0 | Clone of an optional: `?.Clone()` or a pattern with `default`. | 6, 19 | PORT | `OptionalUnion` (main) |
| Em/LocalFunctionEmitter.cs | 24/2 | In a struct member, a local function that reaches `this` takes the receiver as `ref` (or `in` when readonly). | 7.2, 21.6 | PORT | `ThisReach.Reaches` (PA, new, syntactic), `ReadonlyInference` (PA, main) |
| Em/MethodEmitter.cs | 35/4 | Drop modifiers and `try { body } finally { base.Drop(); }`; a static method with a `StrongBox` receiver for a celled `this`; a union-specialized method's type parameters moved into `Declared`. | 12 (cells), drop-semantics; specialization part is not v3 | PORT | `DropInsertion.DropModifier/ChainsBaseDrop`, `PendingTasks.CellsThis`, `CellEmitter` |
| Em/ParameterEmitter.cs | 11/2 | Cell parameter types; `scoped ref` for a by-location parameter; a by-value async `readonly ref`. | 7.1, 12 | PORT | `LendingConvention.ByLocation`, `PendingTasks` |
| Em/ReadonlyEmission.cs | 1/1 | A declared `Drop` that still owes properties is not readonly. | drop-semantics | PORT | `DropInsertion.PropertiesOwedBy` |
| Em/ReceiverSpelling.cs | 15/7 | Optional receiver spelling (`@this.Value` for a cell); nested `Enter` restores the outer scope. | 12; the restore is a general fix | PORT | none |
| Em/RuntimeFiles.cs | 2/0 | Writes `__Exchange.g.cs` and `__Cells.g.cs`. | 8, 12 | PORT | none |
| Em/StatementHost.cs | 2/2 | `HoldsLent`/`EmitHeld`. | drop-semantics | PORT | none |
| Em/StructInitEmitter.cs | 1/1 | Struct constructor bodies synchronous. | not v3 (general) | PORT | none |
| Em/TypeEmitter.cs | 6/0 | Reports `BackendDiagnostics.UnsharedDrop` where a class's Drop and its base's differ in returning a value. | drop-semantics, 1 | PORT | `BackendDiagnostics.UnsharedDrop` (Common/Diagnostics, new) |
| Em/UnionCarrierEmitter.cs | 12/1 | Emits the union drop methods; a `ValueTask` member's narrowing spelled `T?`. | 19 | PORT | `TaskResult.IsValueTask` (PM, new member) |
| Em/UnionDropEmitter.cs | 78/0 | A union carrier's `Drop`, `DropAtScopeExit` and `AwaitAtScopeExit`, each releasing the member the tag says it holds. | 19.1 | PORT | `DropInsertion.ExitAction/DropsAtScopeExit`, `TaskReleases.Completion`, `UnionMembers.Union` |
| Em/UnitHoisting.cs | 3/1 | Replace and swap operands hoisted like an assignment's. | 8 | PORT | model nodes |
| Lo/AsyncLifts.cs | 22/11 | `NeedsAwait` over any root; `DiscardsTask`; `ReplacesHeldField`. | 12, 19.1 | PORT | `TaskReleases.HeldField` |
| Lo/AsyncPromotion.cs | 31/7 | Promotion uses `TaskReleases.CanAwait`/`OwesAwait`; finds struct local functions that take the receiver; `Methods` made internal. | 12, 19.1; `CanAwait` is partly a general fix | PORT | `TaskReleases`, `LocalFunctionEmitter.Receiver` |
| Lo/CloneDemand.cs | 34/0 | Demand for each selected leaf's clone, cast operands cloned for `borrowed` struct parameters, `LendCopy` constructions for `owned`-constrained closings; `SubclassesOf`. | 6, 7.1 | PORT-WITHOUT: the case `CloneExpression { CopiesOwnedFields: true } when LocalOwnership.IsElided(copy)` stays behind (read the clone annotation) | `CallArguments.Of` (PA, new), `LendingConvention`, `OwnershipAnalyzer.Selected`, `KeywordConstraint` `Owned` |
| Lo/DropInsertion.Synthesized.cs | 159/0 | `SynthesizesDrop` delegates to `DropSynthesis`; Drop modifiers across a hierarchy; `UnsharedDrop`; droppable storage including properties; a generic slot dropped through `MistOwnership.Released` (reflection instead of `dynamic`); task slots completed. | drop-semantics 10, 19, 1 | PORT | `DropSynthesis.Synthesizes` (PM/Construction, new), `CloneDemand.SubclassesOf`, `InstanceStorage`/`BackingStorage` (main) |
| Lo/DropInsertion.cs | 196/93 | `ExitAction`/`DropChain` for unions, optionals (`?.Drop()`), inherited drops, owned type parameters; `EndChain`/`ScopeExitChain`; `ReleasedStorage` (relevant slots via `HandedThroughout`); release of deconstruction targets; `ReleasedParameters` by written Tier (`borrowed`/`frozen` never released) and constructor chains; lambda parameters; `ReleasedThis`/`ReleasedReceiver`; `DropsAtScopeExit` over unions; `Moves` counts consumed receivers, `StaysWithCaller`, `ForeignMembers.Taken`. | 19, 11, 21.6, drop-semantics | PORT; `ReleasedThis`, `ReleasedReceiver` and the receiver arm of `Moves` must read the signature pass instead of `ThisTiers.Required` | `LifetimeOwners.SpendsThis/SpentReceiver`, `LocalLifetimes.ConsumesReceiver/IsHeld/StaysWithCaller` (PA/Flow), `HandedThroughout` (PA/Flow, new), `ForeignMembers.Taken` (PM, new), `OwnedTypes.DisciplineOf`, `OwnershipAnalyzer.Substructural` |
| Lo/ExchangeLowering.cs | 64/0 | `MistExchange.Swap(ref, ref)` and `Replace<T>(value, ref slot)` (value first, 8.5). | 8, 8.10 | PORT | none |
| Lo/LifetimeLowering.cs | 354/7 | Plan entry for an expression root; pattern owner flags and hand-off helpers; located temporaries; `LendCopy`; `Release`; `Replacing`; released-at-exit tracking; new `MistOwnership` helpers (`Replaced`, `Released`, `Ended`, `Initialized`, `Lent`, `LendCopy`, `Handing`, `HandingRef`, `Bound`, `Kept`, `Ending`). | 7, 8, 10, 19 | PORT | `LocalLifetimes.Plan(object, ..)`, `LentValues.Once/Repeated` with a taken predicate, `Located/Nodes/RepeatedNodes/RepeatsBinding` (PA/Flow, new), `PatternBindings.Sites`, `LifetimePlan.Bound/Taken/HandOffs` |
| Lo/PendingTasks.cs | 426/0 | Decided once per compile: which async parameters are celled or by value, which members cell `this`; which producers are settled where they stand; which holders a lender completes first. | 12.2, 12.5, 7 | PORT-WITHOUT: `ByValue`, `InCell`, `CellsThis` and the first loop of `Decide` port (they read `Cells`, declaration-level, except `HoldsThis`, which needs the level on `this`); the producer loop (`PendingLoans.Operands`, `TaskHomes`, `Producers`, `FlowGraphs.Shared.Reads.HoldsForItsCall`, `OwnershipAnalyzer.Parents`, `Scopes`, `Leased`, `Installed`, `Moves`, `Reached`, `Hold`, `Within`, `Placed`, `Lender`, `Outlives`, `Root`) and `Settles`, `SettlesIn`, `HoldersOf`, `IsAssigned` stay behind | `Cells` (PA, new), `PendingLoans` (PA, new, reads `OwnershipFlow.Lease`: NO), `TaskHomes`, `Producers` (PA, new) |
| Lo/TaskCombinators.cs | 34/0 | `MistTasks.Complete`, `Settle`, `SettleAsync`. | 12.2, 19.1 | PORT | none |
| Lo/TaskReleases.cs | 84/0 | `CanAwait` (no async constructor, operator, conversion, Drop, ref parameter, by-location receiver, struct member, body with struct lease locals), `OwesAwait`, `HeldField`, `Completion`, `Complete`. | 19.1, 12 | PORT; `CanAwait` reads `StructReceivers.ByLocation` (signature) and `StructLeases.Holds` (Tier annotation); `OwesAwait` reads `PendingTasks.SettlesIn` (stays behind) | `StructReceivers`, `StructLeases`, `LocalLifetimes.Plan`, `LendingConvention` |

### Samples (15 files, +432 / -590)

| File | +/- | What the change does | Req | Verdict |
|---|---|---|---|---|
| samples/AGENTS.md | 3/2 | Provenance rows for the rewritten `Ownership`, the removed `StructCopyDemo`, `AutomaticClone` relabelled, `SubstructuralFieldDiscipline` section 16. | 17 | PORT |
| samples/AsyncDropChaining/Program.mist | 1/1 | `Drop()` returning a linear handle is written `owned ResourceHandle`. | 1, 3 | PORT |
| samples/AutomaticClone/Program.mist | 15/25 | Cloned types made `owned`; generics constrained `owned`; clones from a shared local and a plain parameter removed; an explicit `.Clone()` where a shared source was copied. | 2, 3, 5, 6 | PORT |
| samples/DropSemantics/Program.mist | 5/5 | `owned` on linear parameters and returns. | 1, 5 | PORT |
| samples/NewtypeClones/Program.mist | 6/6 | `owned` removed from `Clone()` results of ordinary classes. | 3 | PORT |
| samples/OpenUnions/Program.mist | 1/1 | Same, one `Clone()`. | 3 | PORT |
| samples/Ownership/ExchangeDemos.mist | 278/0 | New: `PartialMoveDemo` (`:=`, `=:`), `FieldLendingDemo`, `SlotBorrowDemo` (`borrowed ref`, a forgotten narrowing), `ExchangeDemo` (`Stack` take and swap, replace used and dropped), `PatternDemo` (`is T` lease, `is owned T` move). | 7, 8, 9, 10, 17 | PORT |
| samples/Ownership/Program.mist | 28/230 | Removes non-owned-binding, owned-field and implicit-clone demos; `Container` holds an `Engine`; `Config`, `Vec2`, `Account` made owned; calls the three new demos. | 1, 2, 3, 15, 17 | PORT |
| samples/Ownership/StructCopyDemo.mist | 0/33 | Deleted: an ordinary struct can no longer hold an owned field. | 4, 15 | PORT (delete) |
| samples/Purity/Program.mist | 4/18 | `owned` and `frozen` removed from ordinary types (`List<int>`, `Counter`, `Dial`). | 3 | PORT |
| samples/ReadonlyLocals/Program.mist | 1/1 | `Holder` made owned. | 3 | PORT |
| samples/ResourceTransfer/Program.mist | 5/5 | `owned` on linear parameters and returns; `k is owned Token viewed`. | 1, 10.3 | PORT |
| samples/ResultFoundation/Resources.mist | 20/79 | `Result<Token, string>` replaced by `owned Token \| string` with `is owned` patterns; nested and owned-error Result demos removed. | 5.2 (Gap G2), 19, 10 | PORT |
| samples/SubstructuralFieldDiscipline/Program.mist | 18/113 | Sections 3, 4, 6, 13, 15 removed (a linear container holding relevant or plain fields, a linear Task holder); section 16 takes its `ValueTask<T>?` with `:=` and `is owned`. | 4, 9.5, 19 | PORT |
| samples/__baselines__/AllFeaturesV2.out | 47/71 | Lines of the removed sections and demos dropped; new `[partial-move]`, `[field-lending]`, `[slot-borrow]`, `[exchange]`, `[page]`, `[pattern]` lines; relabelled `source`/`inferred` lines. | 17 | PORT |

`samples/AllFeaturesV2/mist.toml` and `Program.mist` are unchanged: no sample was added or removed
from the run, only the `Ownership` sample gained a file.

### Book (81 files, +1,465 / -960)

| Group | Files | What | Verdict |
|---|---|---|---|
| New snippets | `ownership/exchange-operators`, `ownership/type-patterns`, `ref-parameters/slot-borrow` (.mist and .cs, 6 files) | Req 7, 8, 10 examples | PORT the `.mist`; regenerate the `.cs` with SnippetEmitter (book/AGENTS.md forbids hand-written `.cs`) |
| Deleted snippets | `ownership/field-restoration`, `jagged-ownership`, `non-owned-readonly`, `owned-field-declaration`, `partial-move` (10 files) | Owned fields on ordinary types and partial moves retired (Req 15) | PORT (delete) |
| Renamed | `ownership/unrestricted.*` -> `shared-references.*` | Vocabulary "shared reference" | PORT |
| Modified `.mist` (about 33) | ownership, drop-semantics, nested-scoping, purity, readonly-contexts, ref-parameters, substructural-field-discipline, introduction/ticket-desk, newtypes | `owned` added to owned/linear types and their parameters, removed from ordinary types, inferred-local labels | PORT |
| `.cs` only (about 10) | structured-concurrency (4), structured-context/optional-keys, drop-semantics/path-sensitive-holders and synthetic-drop, newtypes/self-typed-field, stampability/generic-allocation | Emitter output: constructor stores end old values, held tasks under flags, union context keys typed, temporary renumbering; `generic-allocation.cs` was stale on main (`MistStamp` is main's output) | Do not copy; regenerate after the backend port |
| Modified `.cs` with a `.mist` twin | the rest | Emitter output | Regenerate |
| `book/src/*.md` (12) | ownership.md (518 lines changed), ref-parameters.md, substructural-field-discipline.md, purity.md, drop-semantics.md, others | Chapter text for v3 | PORT |
| `book/src/reference/diagnostics.md` | 90 lines | New codes MIST0511, 0516-0520, 0544, 0559, 0560, 0577; rewritten text for MIST0186, 0222, 0229-0233, 0237, 0240, 0458, 0479, 0486, 0506; removed 0238, 0507-0510 | PORT-WITHOUT: keep only the entries of diagnostics the new registry keeps; rows whose text describes the old flow rules (0229-0233) need rewriting against what the new check reports |

## 2. Lists

### 2.1 Where the old emitter asks an ownership question

"Model" = a property the binder set from syntax or resolution. "Type" = a judgment about a type or a
declaration. "Body" = an analysis of a body under `PA/`.

| # | Question | Asked in | Symbol and folder | Source of the answer | Enough with the new check's annotation plus main's lifetime plan? |
|---|---|---|---|---|---|
| 1 | Is this inserted clone applied or elided? | `BodyEmitter.Clones` (first case), `CloneDemand`, `LocalLifetimes` | `LocalOwnership.IsElided` (PA) over `CloneExpression.PendingInto/PendingFrom/PendingSelf` (PM) | Body (old Tier inference) | Yes, if the annotation is keyed by the `CloneExpression` (or its operand). `PendingInto` clones (into an inferred local) never apply under design point 8, so that model property should not port |
| 2 | Does a deconstruction from a Lease clone each element? | `BodyEmitter.EmitDeconstruction` | `LocalOwnership.Taken` (PA) over `TupleDeconstructionStatement.LeaseSplit` (PM) | Body | The question goes away: the new uses table says each name is a Lease of its element. Needs only the source's Tier (annotation or parameter Tier) |
| 3 | Is a struct lease local a C# `ref`/`ref readonly`? | `BodyEmitter.LeaseLocation`, `TaskReleases.CanAwait` | `StructLeases.Of/Holds` (PA/Flow) | Body: inferred Tier, plus whether the lender changes while the lease lives, plus a backend cap | Partly. The Tier comes from the annotation. "An inferred `readonly ref` lease whose lender changes while it lives reads the location" needs one more fact the walk has (a Write of the lender during a Live View). Either add it to the annotation or always emit `ref readonly` for a struct `readonly ref` lease where C# allows it |
| 4 | Which Tier did a `var` local get? (drop owed, view or owner) | `LifetimeLowering` -> `LifetimePlan.Ownership`, `.IsView`, `.Lends`, `LentValues.Once(.., Ownership)` | `LocalOwnership.For(root)` (PA), read by `LocalLifetimes.Plan` (PA/Flow) | Body | Yes: this is the annotation. Note that main's own `LocalLifetimes`, `LifetimeOwners` and `LentValues` already call `LocalOwnership.For`, so main's lifetime plan must be re-pointed at the annotation too |
| 5 | Is a struct receiver passed by location? | `CarrierCalls`, `ExtensionBlockEmitter`, `TaskReleases.CanAwait` | `StructReceivers.ByLocation` (PA) -> `ThisTiers.Required` | Body-derived member fact (level on `this`) | No. Needs the signature pass's level on `this` per member (design part 2) |
| 6 | Does a call consume its receiver; does a member spend `this` or its extension receiver? | `SpentReceivers`, `DropInsertion.Moves/ReleasedThis/ReleasedReceiver` | `LocalLifetimes.ConsumesReceiver`, `LifetimeOwners.SpendsThis/SpentReceiver` (PA/Flow) -> `ThisTiers.Required == Owned` | Body-derived member fact | No. Needs the level on `this` from the signature pass |
| 7 | Is a `Drop()` call one that consumes a linear/affine receiver? | `SpentReceivers`, `LocalLifetimes` | `ThisTiers.DropsReceiver` (PA) | Type | Yes, but `ThisTiers` is a rule file; the helper needs a neutral home |
| 8 | Is a `borrowed` argument lent by reference, by clone or by location? | `ArgumentKeywords`, `ParameterEmitter`, `LentLocations`, `CloneDemand` | `LendingConvention.ByLocation/LendsCopy/ClonesOperand/Of` (PM/Construction/Binding) | Type (parameter Tier + type discipline) and `FreshLeaves.All` (syntactic) | Yes. Design: "a `borrowed` struct argument is a `Clone()` call" is decided from the type, not by the check |
| 9 | Which async parameters are held in a cell or passed by value; does an async member cell `this`? | `PendingTasks`, `CellEmitter`, `ParameterEmitter`, `MethodEmitter` | `Cells.Of/ByValue/HoldsThis` (PA) | Type/declaration, except `HoldsThis` (level on `this` via `StructReceivers.Changes`) | Parameters: yes. `this`: needs the signature pass |
| 10 | Must a producer be settled where it stands (sync context ends the Lease with the call, 12.2)? | `BodyEmitter.EmitExpression`, `TaskReleases.OwesAwait` | `PendingTasks.Settles/SettlesIn` <- `PendingLoans.Operands`, `TaskHomes.Of`, `Producers.Is` (PA) | Body (old flow leases, `OwnershipFlow.Lease`) | No. Needs: the call lends something (callee parameter Tiers, level on `this`, context reads of 20.3: all signature data) and the call is in a sync context (`InvocationExpression.InAsyncContext`, model). No walk result is needed |
| 11 | Must a task holding a lender be completed before the lender's release (12.5)? | `CompletedFirst` everywhere a release is emitted | `PendingTasks.HoldersOf/IsAssigned` | Body | Probably unnecessary: 12.5 now requires the result to be awaited at once or bound to a local declared at the call, so reverse-declaration release in main's plan already awaits it first. Confirm against the end-of-scope row ("the await of a task that still holds a Grant from it") |
| 12 | Which lift operands are evaluated at the lift? | `LiftEmitter` | `LiftOperands.Of` (PA) with `ThisTiers` | Signature data (callee parameter Tiers, level on `this`) | No; needs the signature pass. Nothing from the walk |
| 13 | Is a context value held in place; is a `with` a reinstall of a binding's box? | `CellEmitter.InPlace/Reinstalled`, `EmitWithBlock` | `LentLocationDecision.InstalledByLocation/Reinstalled` (PA) | Type (key type) and syntax | Yes |
| 14 | Where is a value dropped; is it released under a flag (moved on some path)? | every release site | `LocalLifetimes.Plan` (PA/Flow, main, extended) | Lifetime plumbing; its move notion reads `DropInsertion.Moves` | Yes, once the plan reads the annotation (row 4) and signatures (rows 5, 6, 15) |
| 15 | Does an argument take the caller's drop obligation away? | `DropInsertion.MovesThroughArguments`, `ReleasedParameters` | `ForeignMembers.Taken` (PM, .NET parameter is a move), parameter `Ownership` (model), `LocalLifetimes.StaysWithCaller` | Model and type | Yes |
| 16 | Does an assignment, take, replace or initializer entry end the old value, and under which guard? | `BodyEmitter.EndedValues/EndedEntries/Exchange` | `LifetimePlan.Overwrite/Replaced`, `EndedValues.Overwritten/Whole/StoreOf`, `ConstructorStores` (PA/Flow, new) | Type (owning slot of a droppable type) and constructor definite assignment | Not in main's plan; the lifetime plan needs this extension (plumbing, not a judgment) |
| 17 | Which pattern variable takes a value from its scrutinee (`is owned`)? | `PatternOwners`, `LifetimeLowering.Owners`, `ForLowering` | `LifetimePlan.Bound/Taken/HandOffs` <- `LifetimeOwners`, `PatternBindings.Sites` (PA) | Model (`TypeTestPattern.MovesScrutinee`, `TuplePattern.MovesScrutinee`) | Not in main's plan; needs the same plan extension. The design's "`x is owned T n`: Move of x on the matching branch" agrees |
| 18 | Does a struct copy clone its owned fields? | `EmitClone`, `StructCopyEmitter`, `CloneDemand` | `CloneExpression.CopiesOwnedFields`, `OwnedStructCopies.Of` (PM, main) | Model/type | Yes (already on main) |
| 19 | Does a type drop at scope exit (discipline)? | `DropInsertion.DropsAtScopeExit` | `OwnedTypes.DisciplineOf` (PA), `OwnershipAnalyzer.Substructural` (PA/Rules) | Type | Yes; `Substructural` needs a home outside `OwnershipAnalyzer`, which the new design deletes |
| 20 | Does a relevant slot in a declared `Drop` get handed on on every path? | `DropInsertion.ReleasedStorage` | `HandedThroughout.Holds` (PA/Flow) | Syntactic path check | Yes (plumbing) |
| 21 | May a local function read `this` as `in`? | `LocalFunctionEmitter.Receiver` | `ThisReach.Reaches` (PA, syntactic), `ReadonlyInference` (PA, main) | Syntax and main's purity inference | Yes. The design gives local functions a level on `this`; using it instead would be consistent |

Summary: the two annotations cover rows 1, 2 and 4. Rows 5, 6, 9 (`this`), 10 and 12 need the
signature pass's output (level on `this`, parameter and result Tiers, context reads) exposed to the
backend. Row 3 needs one more fact or a simplification. Rows 16 and 17 need the lifetime plan
extended. Row 11 should disappear.

### 2.2 Lowerings for the v3 surface

| Requirement | Lowering | Where | Model it reads |
|---|---|---|---|
| 8 exchange | `a :=: b` -> `MistExchange.Swap(ref a, ref b)`; `s =: v` -> `MistExchange.Replace<T>(v, ref s)` (value first); a take `a := b` is the assignment of a replace whose value is the type's zero (`DefaultSynthesis.StorageZero`); a replaced value nothing holds is ended (`MistOwnership.Ended`), a take ends the target's old value before its store, an unused replace result ends at its statement; swap/replace never discarded with `_ =`; operands hoisted like an assignment's | `ExchangeLowering`, `BodyEmitter.Exchange`, `BodyEmitter.EndedValues`, `UnitHoisting`, `DiscardedResult`, `ConditionalLowering` | `SwapExpression.Left/Right`, `ReplaceExpression.Slot/Value/IsTake/Type`, `AssignmentExpression`, `DefaultExpression`, `LifetimePlan.Overwrite/Replaced`, `Exchanges.TakeOf` |
| 7 `borrowed ref` and object borrow | A slot borrow is a plain C# `ref` argument (existing `RefKeywords`, `Parameter.Modifier.IsRef`); a `borrowed` linear/affine struct is a `scoped ref` parameter and a `ref` argument, a fresh argument lent through a temporary or `new T[1][0]` (`MistOwnership.Lent`); a `borrowed` struct with owned slots is passed a clone (`StructCopyEmitter.Copy`, or `MistOwnership.LendCopy` for an `owned`-constrained type parameter); a struct member with `borrowed` `this` takes its receiver by location (extension `this ref`, local function `ref`/`in` receiver); a struct lease local is `ref`/`ref readonly`; into an async member, a slot borrow goes through a `StrongBox` cell with write-back | `ArgumentKeywords`, `ParameterEmitter`, `BodyEmitter.LentLocations`, `BodyEmitter.CarrierCalls`, `ExtensionBlockEmitter`, `LocalFunctionEmitter`, `BodyEmitter.Cells`, `CellEmitter` | `Parameter.Modifier` (`Ownership`, `IsRef`, `Direction`), `Parameter.Type`, `Method.DeclaringBlock`, `ExtensionBlock.Receiver`, `LocalVariable.IsRef`, `InvocationExpression.Arguments/Parameters` (`WrittenRef` is read by the analysis, not the emitter) |
| 10 `is owned` | Flags hand off from holder to pattern variable (`MistOwnership.Handing/HandingRef/Bound`) inside the `is` test, a guard that fails releases (`Kept`), a switch arm's result releases its owners (`Ending`, `EmitLoweredArm`); a test variable used outside its C# scope is held in a temporary; a for-loop pattern variable lives through body and step | `BodyEmitter.PatternOwners`, `EmitIsPattern`, `EmitArmHead`, `ForLowering`, `LifetimeLowering.Owners` | `IsPatternExpression`, `SwitchArm`, `TypeTestPattern.MovesScrutinee`, `TuplePattern.MovesScrutinee`, `LifetimePlan.Bound/Taken/HandOffs` |
| 19 unions | Union carrier gets `Drop` (all members), `DropAtScopeExit` (skips affine), `AwaitAtScopeExit` (tasks); `ExitAction`/`DropChain` see through a collapsed union and an optional (`?.Drop()`); a union drops at scope exit if any member does; an optional task completes when present; `ValueTask` narrowing spelled `T?` | `UnionDropEmitter`, `UnionCarrierEmitter`, `DropInsertion`, `TaskReleases.Completion`, `LiftedCloneEmitter` | `UnionType.Constituents`, `UnionMembers.Of/Union`, `OptionalUnion` |
| 12 async | Producers in a sync context settled (`MistTasks.Settle/SettleAsync`); tasks a lender's release waits on completed first; lift operands evaluated at the lift; async block body async when it owes an await; ref struct scopes complete in place; constructors, operators, conversions, `Drop`, ref-parameter and struct members never promoted async (blocking completion); celled parameters and a celled `this` (static method over `StrongBox`) | `BodyEmitter.PendingTasks`, `BodyEmitter.Tasks`, `LiftEmitter`, `BodyEmitter.RefStructLocals`, `TaskReleases`, `AsyncPromotion`, `CellEmitter`, `BodyEmitter.Cells`, `MethodEmitter`, `PendingTasks` | `Method.Modifiers.IsAsync`, `LambdaExpression.IsAsync`, `AsyncExpression`, `AsyncBlockExpression`, `Parameter.Modifier`, `TaskDropRegistry` |
| 20 context | A context value of a linear/affine struct or owned struct is installed boxed and read in place (`Unsafe.Unbox`, `MistCells.Located`); a reinstalled binding reuses its box; a value under a union key is entered into the union; `MistContext.Peek` without a cast when held in place; the scope drops the installed value through the box (`DropChain(held, installed)`, full drop) | `BodyEmitter.ContextInstalls`, `EmitWithBlock`, `EmitContextBindings`, `CellEmitter`, `DropInsertion.ReleasesInstalled` | `WithBlockStatement.Value/KeyType/Binding`, `ContextBinding.ContextType`, `LocalVariable.IsContextBound` |
| 6 clone and struct copies | Elided pending clone emits its source; struct copy via `StructCopyEmitter`; optional clone `?.Clone()`; a class-bound type parameter clone cast back to the parameter; clone demand for each selected leaf and for cast operands; derived `Clone` typed as the subclass (H4 commit; emission unchanged here beyond `CloneDemand.SubclassesOf`) | `BodyEmitter.Clones`, `LiftedCloneEmitter`, `CloneDemand`, `GenericStructConstruction` | `CloneExpression.Source/CopiesOwnedFields/IsPending/IsLifted`, `ConcreteType.DerivedClone`, `Method.IsDerivedClone`, `OwnedDeclarations.Holds` |
| 11 .NET boundary | An owned argument to a .NET parameter is a move (no drop in the caller); a .NET method's `IsReadOnlyAttribute` becomes `IsReadonly`; GCHandle-like structs are never copyable | `DropInsertion.MovesThroughArguments`, `MethodProjector`, `StorageProjector` | `ForeignMembers.Taken`, `InvocationExpression.Method/Arguments` |
| 21.6 level on `this` | A member that consumes `this` releases it at exit; a caller hands its receiver's flag | `BodyEmitter.SpentReceivers`, `Held` in `BodyEmitter.cs` | needs the member's level on `this` |
| drop-semantics, Req 1 hierarchies | Class drops `virtual`/`override` with `base.Drop()` chained (in `finally` for a declared one); `UnsharedDrop` reported when C# cannot share a slot; a struct's base fields dropped flattened; generic slot dropped by reflection (`MistOwnership.Released`) | `DropEmitter`, `MethodEmitter`, `TypeEmitter`, `DropInsertion.Synthesized` | `ConcreteType.BaseType/IsSealed/SynthesizedDrop/DropsInSubclass`, `InstanceStorage` |
| 21.7 operand order | Not present on the old branch. The design's one emitter change (spill later operands before reaching an owned place; compound assignment through an owned value as its expansion) is new work | - | - |

### 2.3 Samples

See the samples table. In short: one sample file added (`Ownership/ExchangeDemos.mist`), one
removed (`Ownership/StructCopyDemo.mist`), the rest edited to put `owned` where Requirement 1 and 3
now need it and take it away where they forbid it, plus `samples/AGENTS.md` provenance.
`samples/__baselines__/AllFeaturesV2.out` changed: +47 / -71. Its new lines are V2-only (captured from
the old branch) and are the contract the new check and emitter must reproduce. The `[exchange]`,
`[page]` and `[pattern]` lines pin drop order around replace statements and moving patterns, so
they will catch a wrong end-of-statement or hand-off lowering.

### 2.4 Backend changes made for a reason other than ownership-v3

- `BodyEmitter.CarrierCalls`: `IsBlockSibling`/`EmitSiblingCall`, a bare call of an extension-block
  sibling (C# resolves no extension member through an implicit receiver).
- `ReceiverSpelling`: a nested `Enter` restores the outer scope instead of clearing it.
- `MethodEmitter`: a union-specialized method's type parameters moved from `EmitSignature` into
  `Declared` (union specialization constraints).
- `CastOperatorEmitter`, `StructInitEmitter`, `AccessorEmitter`: conversion, struct-constructor and
  accessor bodies emitted synchronously, the conversion through the method-body path.
- `AsyncPromotion` via `TaskReleases.CanAwait`: never promote constructors, operators, conversions,
  `Drop`, ref-parameter members or struct instance members to `async` (C# CS1988 and lost writes).
  Partly general, partly forced by v3's by-location receivers.
- `DropEmitter`/`DropInsertion.Synthesized`: drop dispatch across class hierarchies, flattened struct
  bases, property storage, generic slots by reflection instead of `dynamic`. These serve
  drop-semantics; v3 made them reachable.
- `UnionCarrierEmitter.Optional`: follows Standard declaring `ValueTask` a class.
- `AmbientProvider` changes are v3-motivated (copyable and readonly judgments) but are general
  metadata corrections.
- Book `type-system/stampability/generic-allocation.cs` was stale on main and was regenerated.

## 3. Packets

Each packet also needs the model, binder and registry packets other maps propose. Named here are
the symbols that would be missing.

1. **B1 Exchange lowering** (~150 lines): `Lo/ExchangeLowering.cs`, `Em/BodyEmitter.Exchange.cs`
   without the `Overwrite` branch, `UnitHoisting`, `DiscardedResult`, `ConditionalLowering.Discarding`,
   `RuntimeFiles` (exchange line), `CSharpEmitterV2` reset, the `SwapExpression`/`ReplaceExpression`
   cases in `BodyEmitter.cs`. Alone it fails against HEAD on `SwapExpression`, `ReplaceExpression`
   (model packet). Old values are not ended yet, so linear replaces leak until B4.
2. **B2 Type-level drops, unions, clones** (~600 lines): `DropInsertion.Synthesized.cs`, the type-level
   half of `DropInsertion.cs` (`ExitAction`, `DropChain`, `EndChain`, `ScopeExitChain`, `Collapsed`,
   `Optional`, `InheritedDrop`, `DropsAtScopeExit`, `Releases`, `ReleasesInstalled`), `DropEmitter`,
   `UnionDropEmitter`, `UnionCarrierEmitter`, `MethodEmitter` (drop part), `TypeEmitter`,
   `ReadonlyEmission`, `GenericStructConstruction`, `LiftedCloneEmitter`, `BodyEmitter.Clones` without
   the elision case, `CloneDemand` without the elision case, `TaskReleases.Completion/Complete`,
   `TaskCombinators`, both `AmbientProvider` files. Fails against HEAD on `DropSynthesis`,
   `OwnedDeclarations`, `UnionMembers`, `TaskResult.Awaits/IsValueTask`, `CloneDerivation.ClonableBound`,
   `OwnedTypes`, `CallArguments`, `LendingConvention`, `BackendDiagnostics.UnsharedDrop`,
   `ConcreteType.DropsInSubclass/SynthesizedDrop`, `CloneExpression.IsLifted`.
3. **B3 Calling conventions** (~350 lines): `ArgumentKeywords`, `ParameterEmitter` (by-location part),
   `BodyEmitter.LentLocations`, `BodyEmitter.CarrierCalls`, `ExtensionBlockEmitter`,
   `LocalFunctionEmitter`, `ReceiverSpelling`, `AsyncPromotion.TakesReceiver`. Fails on
   `LendingConvention`, `StructReceivers`, `FreshLeaves`, `ThisReach`, `StructLeases`, and on the
   signature pass's level on `this` (new check, part 2) once `StructReceivers` is re-based on it.
4. **B4 Lifetime plumbing** (~900 lines): `LifetimeLowering.cs`, `BodyEmitter.EndedValues`,
   `EndedEntries`, `HeldValues`, `LoopCarriers`, `PatternOwners`, `SpentReceivers`, the release half
   of `DropInsertion.cs`, `BodyEmitter.cs` statement and pattern wiring, `AccessorEmitter`,
   `StatementHost`, `DefaultEmitter`, `ConstructorEmitter`, `ForLowering`, `ConditionalLowering`
   (arm owners), `CompoundAssignment`, the `Overwrite` branch of `BodyEmitter.Exchange`. Fails on the
   Flow extensions (`LifetimePlan.Bound/Taken/HandOffs/Overwrites/Leases/Replaced/Member`,
   `EndedValues`, `ConstructorStores`, `LentValues.Located/Nodes/...`, `HandedThroughout`,
   `PatternBindings`), on `ForeignMembers`, and on the check's Tier annotation that replaces
   `LocalOwnership.For` inside those Flow files.
5. **B5 Async and context** (~1,000 lines): `PendingTasks.cs` (cells half only), `CellEmitter`,
   `BodyEmitter.Cells`, `BodyEmitter.Tasks`, `BodyEmitter.RefStructLocals`, `BodyEmitter.PendingTasks`
   (`EmitSettled`, `HeldParameters`), `BodyEmitter.ContextInstalls`, `LiftEmitter`, `AsyncLifts`,
   `AsyncPromotion`, `TaskReleases.CanAwait/OwesAwait/HeldField`, `MethodEmitter`/`ParameterEmitter`
   cell parts, `Sequencing`, `CastOperatorEmitter`, `StructInitEmitter`. Fails on `Cells`,
   `LentLocationDecision`, `LiftOperands`, `SlotBorrowArguments`, the signature pass (levels on
   `this`, parameter Tiers, context reads), and a new settle decision replacing `PendingLoans`.
6. **B6 Samples and book** (samples +432/-590; book +1,465/-960 before regeneration): last, after
   B1-B5 and the check. The baseline cannot pass earlier. Book `.cs` files are regenerated with
   SnippetEmitter, never copied (backgrounded; memory says it runs long).

Order: B2, B1, B3, B4, B5, B6. B1 only needs the model, so it can go first if the model packet lands
before B2's dependencies.

## 4. Not read, and surprises

Not read: the bodies of the `PA/` and `PM/` symbols beyond their summaries and the members the
emitter calls (another map covers them); `ExchangeDemos.mist` beyond its structure; book `.md`
diffs beyond `diagnostics.md` and the stat; most book `.cs` diffs (they are regenerated anyway).

Surprises:
- Main's lifetime plan is not ownership-neutral: `LocalLifetimes.Plan`, `LifetimeOwners` and
  `LentValues.Once` on HEAD already call `LocalOwnership.For(root)`, one of the rules the new design
  deletes. Deleting `LocalOwnership` breaks main's drop insertion unless the plan reads the
  annotation instead.
- The old backend calls `OwnershipAnalyzer.*`, `ThisTiers.*` and `LocalOwnership.*` on 24 lines
  (HEAD's backend: 1), and the Flow and `PA/` files it depends on call them far more often. Most are
  syntax and type helpers (`Unwrapped`, `Selected`, `Substructural`, `ReceiverOf`, `IsValue`,
  `DropsReceiver`) living in files the design deletes; they need a neutral home before those files go.
- Several backend-only shortfall decisions live in `ProgramAnalysis`: `LentLocationDecision`,
  `Cells`, `StructLeases.Capped`, `LiftOperands.Uncapturable`. That conflicts with the rule that only
  the ambient provider and emission know the backend language.
- `TupleDeconstructionStatement.LeaseSplit` and `CloneExpression.PendingInto` encode the old
  "clone into a local from a Lease" behaviour, which the new design forbids (design points 8 and the
  deconstruction row). They should not port.
- The old branch never implemented Requirement 21.7's operand spilling or compound expansion, though
  `LiftEmitter` evaluates lift operands at the lift.
- `PendingTasks.Decide` reads `OwnershipFlow.Lease` through `PendingLoans`: a backend lowering
  decided by the abandoned flow rules.
