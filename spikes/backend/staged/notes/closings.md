# Staged closings

## Responsibility of new files

* `Storage/TupleStorage.cs` owns the CLR layout of a pack wider than seven elements, including the constructor nesting required by that layout.
* The `Closings*` directories under `programs/` isolate the execution contracts in the probe table below. Each contains only its Mist source and the manifest that makes it runnable.

## Scope and measurement

Base `2bfe473bc` on `spike/staged-closings`. The measures are fresh runs of the same `AllFeaturesV2` project with `MIST_STAGED_CENSUS` set, followed by `measure.py --top 999`. A row counts bodies where the reason occurred, including those with other reasons. Reaching more declarations changes both denominators. The census stops after stage 4. It cannot establish whole-program success.

| Measure | Before | After |
| --- | ---: | ---: |
| Lowered / reached bodies | 3,047 / 3,189 | 3,147 / 3,264 |
| Refused bodies | 142 | 117 |
| Lowered / reached statements | 10,456 / 12,653 | 10,806 / 12,733 |
| Statements in refused bodies | 2,197 | 1,927 |
| Distinct body reasons | 92 | 60 |
| Declaration refusals | 8 | 0 |
| Check rejections / crashes | 0 / 0 | 0 / 0 |
| Bodies of at least 20 statements lowered / reached | 81 / 110 | 84 / 110 |
| Standard library bodies lowered / reached | 40 / 43 | 40 / 43 |
| Lowered members marked as waiting | 129 | 130 |

The ordinary queue still checks each body before following its references. The census adds roots and continues after named refusals. Neither mode bypasses the check.

## Closing failures

| Reason | Bodies before → after | Result and cause |
| --- | ---: | --- |
| Open argument slot | 2 → 0 | **Brought over.** Construction of a primitive clone has a value argument and no constructor formal. `FlowContent.Construction` reuses `CloneConversions.Wrap` and the operator run, so `LowerNew` sends a bound argument to the declared call. Both `StampableTypes` and `PackedTypes` reach the wrapper. |
| Computed default entry | 1 → 0 | **Brought over.** The bound value of `Person.Retires` is a conversion. Only literals had a lowering. `DefaultValues` retains the entry, and `MemberBody.Initializer` gives the queue a body keyed by the entry and closed owner. The default uses the existing initializer, call and field installation paths. An optional conversion still blocks the containing demo. |
| Property with accessor bodies or on an abstract | 1 → 0 | **Brought over.** A projected value parameter was being sent to ordinary property storage. `FlowContent.ProjectedValue` applies the bare or qualified path with the binder's substitution, including aliases. `BodyContent` exposes the answer for the existing capture and slot read. Real accessor bodies continue through accessor keys. |
| Read of N on GridSized / ISized with unknown arguments | 4 / 2 → 0 / 0 | **Brought over.** A contract has no physical field. `MemberInheritance.Answers` and the abstract roots enumerate readers for runtime slots. `InheritedMembers` binds the reader to the concrete writer and retains the closing. `ReadSlot` uses the declaring contract even through an intermediate abstract. The implementation reads the field carried by that instance. |
| Type stays open after substitution | 9 → 5 | **Partial.** The operator key fell back to an open owner when its own plan had no enclosing instantiation. It now uses the current closing. This closes `Tag.Twice` and both `Chain` operators. `FlowContent.Select` retains the enclosing arguments of a CLR nested type even when the inner declaration has arity zero, closing `ImmutableArray<int>.Builder`. The five remaining bodies are described below. |
| Type parameter | 5 → 5 | **Still refused.** All five are pack projections in the same five bodies. An out-of-range projection has no closed type at the supplied width. |
| Static call on a generic receiver without a closing | 3 → 0 | **Brought over.** Looking only for equality with the directly named declaration missed a constructed base and a clone's origin. `MemberInheritance.StaticReceiver` reuses the inheritance chain and clone substitution. `StaticHolder` supplies the written or current receiver to the door. |
| TypeReferenceExpression | 6 → 0 | **Brought over.** `ClonedTag` carries literal references after substitution. Scalar constants go through `SlotValue`. The four `Typed` cases now get ordered type objects from `FlowContent.Operands` and reuse array allocation and stores. |
| LiftedType | 6 → 0 | **Brought over.** The lifted argument participates in the key. Its expression has the domain as its storage type. Pack elements reuse the type-object constant and reach their own closed declarations. |
| Generic call with an open type argument | 2 → 2 | **Still refused.** `Same<narrowed[1]>` has no second argument type at widths zero and one. See the pattern boundary below. |
| Value parameter N without storage | 3 → 0 | **Brought over.** `RuntimeValues` walks enclosing slots for storage and constructor parameters, then follows the abstract substitution for a default. `ValueClosings` canonicalizes the enclosing construction too. This covers both nested readers and the routed default. |
| Generic member reached through a base | 2 → 0 | **Brought over.** Access in the default needs its selected contract. `ResolveAccessor` supplies the writer's substitution to `ProgramFacts.Resolve`, including when several closings are reachable. This clears `unresolved slot Value` too. |
| Static access without a known closing | 1 → 0 | **Brought over.** `IntCell` uses the same static owner path as calls. `RuntimeValues.ClosingArgument` follows that path before reading a slot, preserving reordered base arguments. |
| Bodyless Count, Label, Set_Label and Tick | 4 → 0 | **Brought over.** Without a writer table a concrete call could queue the abstract declaration. `ProgramFacts.Resolve` asks `QualifiedAnswers.At` at the selected closing, then builds the actual method, getter or setter key. `MethodKey.Qualified` gives naming and visibility the same identity. |

The unknown-reader change also clears `GridGet`, `IResultSlot`, `ITupleSlot`, `IUpdatingMeter` and `SlotMiddle`. Forwarding the dependent arguments to the selected parent constructor closes `SlotDerived<unknown, 2>`. `FlowContent.ImplicitBase` identifies the implicit target, and `LowerChain` and `InstallFields` reuse the existing closing arguments and delegation steps. The parent's constructor installs its own slots. An explicit sibling delegation skips a second installation.

### Pattern boundary

In [PackPatterns.mist](../../../../samples/VariadicSpecialization/PackPatterns.mist), `Parcel.Shape` reads three bindings only under a three-element pattern. Its one-element and two two-element instantiations have no third element. `PackPatterns.Typed` first narrows to `Type[2]` and matches a pair. At widths zero and one the second element does not exist. [Variadics requirement 6](../../../../specs/variadics/requirements.md) makes the narrowing proof local to the successful test. The census continues inspecting bodies past unsupported tuple tests, so these five cases still reach open references. The two width-two `Typed` cases have only the tuple pattern refusal. I left test selection and reachability with the patterns task. I did not manufacture an argument type or look up the enclosing branch.

## Other closings and ownership

* **Apply, brought over.** After substitution the abstract formal expands to two inputs while the implementation still has a fixed head and a packed tail. `MemberInheritance.Answers` reuses `ConformanceAnswers.Method` on the matching original conformance if closed lookup misses a flattened slot. This leaves diagnostic matching unchanged. `ProgramFacts.TuplePack` uses `ValuePack.FlattenedSlot`. `TypeLayout` records both widths and positions. The existing forwarder projects and recollects the arguments using `TupleStorage`.
* **Anonymous values, brought over.** The declaration queue visits field types. Typed operands reuse aggregate evaluation. `ElementComparisons.IsAnonymous` shares the existing equality predicate with the facts door. `Representation` carries names in order, and the printer constructs a native anonymous value with object storage where a type must be spelled. `TreeBuilder` reads its properties reflectively. The small overlap with patterns is a presence check for an unresolved property on an unknown subject, selected by `FlowContent.RuntimeMember`, needed by the sample. General type tests are unchanged.
* **CLR base, brought over.** A CLR parent need not have a Mist member table. `LowerChain` asks for the declaring receiver through the existing chain and queues the supplied constructor signature. The CLR owns its body. `SeparateBodies` also extends the existing cross-body accessibility accounting to nested declarations emitted as separate types.
* **Supplied element release, brought over for end of lifetime.** The queue cannot emit a release routine on a CLR list. `ValueEndings.Action` describes the count and closed element instead. `EndSteps` uses the existing indexed loop and recursive element ending. The counter advances before cleanup. `StepWalk` preserves the loop's completion obligation through rewriting. `TreeBuilder.CompleteLoop` catches per iteration and rethrows after the remaining elements. This follows [standard library requirement 5.17](../../../../specs/standard-library/requirements.md). This work covers ending a list. It does not establish removal, replacement or clearing semantics.
* **Discard, brought over.** `TreeCleanup` retains evaluations. `SourcePrinter` reserves the discard name and emits a discard assignment for expressions such as an indexed read that cannot stand alone as C# statements.
* **Slices, brought over.** `FlowContent.Indexed` omits the measure for absolute bounds with a supplied end. `LowerSlice` saves the receiver and range, then measures when required. `RangeOffset` carries both operands through closure, walking and checking. `TreeBuilder` uses the CLR index offset. A range indexer continues through ordinary access. List slices reuse the same selected calls and the length already observed by the pattern. `SharedPaths` now shares demanded counts across alternatives via `Observations`.
* **Other defaults, brought over in part.** `DefaultValues` recognizes CLR zero storage and recursively describes tuple elements, clearing `DateTime` and `(Boolean, Byte)`. A default containing a nested dependent capture in `ClosingOperations.BodySites` still has no complete construction plan. The existing `DefaultExpression` refusal remains.

## Ownership and state audit

| Concept | Sites and disposition |
| --- | --- |
| Closing a static receiver | **Fixed.** `BodyLowering.Places.StaticHolder` and `RuntimeValues.ClosingArgument` previously picked from the written type independently. Both use `MemberInheritance.StaticReceiver` and its declaring receiver chain. |
| Qualified member identity | **Fixed.** `Representation` and `TreeBuilder` need the same classification to name and expose getter, setter and method implementations. Both read `MethodKey.Qualified`. The choice of implementation stays with `QualifiedAnswers`. |
| CLR tuple arity | **Fixed.** `Representation` and `TreeBuilder.StaticStorage` both needed the same nested rest layout. They share `TupleStorage` with the ordinary and forwarder constructors. |
| Anonymous equality | **Fixed.** `ElementComparisons.OfAnonymous` and `BodyLowering.Expressions.LowerBinary` need the same eligibility predicate. The facts door exposes the extracted predicate. The rule's truth table is unchanged. |
| Shared reads | **Fixed.** `BodyLowering.Operators.Listed` and `BodyLowering.Patterns.Membered` use `BodyLowering.Observations` for first-demand reads. Analysis identifies the shared getter. |
| Slot answering for a table and a direct call | **Listed.** `InheritedMembers.Answers` needs the whole table and `ProgramFacts.Resolve` can run without one. The former uses `ConformanceAnswers` and the latter asks the common `QualifiedAnswers` service for a selected implementation. Both still adapt a selected declaration to a key. |

No mutable field was added. `TreeBuilder.sharedCalls` renames and broadens the existing `cloneCalls` set, populated on construction by that file alone. The same file populates the existing `copiedProperties` and `copiedFields` sets from the same expanded set of bodies. The new loop flag, operation operands, property name, pack shapes and answer records are construction-only. The shared measurement is local to one list lowering. Existing per-body scopes, locals, statement output and declaration queues retain their lifetimes. The tuple definition is immutable. Slot and argument order follows declaration lists, path order and operand positions. The new sets and dictionaries provide membership or lookup only.

The two `STAGES.md` searches produce only `using Mist.ProgramAnalysis.Content;` and no hits respectively. The tracked parent repository has no thread-static, thread-local or async-local field outside the two excluded folders. The pinned Storm submodule separately contains parser-generator string templates for thread-static fields. It has no change here.

## Stop conditions

1. **No missing analysis answer forced a stage decision.** `FlowContent.Indexed` gives the count call before the slice only when required, `ValueEndings.Action` supplies the element duty and `MemberInheritance.Answers` supplies the slot. The emitter translates those answers into calls, loops and keys.
2. **No position rule was required.** The five open projections remain behind unsupported patterns. Bypassing an expression based on which arm contains it would violate the boundary. The same references lower through type objects or slot reads wherever the arguments exist.
3. **No prohibited dependency was required.** The door and state searches above, the receiver-carried values in `ClosingsRuntime` and the evaluation trace of `SliceableTypes` cover the relevant risks. No ambient channel, position table or old-emitter call was added.

## Execution probes

Each row is a manual CLI comparison with separate output and binary directories. The base compiler with tracing at five closing failures refused each new probe with `MIST0736`. A slash separates lines of output after the change.

| Program | First refusal on the base | Output on both pipelines | Invariant |
| --- | --- | --- | --- |
| [ClosingsAnonymous](../programs/ClosingsAnonymous/Program.mist) | `type: AnonymousType (local)` | `11 5 True` | Explicit and inferred members form one equal shape. |
| [ClosingsBase](../programs/ClosingsBase/Program.mist) | `call: static member of a generic type no closing is known for` | `9 7 4 5` | An inherited static call, a named call, a projected constant and a clone's constant use the right owners. |
| [ClosingsDefaults](../programs/ClosingsDefaults/Program.mist) | `computed default entry on Ticket` | `17 31` | A converted default and direct clone construction reach the wrapper. |
| [ClosingsDerived](../programs/ClosingsDerived/Program.mist) | `call: static member of a generic type no closing is known for` | `3 8 8 / 3 11 11` | A base's first slot receives the child's second argument in both constructor and static calls. |
| [ClosingsInterop](../programs/ClosingsInterop/Program.mist) | `base constructor without a layout` | `index / 1` | A supplied generic base takes its constructor argument and an unused indexed read still evaluates its index. |
| [ClosingsPack](../programs/ClosingsPack/Program.mist) | `unfilled slot Read` | `107` | The forwarding method splits the abstract argument pack into a fixed head and a smaller pack. |
| [ClosingsRelease](../programs/ClosingsRelease/Program.mist) | `release of elements in supplied storage List<Entry>` | `12 / 23 / True` | Element 12 throws, element 23 still ends and the exception reaches the caller. |
| [ClosingsRuntime](../programs/ClosingsRuntime/Program.mist) | `read of N on Sized<unknown>` | `4 4 4 / 8 8 8` | An abstract read, an inherited default and a nested type use the receiver value. |
| [ClosingsSlices](../programs/ClosingsSlices/Program.mist) | `expression: IndexExpression` | `1 2 3` | Direct, saved and open ranges read a CLR slice. |
| [ClosingsSlots](../programs/ClosingsSlots/Program.mist) | `access: member of a generic type reached through a base` | `5 5` | A default reads and updates an explicitly implemented property. |
| [ClosingsTypePack](../programs/ClosingsTypePack/Program.mist) | `type: LiftedType (value)` | `Int32 / String` | A nonempty and an empty pack materialize as ordered type arrays. |

## Differences seen during development

* **Fixed.** The first list-slice run read Count twice for two switch arms. The successful trace reads once before `Slice(2, 4)`. The full sample was byte-compared.
* **Fixed.** The first failure-path loop dropped only element 12. The rewriting walk now retains the loop obligation and the probe also prints 23 before reporting the caught exception.
* **Fixed.** A wide pack in `GenericSelfReceivers` needed nested CLR tuple storage once the inherited static call closed. The type and constructor now agree at every group of seven.
* **Fixed.** `SourceList` needed indexed discards and access from separately emitted nested declarations. The generated files use the existing cross-body visibility mechanism.
* **Fixed.** The first full comparison also showed missing page and fault drops at the end of `SourceList`. The release routine reached its backing array but had no action for the occupied slots. `ValueEndings` now uses `OwnedTypes.DroppableArrayElement`, as `MemberWaits` already does. The same element loop takes the array length and the existing optional action skips absent slots. This implements [substructural field discipline 1.8](../../../../specs/substructural-field-discipline/requirements.md).
* **Fixed.** `StampableTypes` first printed `struct.Items=Active,0,0`. Only top-level enums received their declared default. `DefaultValues` now selects recursive fills for stamps after substituting the field types, and `LowerAllocation` uses the same plan as default construction. The result is `struct.Items=Idle,0,0` as required by [packed types 2.5](../../../../specs/packed-types/requirements.md).
* **Kept by scope.** The remaining `bodyless member Clone` entries are derived-copy bodies in `AutomaticClone` and `Ownership`. No declaration was missing a qualified filler there. Copy semantics, value-class conversions, function references and tuple testing remain separate concerns.

### Expected differences inherited from the base

[Wave 1](wave-1.md) and [wave 2](wave-2.md) describe the historical comparisons. These are the eight expected exceptions for this task.

| Probe | Standard → staged | Disposition |
| --- | --- | --- |
| L00 | Conversion reads after → before | Expected, tuple input fixed before conversion |
| L01 | Bump then exception → exception only | Expected, earlier failing initializer |
| L02 | N 0 → N 1 | Expected, value copied on transfer |
| L03 | Formatting reads after → before | Expected, earlier input retained |
| L05 | Tuple getter reads after → before | Expected, saved input |
| L06 | List read after → before | Expected, input saved before Count |
| ConstructorThatThrows | Both throw and exit 134, staged also prints the field drop | Expected, unwind after acquiring the field |
| ArgumentIndexerRef | MIST0626 → `2 / 2` | Expected, staged can lend the indexer argument |

### Other probe differences retained

These have a staged refusal on the base and remain outside the closing work. Each row compares the standard outcome with the retained staged reason. The ordinary failures of the standard compiler and runtime are recorded as observations only.

| Program | Standard | Staged, kept |
| --- | --- | --- |
| AbstractAfterRebind | Runtime binder error, exit 134 | Generic view construction after rebinding |
| ArgumentRefReturnPack | MIST0003, narrower escape scope | No surviving place for reference rebind |
| CallWaitingConstructor | Prints 7 | Wait in constructor |
| CallWaitingExtension | MIST0627 | Local function call |
| CallWaitingPattern | MIST0627 | Local function call |
| CopyOfNestedOwned | Prints rpm 5 | Nontrivial owned copy |
| ReadLentOptional | Prints 11 twice | Lent optional or union storage |
| ReadLentSlot | Prints 1111 | Reference passing on Spin |
| ReadReferenceSlot | Prints 1111 | Reference passing on Change |
| ReadSelfCaptured | Prints 55 | Captured struct storage |
| StructMemberThatWaits | Prints both calls and results | Waiting member uses struct storage |
| WaitInGetter | Prints current=4 | Wait in getter |
| WaitingFunctionToSuppliedCode | Prints both calls and results | Waiting function passed to supplied code |

### Test placement

* Tier 1 uses hand-built slots and storage in `MemberInheritanceTests`, `RuntimeValuesTests`, `ValueEndingTests` and `GenericStorageTests`. They cover the contract reader, enclosing slots with coincident ordinals, list and optional array element release selection and rest layout across two nesting boundaries.
* Tier 2 uses hand-built input in `FlowContentTests` and `DefaultValuesTests`. It checks the count and slice sequence, shared count demand, type-object store order and nonzero defaults within tuples and closed array elements. No new test invokes a compiler or starts a process.

## Verification on `6d95589ab`

The program comparison covered every manifest immediately under `programs/` and `facts/programs/`. All 11 new programs exited successfully with identical stdout. All 164 earlier programs retained their staged exit and stdout, including the exception in `ConstructorThatThrows`. All 29 staged refusals retained their diagnostics. Of the 164, both pipelines passed and printed the same for 127, both reported the same diagnostic for 16, and the two tables above account for the other 21. Four interop programs needed the [WaitReceiver fixture](../facts/CALLS.md). I rebuilt it before comparing those four on both revisions. Those four used the traced base binary. None reached a trace site.

The new census reaches `NestedOwner<unknown>.Node.Grow` under its canonical owner. The qualified `Sized<4>.Size` implementation replaces the extra unqualified `Size` keys for `Single` and `SingleChild`. These three key changes account for all lowered entries in the original census missing by name in the new one.

* **Kept by scope.** The operator on a runtime closing in `ClosingConversions.ByValue` is a user conversion on `SlotConversion<n>`. The field access in `Resources.Wrap` is on the conversion from the stored success projection to an owned result.
* The standard `AllFeaturesV2` run produced 112,314 bytes identical to [the baseline](../../../../samples/__baselines__/AllFeaturesV2.out).
* Under SDK 10.0.113 at background priority on macOS, `dotnet build Mist.slnx` passed with zero warnings and errors and `dotnet format Mist.slnx --verify-no-changes` exited successfully with no diagnostics.
* The unfiltered `dotnet test Mist.slnx` run reused the build. All 39,773 tests passed, comprising 38,459 Mist, 333 CLI, 935 generator and 46 integration tests. The local ledger is `TestResults/ledger/20261227-135555-3-tFf0Ce`.

### Whole samples

The final [samples.sh](../samples.sh) run in `TestResults/staged-samples.eGMgFx` retains all 80 matches in the [starting table](../SAMPLES.md). No executable accepted by both pipelines differs in stdout. No emitted sample failed C# compilation. The library comparison checks build success, with `Testing` checked under `mist test`.

| Scope | Before | After |
| --- | ---: | ---: |
| Original standalone executables matching | 77 / 115 | 84 / 115 |
| All manifests except AllFeaturesV2 matching | 80 / 124 | 88 / 124 |
| Refused | 44 | 36 |

| Project | First refusal on the base | Disposition |
| --- | --- | --- |
| AnonymousTypes | Anonymous local | Fixed |
| DependentTypes | Property on an abstract | Fixed |
| ExplicitClosingImplementations | Bodyless Set_Label | Fixed |
| GenericSelfReceivers | Static call without a closing | Fixed |
| SliceableTypes | IndexExpression | Fixed |
| SourceList | Discard of CsElement | Fixed |
| StampableTypes | Open argument slot | Fixed |
| EfCoreMigrations/App.Data | CLR base without a layout | Fixed, library builds |
| DropSemantics | Release of supplied list elements | Fixed, now stops at local function call |
| NewtypeClones | Static access without a closing | Fixed, now stops at CastExpression |
| VariadicSpecialization | Unfilled Apply | Fixed, now stops at function reference without a matching static signature |

The three newly exposed `MIST0736` reasons above are **kept** for the functions and conversions work. The other 33 refusals retain the same first diagnostic. Both pipelines report the same missing entry point (`MIST0108`) on `ClrRefReadonly`, `Tuples`, `TypeAliases` and `TypeUnions`. For the remaining 29, standard succeeds and staged reports the following unchanged `MIST0736` reasons. Each is **kept** because its first failure is outside this family of closings.

| Projects | Unchanged first refusal |
| --- | --- |
| `AutomaticClone` | `bodyless member Clone` |
| `BitwiseOperators`, `FlowFacts` | `pattern: RegexPattern` |
| `CSharpInteropV2`, `StandardList` | `conversion: closed class to class` |
| `ClrCallContracts`, `EnumObjects` | `conversion: primitive to class` |
| `ClrCatch`, `EfCoreMigrations/App`, `ProofArithmetic`, `ResultFoundation` | `call: local function` |
| `DelegateFuncConversion` | `access: conditional through closed class` |
| `FirstClassFunctions` | `coalescing: over closed class` |
| `LendableComposites` | `parameter: an optional or a union of an owned struct lent as its lender's storage` |
| `OpenUnions` | `newtype conversion with readonly, owned or dependent storage` |
| `Ownership`, `ResourceTransfer` | `pattern: moving an owned scrutinee` |
| `PackedTypes` | `expression: CastExpression` |
| `QualifiedArrayStorage`, `SubstructuralFieldDiscipline` | `expression: AsyncBlockExpression` |
| `RegexLiterals`, `StandardSurface` | `expression: RegexLiteralExpression` |
| `RuntimeDependentValues` | `pattern: type test through a union, a refinement or dependent captures` |
| `SizedSequencePatterns` | `pattern: tuple over a tuple value` |
| `StructuredConcurrency` | `different wait conventions on abstract slot Read` |
| `SwitchExpressions` | `pattern: member outside the supported places` |
| `TopLevelStatements` | `top-level statements or an unresolved entry point` |
| `TuplePatternMatching` | `conversion: tuple to tuple` |
| `VoidType` | `constructor delegation after other steps or inside a guarded region` |
