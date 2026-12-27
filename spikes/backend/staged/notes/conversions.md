# Conversions in the staged emitter

## Responsibilities

* `Data/ValueClosings` owns the storage key. Reuse its instance fields, the existing construction and static argument schedules, and keyed static stores.
* `ProgramAnalysis/Content/ValueConversion.cs` holds the route vocabulary shared across the door. The existing `ValueConversions` selects the route. `ConversionFacts` checks representation limits and `BodyLowering.Expressions` runs it.
* Each new `Conversions*` program is a manual two-pipeline observation of a distinct conversion.
* `BodyLowering.StorageCopies` joins the layout transfers done separately in `WidenStorage` and `CopyStorage`. `CloneConversions` gives field correspondence, clone selection and whether a field is shared.
* `ConversionRouteTests` observes the internal order and guarded paths of composed conversions in hand-built bodies.

## Representation and cost

`Data/ValueClosings.Canonical` gives each declared Mist class a storage key per enclosing key and ordinary type arguments. A dependent value slot has its domain as the key argument, even when the source writes a literal. Packs and supplied definitions keep their existing representation. The key recurses through constructed arguments, optional and other unions, tuples, qualifications and function shapes. A union that loses an alternative is refused. `RuntimeValues.ForwardedContracts` allows the same sharing for a declared abstract whose conformances all pass through dependent class parameters. A type can implement different fixed closings of one abstract. Collapsing those would lose the selected implementation.

`ValueClosings.Fields` supplies the instance fields. The existing constructor and static argument schedule passes the values in parameter order. `MemberTable` and `BodyLowering.Values` reuse implicit constructors and analysis's implicit chain for bases needing hidden parameters. `BodyLowering.Calls` forwards the arguments of written delegations. Static storage keeps its existing per-value key. There is no object adapter. The same object survives assignment, wrapping and recovery. Field reads replace literal specialization. Each instance pays for its slots, construction and static calls pass extra arguments, static storage may need a lookup, and CLR class identity alone cannot answer a test of the value. The minimum needed from tests is an exact singleton interval for a literal slot in `RuntimeValues.Tests`. It uses `SlotReads.Constant` and the existing `TestSlots` path. Patterns over other shapes and open members remain separate work.

## Route and ownership

`ValueConversions.Route` is a query about an already admitted conversion. It does not grant a conversion in the language or change a diagnostic rule. The door checks each destination. `BodyLowering.Expressions.Conversion` keeps equal representations and visits the rest left to right, holding each intermediate before the next step. Explicit casts supply explicitness to that query. The content for a selected member still carries the actual method, substitutions, guard and input schedule.

| Answer | Lowering |
| --- | --- |
| Equal key, Retype | Keep the operation or emit a representation-preserving retype. Refinements use the established underlying type. |
| Widen, Number, Upcast | `ConversionFacts.Kind` projects to the corresponding operation. `TreeBuilder` reuses `Boxed` for object storage, including carriers. |
| EnumValue, EnumCopy, UnitType | Use the existing payload, bits and type-object operations. Checked enum lookup remains in `BodyLowering.Enums`. |
| Storage | `TransferStorage` starts with empty storage, projects the matched fields in layout order, converts their closed values and fills runtime slots. It does not rerun initializers. |
| Clone | `CopyCall` runs the chosen newtype conversion. `CopyStorage` uses intrinsic backing or the same layout transfer. A custom copy runs its declared body. |
| Tuple | `ConvertTuple` takes one snapshot, reuses the pack projection at each index, follows that element's route and constructs in order. |
| Delegate | Construct at the selected callable shape. No new function binding or waiting rules. |
| Absent, Present, Enter, Spread | Use the absent constant, optional wrapper, constituent entry and existing carrier spread respectively. Exact membership precedes a unique admitting alternative. |
| MapPresent, MapUnion | `BodyLowering.Alternatives` saves the input and uses a presence or entry test. Unwrap or Take occurs only on that arm. The opened value follows its own route. Coalescing and conditional access reuse the analysis guard and optional storage for reference receivers. |
| Declared conversion (`MemberRun`) | `BodyLowering.Operators.ConversionCall` uses the same declared call and input schedule as operators. The conditional case uses MapPresent. `ValueArguments` reads captures in schedule order and `RuntimeValues.OperatorCarrier` identifies a source for dependent arguments. Compound writes reuse the call builder. |

`AnalysisHandoff` admits compiler-derived clone bodies. `BodyLowering.StorageCopies` uses the existing flat clone or starts a derived class clone with a memberwise copy to keep the actual class. A struct starts with a value copy. `CloneConversions.Shares` consults clone derivation, and the clone selected for each changing part is called recursively through tuple and optional contents. `ProgramFacts` supplies the field correspondence, clone member, release and subclass answers. Existing release duties and check paths govern the returned value. Nested construction requiring field cleanup and subclass dispatch requiring deeper copies are refused. No guessed release is emitted.

`Representation` supplies the copy helper for a reached derived class clone. `TreeBuilder` indexes transfer places including nested functions and preserves access for custom clone bodies. Private or protected storage needed across generated types becomes internal. Only a field initialized by a generated transfer loses C# readonly protection. Mist binding and analysis still enforce the source rules. This tradeoff is observable through CLR reflection. The representation stage also refuses identical closed overload signatures and by-reference supplied generic arguments requiring nullable value storage where the runtime operation cannot use it.

## State and duplicate responsibilities

No new mutable field. `ValueClosings` receives an immutable set from `ProgramFacts` at program creation. The transfer marker on `Data/Operands.MemberPlace` is init-only. The transfer index in `TreeBuilder` is immutable after construction. Builders and temporary lists are local. Binding scope and emission continue through the existing scope and writer. Source slot order, receiver-chain order, tuple indices and union constituent order drive output. Sets and dictionaries used for decisions are queried by membership or key.

* Fixed — old `WidenStorage` in StorageCopies and `CopyStorage` in Operators now share `TransferStorage`.
* Fixed — numeric and enum extraction decisions in Expressions and Enums now use ValueConversions. Intrinsic unwrapping in Operators also enters Conversion.
* Fixed — declared call inputs in Operators and compound writes in Writes share the operator call builder. Method capture scheduling in Values serves both invocations and casts.
* Fixed — optional payload mapping for lifted calls and routes shares MapPresent. Tuple projection for packs, conversion and deep copy uses Projection.
* Listed — successful pattern extraction still has its own `Along` in Optionals. It consumes a proven pattern path. Changing pattern decisions belongs to the patterns branch.

## Census

I built `samples/AllFeaturesV2` with `MIST_STAGED_CENSUS` and measured the TSV with `measure.py` at the supplied base `2bfe473bc` and after the change. A lowered body can reach further types and members. The denominators therefore change.

| Measurement | Base | After |
| --- | ---: | ---: |
| Bodies lowered / reached | 3,047 / 3,189 | 3,151 / 3,255 |
| Refused bodies | 142 | 104 |
| Statements lowered / reached | 10,456 / 12,653 | 10,943 / 12,707 |
| Refusal kinds | 92 | 56 |
| Check findings / crashes | 0 / 0 | 0 / 0 |
| Lowered members marked waiting | 129 | 131 |

The table tracks each old refusal by enclosing type and member. **Whole** is the number of those bodies that now lower completely. One body may contribute to several rows. The census records distinct reasons per body, so when another conversion is still refused it cannot identify the individual site. I mark those groups partial conservatively. Clearing a conversion does not claim support for a whole enclosing construct.

| Old row | Whole | Result and limit |
| --- | ---: | --- |
| Closed class to closed class | 7/15 | Partly. Shared value slots preserve identity. Two bodies still lack a route, including the optional ancestor read. |
| Closed struct to closed struct | 6/11 | Partly. Slot widening and matching fields work. Two bodies also need narrowed optional reads. |
| CastExpression | 3/4 | Partly. Numeric, enum and selected member paths work. Packed encoding and decoding remain. |
| Tuple to tuple | 2/3 | Brought over. Each component follows a route. An enclosing pattern can still refuse. |
| Closed struct to optional | 0/4 | Partly. Storage then Present works in ConversionsStorage. Narrowed reads and other blockers remain. |
| Closed abstract to closed abstract | 0/4 | Partly. Forwarded contracts share storage. Fixed or multiple implementations may require a distinct view. |
| Closed class to class | 5/5 | Brought over via ordinary upcasts and boxing. |
| Closed class to union | 0/3 | Brought over for admitted constituents. Other body blockers remain. |
| Closed abstract to optional | 0/3 | Partly. Present works over a representable contract. One body still needs a conversion. |
| Closed class to optional | 1/3 | Brought over using the same slot key inside the optional. |
| Conversion without a declared body | 0/1 | Not brought over. The intrinsically supplied regex conversion has no declared implementation to call. |
| Closed abstract to union | 0/2 | Brought over for admitted entries. Both enclosing bodies still refuse elsewhere. |
| Closed struct to union | 0/2 | Brought over through closed storage and entry. Both bodies have further blockers. |
| Primitive to class | 5/5 | Brought over via object storage. |
| Class to closed abstract | 0/3 | Partly. Exact substituted conformances work. Fixed implementations cannot in general supply a runtime abstract view. |
| Type parameter to unknown | 0/5 | Partly. Object conversion is available on supported input. Unclosed members remain outside scope. |
| Closed class to closed abstract | 1/2 | Brought over for substituted contracts. The other body retains a separate refusal. |
| Newtype conversion with incompatible storage | 1/2 | Brought over for these fields. Identical declarations with different substitutions convert at each field. The other body needs a static closing. |
| Union to union | 1/2 | Brought over via exact spread or guarded mapping. An enclosing operation still refuses. |
| Newtype conversion with readonly, owned or dependent storage | 8/8 | Brought over for the reached storage layouts. See cleanup limits above. |
| Bodyless member Clone | 4/4 | Brought over via compiler-derived bodies, including nested copy and independent drops in AutomaticClone. |
| Coalescing over closed class | 1/1 | Brought over by guarded reference reads. |
| Conditional access through closed class | 0/1 | Brought over. The enclosing body still needs function support. |
| Built-in operator over a non-primitive | 0/2 | Not brought over for anonymous or packed values. Their representations and operators remain outside the routes available here. |
| AnonymousType to unknown | 0/1 | Partly. Object route available, anonymous storage unsupported. |
| LiftedType to primitive / unknown | 0/1 each | Partly. Slot reads work for stored values. The cloned literal initializer still lacks a route and type-reference lowering. |
| Class to class / tuple to class | 1/1 each | Brought over through object storage. |
| Function to class / union | 0/1 each | Partly. Compatible signatures enter the route. Function lowering remains separate. |
| Optional to closed class / struct | 0/1 each | Not brought over for narrower assigned types after coalescing. A stored base payload alone cannot justify extracting a more specific value. |
| Optional to optional | 0/1 | Brought over via MapPresent. Other blockers remain. |
| Struct to closed abstract | 0/1 | Not brought over for the fixed implementation needing a runtime view. |
| Struct to optional | 1/1 | Brought over via Present. |

Only two conversion messages remain in the census. `conversion: analysis gives no route` covers ten bodies (279 statements). They are `PackedTypes.Program.RunDemo` and nine in `RuntimeDependentValues` — `ClonedTag.Initialize_Value`, `ClosingComposition.Ancestors`, `ClosingComposition.NarrowedOptionalCopy`, `ClosingContracts.Tests`, `ClosingDefaults.StructDefaults`, `ClosingEntries.ClassAncestorEntries`, `ClosingEntries.NestedAllocations`, `GridPatterns.Getters` and `S.Abstracts`. `conversion: declared step without a body` covers `RegexLiterals.Program.RunDemo` (87 statements). Pattern diagnostics still describe their tests.

## Small programs

I ran both CLI modes separately and compared exit codes and raw stdout. All five exited 0 in both modes.

| Program | Observation | Lines in order |
| --- | --- | --- |
| ConversionsIdentity | Writes through literal and unknown aliases, then a runtime closing seen through a literal view only at 5. At 8 the view fails. | `6 / 42 / 50 / 51 / 51 / 6 / 42 / 10` |
| ConversionsDeclared | Declared casts forward a literal or captured slot in both directions. | `11 13` |
| ConversionsStorage | A wider optional retains a struct snapshot. Readonly newtype storage round-trips through a lifted conversion. | `5 7 8 / 12` |
| ConversionsRoutes | One tuple producer, positional widening and boxing, and both paths of a lifted conversion and spread. | `read / (7, ok) / True / 3 / False / 99` |
| ConversionsClone | Mutating nested owned and optional parts keeps the originals independent. | `2 7 / 3 9` |

## Differential observations

I compared all 164 existing manifests in `programs` and `facts/programs` with both base pipelines and reran staged after the change. All 134 prior staged successes preserve stdout and exit status, the deliberate throw preserves stdout and exit 134, and 28 refusals preserve their diagnostics. Only CopyOfNestedOwned changes, from refusal to matching success. Including the five new programs, 133 match with exit 0, seven succeed with the expected differences, one deliberately throws, 16 have identical refusals, and 12 have differing refusal outcomes.

Four receiver probes initially lacked WaitReceiver.dll (MIST0072). I built the shared fixture per [CALLS.md](../facts/CALLS.md) and reran both modes with a scratch build of the supplied base and the changed compiler. The two controls retain MIST0209 and MIST0210. CallWaitingPattern and CallWaitingExtension retain their respective MIST0627 and MIST0736 differences. No missing fixture results are counted.

### Expected on the supplied branch

The eight exceptions from [wave 1](wave-1.md) remain expected. `L00` saves the tuple input before conversion, `L01` stops at the earlier throwing initializer, `L02` copies on transfer, `L03` saves the input before formatting, `L05` saves it before the abstract getter and `L06` before Count. `ConstructorThatThrows` releases the acquired handle and both processes throw with exit 134. `ArgumentIndexerRef` prints `2 / 2` on staged while standard reports MIST0626.

### Fixed during the work

* `ConversionsIdentity` — the class key lost its literal specialization. The old literal test would then compare equal CLR classes even at 8. An exact interval reads the stored slot before binding.
* `AdhocRefinementConstraints` — forwarding base constructor arguments restores inherited values for the common class representation.
* `ExplicitClosingImplementations` — merging every abstract would collapse distinct implementations. Restricting sharing to forwarded slots restores its existing bodyless accessor refusal.
* `CallsConversions` — an intermediate copy index missed a private field used by a custom clone body. Including the custom body's accesses restores `7 4 5`.
* `CopyOfNestedOwned` — the derived clone now copies the changing part. Both print `rpm 5`.
* `OpenUnions` — after storage transfer succeeded, the two overloads at `Lifted<int>` both became `Take(int?)` in C#. Representation now refuses identical closed signatures with MIST0736. Distinguishing the methods is closings work.
* `EnumObjects` — opening the boxing route exposed different serialization and a supplied generic operation rejecting nullable value storage by reference at runtime. The staged build refuses that unsupported representation before emitting C#. No serialization policy was added.

### Kept limits

These inherited probe differences retain the reasons in [wave 2](wave-2.md). `CallWaitingExtension` and `CallWaitingPattern` reach local functions while standard rejects the accessor. `ReadLentOptional`, `ReadLentSlot` and `ReadReferenceSlot` require lending or reference slots. `ReadSelfCaptured` captures struct storage. `StructMemberThatWaits`, `WaitInGetter`, `WaitingFunctionToSuppliedCode` and `CallWaitingConstructor` require unsupported waits. `AbstractAfterRebind` needs a generic view and standard throws. `ArgumentRefReturnPack` needs a surviving place and standard emits an escape-scope error. All twelve produce MIST0736 on staged.

## Stopping results

1. **No required language decision in a stage.** Routes, slot carriers, field pairs, subtype dispatch limits and clone selection come through Facts. A missing path remains an explicit refusal. No diagnostic rule uses the new answers.
2. **No surrounding-construct rule.** The same Conversion routine consumes a value and destination. The proof of presence comes from an existing guard. The optional ancestor and narrowed struct cases above are deliberately left without a guessed downcast.
3. **No forbidden mechanism.** Slots travel with objects and calls. There is no ambient store for conversions, position table or dependency on the old emitter. The two STAGES searches return only the Content import and no forbidden references respectively. Searching tracked Source outside Emitter and Lowering finds only the existing string naming AsyncLocal in `TreeBuilder.Contexts`, which builds a type reference in the output tree. No compiler field uses it.

## Whole samples

The comparison uses `samples.sh` on all 124 manifests outside AllFeaturesV2, including library and Testing checks. All 80 existing matches remain. The original standalone set improves from 77/115 to 80/115. Across all manifests the result improves from 80/124 to **83/124**, with 41 refusals, no differing runs and no C# compilation failures. Of the original 44 refusals, 34 keep the same message, seven advance to a new refusal and three run. All seven changed messages were conversion-family cases. Both Testing runs passed five tests.

| Sample | Classification | Observation |
| --- | --- | --- |
| AutomaticClone | Fixed | All six sections match, including nested mutations, concrete class identity through a base reference and closing sockets 8 then 7. |
| ClrCallContracts | Fixed | The object route permits the supplied call contracts to run. |
| TuplePatternMatching | Fixed | Converting the tuple lets the existing pattern support run the whole sample. |
| CSharpInteropV2, DelegateFuncConversion | Kept | The closing and conditional access refusals clear. Both reach local function calls. |
| FirstClassFunctions | Kept | Coalescing clears. A discarded binary expression remains. |
| StandardList | Kept | The class conversion clears. Releasing elements in supplied list storage remains. |
| PackedTypes | Kept | Analysis has no route for packed representations. |
| OpenUnions, EnumObjects | Kept | Named representation refusals replace the old conversion failures. See the intermediate failures above. |

The following unchanged differences are **expected** for this task. [The original sample table](../SAMPLES.md) gives the full diagnostic for each.

| Samples | Existing reason |
| --- | --- |
| AnonymousTypes | Anonymous local storage |
| BitwiseOperators, FlowFacts | Regex pattern |
| ClrCatch, EfCoreMigrations/App, ProofArithmetic, ResultFoundation | Local function |
| DependentTypes, ExplicitClosingImplementations | Accessor or bodyless setter |
| DropSemantics | Supplied collection release |
| EfCoreMigrations/App.Data | Base constructor layout |
| GenericSelfReceivers, NewtypeClones | Static member without a closing |
| LendableComposites | Lending an owned struct in composite storage |
| Ownership, ResourceTransfer | Moving a scrutinee |
| QualifiedArrayStorage, SubstructuralFieldDiscipline | Async block |
| RegexLiterals, StandardSurface | Regex literal |
| RuntimeDependentValues, SizedSequencePatterns, SwitchExpressions | Dependent, tuple or member pattern |
| SliceableTypes, SourceList | Index expression or discarded element |
| StampableTypes, VariadicSpecialization | Open argument or unfilled slot |
| StructuredConcurrency | Wait conventions |
| TopLevelStatements | Entry point |
| VoidType | Constructor delegation |

`ClrRefReadonly`, `Tuples`, `TypeAliases` and `TypeUnions` share the no-entry-point error MIST0108 on both pipelines. They count as refused. Testing compares pass results because its runner includes paths and timings.

## Validation

.NET SDK 10.0.113 on macOS, background priority, polling file watcher. Standard AllFeaturesV2 printed the baseline byte for byte (3,863 lines, 112,314 bytes). Without the census switch staged reports MIST0736 for a tuple pattern. Two census files were byte-identical. The five new programs, CallsConversions and CopyOfNestedOwned produced identical output trees across two staged runs (24 C# files). Intermediate runs that overlapped replacing a scratch compiler assembly were discarded and rerun using an isolated copy.

Tier 1 covers route admission, ordering, refusal, slot identity and literal tests. Tier 2 checks the order of lowering and that an absent optional cannot read its payload. All new inputs are built by hand. The focused ledger `20261227-134136-1-QJV0jt` passed 317 tests. The full solution ledger `20261227-134155-2-x77Ye8` passed 39,772 tests with zero failures. The initial format check requested explicit parentheses and removal of an unused import. Both changes are mechanical. The full format verification passed after those edits.

The final `dotnet build Mist.slnx` at `7abe4e7d5` completed with zero warnings and errors. I reran the solution through the ledger on those binaries. `TestResults/ledger/20261227-135943-3-nA3Lce` records 39,772 passes, no failures and no missing assemblies. Standard output and the full staged census also compared byte for byte with the baseline and the earlier successful measurement, respectively. Only this report changed after that build.
