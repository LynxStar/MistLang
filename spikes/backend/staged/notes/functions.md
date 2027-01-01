# Functions, waits and lending

## New file responsibilities

* `Tree/TreeBuilder.Loans.cs` expands a lent composite into its discriminated value and the addresses of its mutable alternatives. Existing carrier construction stores values only.
* `Cleanup/ConstructorDelegation.cs` gives pre-delegation steps an execution site when C# needs the constructor call in an initializer. Temporary folding still decides which reads can move.

## What changed

The base is `2bfe473bc`. The five diagnostic texts in the brief all disappear. A census row counts every body carrying that reason, even if it has another one. The sample scan reports only the first failure of the entire project.

| Before | Bodies / statements | Outcome at step building |
| --- | ---: | --- |
| `call: local function` | 8 / 59 | Brought over. Seven bodies lower. `DelegateFuncConversion.Program.RunDemo` still needs conditional access and a function conversion. The eight sites were supplied calls, including intrinsic exception association. |
| `parameter: an optional or a union of an owned struct lent as its lender's storage` | 6 / 41 | Brought over. All six lower. Both member injection and a whole carrier preserve the original mutable storage. |
| `function reference without a matching static signature` | 2 / 40 | Brought over for both causes. `ResidualShapes.RunDemo` lowers, including its additional argument-adaptation refusal. `ClosingOperations.BodySites` still needs a closed conversion, default and tuple deconstruction. |
| `expression: AsyncBlockExpression` | 2 / 37 | Brought over. Both lower. `QualifiedArrayStorage` still requires array element cleanup and `SubstructuralFieldDiscipline` reaches an owned pattern. |
| `catch without a fixed function signature` | 1 / 27 | Brought over. `ClrCatch.Boundaries.RunDemo` uses an ordinary CLR delegate signature. |

### Programs refused at the base

Each started with `MIST0736`. All eight now exit successfully.

| Program | Old refusal | Result and status |
| --- | --- | --- |
| CopyOfNestedOwned | Nontrivial storage at transfer | Brought over, `rpm 5`. The stronger copy probe writes through the copy and reads the original. |
| ReadLentOptional | Composite lender | Brought over, `spun: 11 / after: 11`. |
| ReadLentSlot | Passing on abstract Spin | Brought over, `slot: 1111`. |
| ReadReferenceSlot | Passing on abstract Change | Brought over, `slot: 1111`. |
| ReadSelfCaptured | Captured struct receiver | Brought over, `captured: 55`. |
| StructMemberThatWaits | Waiting struct receiver | Brought over, kept by spec. Both run Slow with 5, 7 and 3. Staged prints `left=5 right=7 mine=3`, standard prints `left=5 right=0 mine=3`. |
| WaitInGetter | Waiting Current getter | Brought over, `current=4`. |
| WaitingFunctionToSuppliedCode | Waiting callback to For | Brought over, `Slow(5) ran / got 5 / Slow(4) ran / got 4 / done`. |

[Ownership v3, requirements 7.2 and 21.4](../../../../specs/ownership-v3/requirements.md) require a struct receiver to be lent in place. The switch selects `ledger.Right` after the first write. Its location survives the call, and the synchronous member completes the task before writing the field. Losing the second write would violate that requirement.

### New manual comparisons

| Under `programs/` | Staged stdout in order | Compared to standard |
| --- | --- | --- |
| FunctionsAsync | `7` | Matches, captured block and explicit await |
| FunctionsCapture | `15 16 15` | Matches, a runtime argument is saved separately at each formation |
| FunctionsCatch | `delegate=True` | Matches, Predicate invocation inside the catch |
| FunctionsCopy | `9 0` | Matches, nested owned object isolated |
| FunctionsDelegation | `first / 7 / body` | Matches, effect precedes base construction and runs once |
| FunctionsEntry | `top 7 0` | Matches, implicit args and falling off the end |
| FunctionsLoans | `4 / 6 / 1 2 / 1 2 2 6` | Matches, optional forwarding through an abstract, ref total, stored union and member injection |
| FunctionsLocal | `local / 8` | Matches, a local closes over the enclosing generic argument and calls a contextual method |
| FunctionsReferences | `2 2` | Matches, inferred and explicit variadic method groups |
| FunctionsWait | `2 3 1 1 / 4` | Kept. Standard reports `MIST0627` for the struct accessor. Exercises two fillers, shared self, the getter and a supplied callback. |

### Limits

* Local declarations are partial. The shared parser rejects `int Add(int n) with int delta { return n + delta; }` with `MIST0123`. The rule at `Grammar/Mist.storm:543` has no such clause. The shared binder rejects `T Echo<T>(T value) { return value; }` with `MIST0370` and `ref int Pick(ref int value) { return ref value; }` with `MIST0369`. See [local functions requirement 3.8](../../../../specs/local-functions/requirements.md) and `LocalFunctionBinder.Signature` and `Refused`. The backend uses the shared context reader and ref-result spelling for bound declarations. An open local closing is still refused. No new source syntax or change to a rule.
* Constructor delegation is partial. The prelude can run inside the first value argument if the remainder does not need its temporaries. A guard spanning delegation stays refused. In `try { base(...); ... } finally { End(); }`, moving the call ahead of the guard would omit cleanup if base throws. C# requires the initializer before the body. The guard test covers this refusal. A receiver, wait, stack-only capture, by-reference first argument or shared prelude local also has a named refusal. `VoidType` passes the delegation and encounters `discard of CsMember`.
* Implicit waits on a struct or in a getter block the invoking thread. The callback bridge also completes synchronously. A custom single-thread synchronization context could deadlock if the work requires that thread. Explicit async signatures with live stack references, waiting constructors and stack-only receiver captures remain outside this support. The shared struct capture is copied back in a finally. It does not establish a continuing reference to the caller after return.
* Derived copies cover ordinary owned classes with writable nested storage and no drop obligation. Cyclic expansion, lifted copies, readonly replacement and structural copies requiring owned field adaptation can still be refused. An explicit derived clone with nontrivial components retains its declaration route.

## Ownership of the changes

| Question | Answer and reuse |
| --- | --- |
| Supplied or local? | `FlowContent.Invocation` retains the selected member. `BodyLowering.Calls` uses the local target only for a bound local body. Supplied extensions go through `ExtensionCarriers.Supplied`, `BodyLowering.Extensions`, the normal schedule and `Acquire` for a by-reference receiver. |
| What runs later? | `FlowActivation` supplies the nested body. `BodyLowering.Deferred` reuses `Function`, capture discovery, `Start` and task storage. Local declarations use the same context reader as methods. `SourcePrinter.ResultPrefix` supplies the ref spelling for both. |
| Which inputs and when? | `FlowContent.Forwarding` in `FlowInputs.cs` uses `DelegateShape` and `ValuePack.SlotOf`. `BodyLowering.Attempts` saves dependent values at formation with the call's `ValueArguments`, then uses `CollectPack` on activation. |
| What is protected by catch? | Analysis reuses `DelegateShape.Of`, the bound adapter and `ClrCatch.IsKeyTable`. The function and arguments are saved before `TreeBuilder.Attempts` protects the invocation and any promised task completion. Association stores the original exception on the identity key itself. `ValueClosings` supplies its field to the declaration table. |
| Who waits? | `MemberWaits` supplies the answer via `WaitFacts`, including the caught callable. Stage 4 still inserts suspensions. `BodyLifetimes.UsedTask` is shared by the release analysis and the door, so reading, watching or forwarding work does not add a second end-of-scope wait. Storage cleanup uses `ValueEnding.Await`. |
| How does a wait fit C#? | `Representation` records external, async and blocking conventions. `WaitSafety` checks suspension lifetimes for true suspensions and surveys nested functions independently. `TreeBuilder` passes the convention down blocks. `TaskStorage.Complete` is shared by synchronous getters, struct members, abstract forwarders and supplied callbacks. `MemberBlock` reuses capture discovery and the local index to share a struct receiver with its closures and restore it on every exit. |
| Where is the loan? | `FlowContent.Passing`, `LentParts` and `Located` use `LendingConvention` and the source place. The door exposes those answers. The pattern subject carries the matching loan through `StepScope`. A proved arm binds a scoped alias by the existing rebind step. An ordinary unqualified binding with no release duty keeps value semantics. No new pattern test or conversion rule. |
| How does the call carry it? | Signatures and abstract forwarders share transport. `TreeBuilder.Loans` supplies ordered addresses from the caller's place, optional payload, boxed union or incoming loans. An inactive alternative carries a null reference which the corresponding failed test cannot open. `CsLocal.Expanded` gives the same order to declarations and forwarders. `CsReference` owns missing references and unboxing. |
| Which parts are copied? | `CloneCalls.Components` uses instance storage order, closing substitution, clone derivation and existing field clone selection. `ProgramFacts.CloneParts` supplies this to `BodyLowering.Operators`. After operand evaluation the copy starts with the memberwise operation, then replaces each mutable component with its own copy. The existing copy access and layout code supplies storage. |
| Where do initializer steps run? | `ConstructorDelegation.Place` runs after `TemporaryFolding`. It moves a self-contained prefix into an immediately invoked argument factory, using the same `FunctionStorage.Run` as catch. Tree walking checks captures and shared temporaries. |
| What starts a top-level program? | `ProgramFacts.Entry` uses the selected compilation unit. `MemberBody.Entry` supplies a static host and the bound body and arguments. Representation's existing unique-name allocator names the host. The entry scope supplies exit code zero for bare returns and fallthrough. Nested functions clear that flag. |

### State, order and duplicate homes

The only new mutable compiler collection field is `ValueClosings.exceptions` in `Data/ValueClosings.cs`. Only `ExceptionSlot` in that file mutates it, once per key type on first request from `Steps/BodyLowering.Attempts.cs`. `Declarations/CloseDeclarations.cs` requests the table through `WithAssociations` in declaration order. No output depends on dictionary enumeration. The generated identity key's instance field is written by the lowered association operation and read through the same place. It is program storage.

All other new data members are immutable or init-only. Bindings and receiver aliases use the existing local indexes. Scope follows arguments and nested output still goes through `StatementWriter`. Alternative order follows the constituents, forwarded inputs follow the signature and nested copy order follows instance storage. No new ambient state.

| Duplicate concern | Resolution |
| --- | --- |
| `BodyLifetimes.Local` and `MemberWaits.Releases` classifying a used task | Fixed in `BodyLifetimes.UsedTask`. |
| `FlowContent.Invocation` and function signature lookup treating delegates differently | Fixed by using `DelegateShape` for the caught operation too. |
| Local and ordinary result syntax in `SourcePrinter` | Fixed in `ResultPrefix`. |
| Null addresses in `SourcePrinter` and `TreeBuilder.Loans` | Fixed in `CsReference.Missing`. |
| Argument factories in `TreeBuilder.Attempts` and `ConstructorDelegation` | Fixed in `FunctionStorage.Run`. |
| Extra parameters in `SourcePrinter.Parameters` and `TreeBuilder.Forward` | Fixed in `CsLocal.Expanded`. |

### Stopping results

1. **No language decision stranded in a stage.** Supplied operation identity, forwarding and lent components are analysis answers. The existing grammar and binding refusals stand.
2. **No surrounding-expression rule.** Formation, activation, loan transfer and suspension travel with their content or scope. A constructor initializer is placed by walking its explicit delegation step after folding. The unsupported guard still refuses by name.
3. **No prohibited mechanism.** The two searches in [STAGES](../STAGES.md) return only `using Mist.ProgramAnalysis.Content;` outside the door and no old imports or thread-static references. The field search over Source outside the old Emitter and Lowering directories finds no thread-static, thread-local or async-local compiler field. Text hits in Storm's parser generator and its test describe generated parser code. The existing `TreeBuilder.Contexts` string describes a runtime type in emitted programs.

## Measurements

Both censuses use `MIST_STAGED_CENSUS` with the staged build of `samples/AllFeaturesV2` and [measure.py](../measure.py). These counts measure body building. A reached body can still be part of a project that cannot be printed.

| Measure | Base | Functions |
| --- | ---: | ---: |
| Reached bodies | 3,189 | 3,215 |
| Lowered bodies | 3,047 | 3,087 |
| Refused bodies | 142 | 128 |
| Distinct body refusals | 92 | 85 |
| Reached statements | 12,653 | 12,693 |
| Lowered statements | 10,456 | 10,635 |
| Refused statements | 2,197 | 2,058 |
| Declaration refusals | 8 | 8 |
| Members marked waiting | 129 | 144 |
| Check findings / crashes | 0 / 0 | 0 / 0 |

Matching the multiset of lowered rows by owner, member, origin and statement count loses none and adds 40. No new body refusal text appears. Along with the five rows in the brief, the old argument adaptation and used-task refusals disappear. Reach grows as a successfully lowered call makes more members reachable. The existing `BodyCheck.Lower` remains the single path for the closing queue, including its nested-body checks.

### Program comparisons

The manual run covered all 164 existing manifests under `programs/` and `facts/programs/` on both pipelines at the base, then all 174 on both pipelines after the changes. The local CLR receiver fixture was built for the programs that reference it. Comparisons included exit status, stdout and stderr, normalizing only the scratch directory name.

* Standard retained all 164 results. Staged retained all 134 earlier successes, the intentional throw and all 19 remaining refusals. Exactly ten earlier staged refusals became successes, the eight requested probes and two waiting accessor probes.
* Across the 174 final comparisons, 143 exit zero and print identically. Eleven exit zero on staged with a documented difference. One deliberately throws on both. Sixteen have identical diagnostics and three retain different failure outcomes on the two pipelines.

### Differences and discoveries

| Cases | Disposition |
| --- | --- |
| L00, L03, L05, L06 | Expected, unchanged. The conversion, formatting, tuple getter and list count cases retain the earlier read on staged. |
| L01 | Expected, unchanged. The first failing initializer prevents the bump. |
| L02 | Expected, unchanged. The property pattern sees the value copied at transfer. |
| ConstructorThatThrows | Expected, unchanged. Exit 134 on both. Staged also drops Handle(60). |
| ArgumentIndexerRef | Expected, unchanged. Staged prints two 2s. Standard reports MIST0626. See [wave 1](wave-1.md) for these eight. |
| StructMemberThatWaits | Kept by ownership requirement 21.4, as explained above. |
| CallWaitingExtension, CallWaitingPattern | Kept, both print `wait / 7`. Standard reports MIST0627 for an extension accessor and a property pattern respectively. No new pattern implementation. |
| FunctionsWait | Kept, standard's MIST0627 accessor limit above. |
| AbstractAfterRebind, ArgumentRefReturnPack | Expected existing limits. Staged still refuses an unknown generic view and a rebind without a surviving place. Standard still fails at runtime on the former and in generated C# on the latter. |
| CallWaitingConstructor | Expected existing limit. Standard runs, staged still refuses a wait in the constructor of Checkpoint. |
| ClrCatch | Fixed. A trial run printed the result but waited on a used cancelled task again at scope exit. The comparison includes exit status. |
| ProofArithmetic | Fixed internal failure after admitting supplied calls. A missing closed operator signature now yields MIST0736 for Int32.op_Multiply. |
| QualifiedArrayStorage | Fixed silent loss of cleanup by refusing emission. After async blocks lowered, a trial missed `drop 2` and `drop 0`, among other releases. A release carries the element duty from `OwnedTypes.DroppableArrayElement` through step rewriting and the C# tree. The printer refuses the unimplemented array operation. See [substructural field discipline 1.8](../../../../specs/substructural-field-discipline/requirements.md). |
| SourceList, StandardList | Fixed diagnostic precedence. A trial rejecting the element duty during step building masked the earlier project diagnostic for SourceList. Final probes retain `discard of CsElement` and `conversion: closed class to class` respectively. |
| AutomaticClone | Fixed diagnostic precedence. Applying implicit transfer expansion to explicit complex derived calls hid the existing `bodyless member Clone` refusal. It is restored. |

### Whole samples

[The sample comparison script](../samples.sh) runs both pipelines over every manifest except the orchestrator. The final scan gives **84 matches, 40 refusals, zero differences and zero C# compilation failures**, up from 80 matches and 44 refusals. The original 115-program subset in [wave 2](wave-2.md) goes from 77 to 81 matches. Comparing every row with [the base table](../SAMPLES.md) preserves all 80 matches and every unrelated refusal message. The library and test projects have no change in outcome.

| Project now matching | Previous first refusal |
| --- | --- |
| ClrCatch | Call classified as a local function |
| LendableComposites | Optional or union lent as storage |
| StructuredConcurrency | Different wait conventions on slot Read |
| TopLevelStatements | Top-level entry |

The other six projects whose first refusal concerned this work reach later limits. EfCoreMigrations/App reaches a base constructor without a layout. ProofArithmetic needs the missing multiply signature. QualifiedArrayStorage needs element release. ResultFoundation and SubstructuralFieldDiscipline reach moving an owned scrutinee. VoidType reaches a discarded member read. Each is a named MIST0736.

### Verification

Used .NET SDK 10.0.113 under macOS background priority. Standard `AllFeaturesV2` reproduced `samples/__baselines__/AllFeaturesV2.out` twice, 3,863 lines and 112,314 bytes with empty stderr. The two final census files compared byte for byte. Neither the old emitter nor any file in `ProgramAnalysis/Rules` changed.

* `dotnet build Mist.slnx` succeeded with zero warnings and zero errors. `dotnet format Mist.slnx --verify-no-changes` exited zero after correcting import order, parentheses and local type inference.
* The initial full ledger `TestResults/ledger/20261227-133754-1-EGaWDF` reported three assertions requiring obsolete refusals, the ref and lent slot cases and the optional loan case. They now check the admitted signatures and transport.
* `TestResults/ledger/20261227-134958-2-xLZTnS` ran the full `dotnet test Mist.slnx` via the ledger against the solution build. All 39,767 tests passed across the four assemblies. No failures or missing results.
* Tier 1 uses hand-built inputs for constituent ordering and exclusions, abstract slot closure, lender transport and constructor prelude placement. Tier 2 covers middle-pack forwarding through flow content and propagation of the synchronous convention through a cleanup. The new programs are manual inputs. No new automated test invokes a compiler.
