# Staged emission decisions and member order

The historical comparison below starts at `1a22691a9945380b14158926748663ba24448028`.
All source paths here are relative to the staged backend unless qualified.

| Decision | Owner |
| --- | --- |
| Destination conversion | `Steps/BodyLowering.Expressions.cs` has one `Conversion`. `Entering` lowers the expression at its scheduled read. `Converted` supplies a copy of the available operand and holds the result. |
| Place parts | `Data/StepWalk.WalkParts` visits the operand before its children and offers an exit action. The role distinguishes a holder from a value such as an index. The check extends liveness through a payload proof after visiting its optional. Closure records fields on entry and the static owner after the keys. |
| Structured steps | `Data/StepWalk.Walk` owns the child order for blocks, branches, loops, protected regions and releases. `Statements` flattens, `Visit` supplies the position in the enclosing block and `Rewrite` builds new blocks. The index carries a guard, cleanup status and loop reads. Loop exit extends liveness for outer reads. Wait rewriting starts a fresh walk at each function and asks for that function's wait answer. |
| Small integers | `Storage/CSharpTree.cs` defines `CsCast.Narrows`. Tree construction uses it for arithmetic and the cast exposes `Wrap` to printing. After folding, a constant wrapping cast prints with `unchecked`. A checked cast stays checked. |
| Member order | `Data/MethodKey.DeclarationOrder` gives the source position of methods and accessors. Stable sorting preserves first reach for closings of the same declaration. Field storage keeps its layout order. Generated groups follow the declared methods. |

## Tail audit

The [join](tail.md) compares all three source branches. These rows cover
the shared decisions in declarations, steps, the check, facts, storage,
wait analysis and safety, tree construction, cleanup and printing. The
order audit and earlier shared decisions below still apply.

| Shared decision | Owner and consumers |
| --- | --- |
| Host for a body on a primitive | `CloseDeclarations` registers a companion for the primitive owner. `Representation` assigns its name, and `TreeBuilder` supplies an explicit receiver when needed. This covers the overloaded family in ProofArithmetic and the single operator in ResultFoundation. The separate operator-only host is gone. |
| Allocation through an unknown view | `TypeClasses.IsView` serves reach and construction. `ReachViewSlot` revisits earlier slots on first allocation. `ClosedType.Bodyless` supplies signature creation, collision checking and concrete member printing. `InstanceType` picks the name for allocation, defaults and the implementation. |
| Value closing and identity | `RuntimeValues` supplies fixed contracts, domains, witnesses and slot tests. `ValueClosings` chooses the storage key. `FlowContent.Entry` keeps the selected callable entry when two alternatives use one layout. `SameParameters` checks for erased overload collisions before names reach calls and forwarders. |
| Packed storage | `PackedFacts` projects the analyzed shape into `PackedRegionLayout`. `Pieces` splits both reads and writes at byte boundaries. Component access, nested writes, equality and numeric casts use the same leaves. |
| Result and reference lifetime | `ValueAction.Wrap` covers implicit construction and explicit factories. `BodyLoans` extends a temporary through its payload binding. `RefLocalScopes` judges storage survival, including a suffix after an empty pack. The staged driver reports the resulting escape. |
| Checked arithmetic and intrinsic members | `OperatorBinder.CheckedName` serves the binder and the checked clone action. `ProgramFacts.Backing` identifies the field for conversions and supplied calls. `Target` projects methods, getters and indexers. |
| Ownership of supplied storage | `ReleaseDuties.Receiving` records retained formals on the key. Both the check and lowering read that request. `ValueEndings.Collection` describes list storage for mutation and exit. Calls, method groups and setters use the same mutation steps. |
| Quoted functions | `QueriedLambdas.Of` selects quotation. The run chooses the projection and passes the bit to `MakeFunction`. Stage 4 preserves it. `TemporaryFolding` folds, `TreeCleanup` checks admission and `SourcePrinter` scopes names. |
| Native enum or wrapper | `TypeLayout.Native` drives layout and exchange bridge selection. `SuppliedTypes.ArrayCursor` likewise selects nested cursor storage and its stack-only classification. |
| Task-returning delegate | `Representation.Function` returns the chosen storage after resolving aliases. Indirect calls, caught calls, supplied callbacks and retyping all read it. The latter two share `Callback`. `TaskStorage.Complete` owns synchronous completion, including constructors. |
| Local functions used as values | `IsLocalFunction` identifies a local declaration for calls and references. `LowerReference` shares forwarding between local and static values. A direct local invocation still names the declaration. |

Two pairs of readers need different data. `WaitFacts` reports whether the
particular operation suspends, while `FunctionStorage` describes the
delegate shared by all sources of the same shape. A synchronous body can
use a task-returning delegate. Similarly, a view needs its full interface
slot list for forwarding, while the concrete implementation needs only
the remaining bodyless slots. The two lists share the same slot records.

## Wave three audit

| Shared question | Present owner and callers |
| --- | --- |
| How does a value enter a slot? | `ValueConversions.Route` chooses steps, including nominal delegate adaptation for equal Mist signatures. `ConversionFacts` checks admission. `Conversion` serves operators, arguments, optional fallback, tuple parts and declared casts. |
| Which storage changes? | `CloneConversions` gives correspondence and `StorageCopies` builds transfers, also for nested derived clones. `SeparateBodies` supplies the generated access survey. `MemberInheritance.StaticReceiver` finds the declaring closing for static places and inherited value reads. |
| Where does a value argument live? | `ValueClosings.Canonical` chooses class and forwarded contract keys, including the declared domain. `RuntimeValues.Argument` resolves an inherited slot. A fixed argument can be read directly. `NarrowedPayload` gives reads and places one optional payload type. |
| What does a pattern evaluate? | `SharedPaths` and the list schedule select observations. `Observed` holds the first demanded getter or count across alternatives. `FlowContent.TupleField` resolves named and positional fields. `AggregateInputs` saves ordered parts and `MatchParts` matches either source. |
| How is a pack formed? | `LowerArray` follows the flow schedule for arrays. `PackArray` materializes saved operands. `TupleStorage` owns CLR rest nesting for types, constructors and static storage. `CollectPack` includes Mist extension methods. |
| Who initializes or releases storage? | `ImplicitChains.Of` selects the implicit constructor. Construction phases control installation. `ProgramFacts.Default` also supplies replacement after take. `ValueEnding.Elements` drives the element loop. `BodyLifetimes.UsedTask` prevents a second wait. |
| How are calls and waits represented? | `MethodKey.Qualified` serves naming and access. `CsLocal.Expanded` gives one loan order for declarations and forwarders. `TaskStorage.Complete` supplies synchronous completion for callbacks, getters and struct members. |
| Who owns memoization? | `FlowGraphs` carries program identity and compound expansions. Each consumer receives its graph explicitly. See [caches](caches.md). |

### Remaining related paths

| Sites | Why both remain |
| --- | --- |
| `ValueConversions.Probes` and `RuntimeValues.Tests` | A literal length is a type fact. A captured interval needs a body reading. Both project along the same path and use the array length operation. |
| `InheritedMembers.Answers` and `ProgramFacts.Resolve` | Each adapts an answer to a key. The table uses conformance answers across slots. A direct call can resolve the qualified declaration before the table exists. |
| `Along` and `Conversion` | Pattern extraction consumes an already proved narrowing. Assignment asks for a new route and can construct storage. |
| `PlaceParts.Map` and `StepWalk.WalkParts` | Rebuilding a chosen place preserves its selector. Inspecting reads visits the selector and all alternatives. |
| `StepWalk.DirectOperands`, closure and shape checks | The latter two need types, argument modes and address requirements interleaved with operands. The direct read order alone lacks those data. |

## Where the conversion paths differed

### Integer literals and negation

```mist
public struct Acc
{
    public int N;
    public static Acc operator +(Acc x, sbyte y) { x.N = x.N + y; return x; }
}

public class Program
{
    public static void Main()
    {
        sbyte positive = 7;
        sbyte negative = -2;
        var a = new Acc();
        a += 7;
        a += -2;
        Console.WriteLine($"{positive} {negative} {a.N}");
    }
}
```

The initializers used the expression path. The operator took its already
evaluated right operand through the type-only route, which has no general
`int` to `sbyte` conversion. The starting staged run stopped with
`MIST0736: The staged pipeline cannot emit conversion: primitive to primitive.`
Both pipelines now print `7 -2 5`. Keep the expression path's numeric cast
on either input. The operand retains the literal or negation that produced
it even when the enclosing operation is the compound assignment.

[Compound assignment, 8.1–2](../../../../specs/flow-sensitive-refinement-inference/requirements.md#requirement-8-compound-assignment-and-increment)
requires the selected operator and one evaluation of the target.
`Assignability.Judge` admits fitting constants through
`ConstantConversion.Fits`. For ordinary widening and refinements,
`ValueConversions.Direct` supplies `Widen` or `Retype`. For example,
`ZeroOrPositiveInt n = 4;` retains its explicit numeric cast. Only asking
whether the literal fits a narrower type would lose that cast.

### Storage widening without a source site

```mist
public struct Cell<N:int> where N >= 0
{
    public int Count;
    public int Size() { return N; }
}

public class Program
{
    public static void Main()
    {
        Cell<4> first = new Cell<4>();
        first.Count = 7;
        Cell<unknown> second = first;
        first.Count = 9;
        Console.WriteLine($"{second.Size()} {second.Count} {first.Count}");
    }
}
```

[CallsStorage](../programs/CallsStorage/Program.mist) prints `4 7 9` on both
revisions. Keep the expression path's storage copy. The operand path used
to skip it when the conversion site was null. A missing site is an internal
input and cannot be requested by Mist syntax. This example demonstrates
the required copy, including installation of the slot value. It does not
claim a source-level failure on the starting revision.
`CloneConversions.WidensStorage` takes only the two types.
[Runtime dependent values, Requirements 2 and 7](../../../../specs/runtime-dependent-values/requirements.md)
require the wider closing to admit the literal and the read to keep its value.

A second probe exercises an element already in hand. Replacing the last
three statements after `first.Count = 7;` with the following loop prints
`4 7` on staged and standard.

```mist
var list = [first];
foreach (Cell<unknown> item in list)
{
    Console.WriteLine($"{item.Size()} {item.Count}");
}
```

### Backing types and timing

[CallsOperators](../programs/CallsOperators/Program.mist) uses
`public type Age = new int;`, `long wide = b;` and `a + 3`. It prints
`4 4 True 6` on both revisions. The expression path selected the intrinsic
copy from the supplied source type. The operand path looked up the backing
again on the operand. Keep the supplied source type throughout, as
`CloneConversions.ToSource` and [newtypes 2.4](../../../../specs/newtypes/requirements.md)
specify. No distinct source result was found for this difference.

An identity conversion leaves the operation in hand. For a route, only
intermediate conversions need temporaries before returning the final
operation. The expression caller can bind that operation directly. The
operand caller holds it once. The same rule covers optional mapping, where
holding a copy just returns the mapped value. These were differences in
materialization with no separate language decision.

## Order audit

| Site | Order used |
| --- | --- |
| `Steps/BodyLowering.Closed` and `BodyLowering.Lower` | The local map has insertion order. `ReachOrder` records types, calls and fields at first occurrence, using a set only for membership. This orders the references sent to the queue. |
| `Declarations/CloseDeclarations` and `CloseDeclarations.Views` | First reach orders types, including those passed to representation for naming. The ordered declaration map supplies the final list, existing conformers, views and concrete implementations of each view slot. |
| `Storage/Representation.Choose`, `TypeLayout.ForwardersFor` and `ViewForwarders` | An ordered lookup groups closed slots by structural owner. Both forwarder paths read that sequence and use the signature map only for lookup. Generic slots use first reach within the declaration. View slots follow source order. |
| `Tree/TreeBuilder.FileOf` | Methods are built in reach order before ordering the resulting members, so context cell numbers stay fixed. The view interface uses the same declaration key as its forwarders. |
| `Tree/TreeBuilder.Build` | Carrier files use ordinal order of their unique names. The names themselves are allocated as representation reaches the types. |
| `Facts/WaitFacts` | Readings reach wait analysis in closed member order. The resulting sets answer membership questions. |
| `Check/BodyPaths.Index` and `BodyPaths.Check` | Presence proofs, duties and yielded locals retain registration order. Loop reads update independent last-use positions. Path-state sets represent alternatives for checking and allocate no emitted names or numbers. |

The remaining dictionaries and sets supply lookups, membership, counts or
deduplication of ordered inputs. `SourcePrinter` sorts imports by ordinal
qualified name before printing. The import set reserves all those names.
`StagedCensus` already sorts refusal reasons ordinally.

## Other shared decisions

| Places | Disposition |
| --- | --- |
| `Safety/WaitSafety.Parts`, `Check/BodyPaths.Steps.Read`, `Check/BodyShape.Operand` | Fixed. All use the same place walk, including chosen places. Local extraction is in `StepWalk.LocalOf`. |
| `Steps/BodyLowering.Closed`, `Check/BodyShape.Block`, `Safety/WaitSafety.Visit` | Fixed. All use the structured walk. Shape checks choose the loop and cleanup context. Wait safety computes the following reads for each block. |
| `Check/BodyShape.Closed` and `Steps/BodyLowering.Closed.CheckClosed` | Fixed. `TypeClasses.IsOpen` owns the shared predicate. The check reports a finding and lowering can refuse. |
| `Steps/BodyLowering.Expressions` and `Steps/BodyLowering.Operators` | Fixed. The same `Unwrapped` helper builds the intrinsic copy call. |
| `Data/PlaceParts.Map` and `Data/StepWalk.WalkParts` | Listed. Snapshotting and slotting rebuild a place and intentionally leave an already chosen place intact. The read walk must visit its selector and every candidate. |
| `Data/StepWalk.DirectOperands`, `Steps/BodyLowering.Closed` and `Check/BodyShape.Operation` | Listed. Closure interleaves receiver, target types and arguments. Shape checks additionally need passing modes and location requirements. A list of operands alone loses that information. |

## Historical verification before wave three

The captures used SDK 10.0.113, macOS background priority and fresh
output directories at the same paths for both revisions. Each executable
used `run` and each library used `build`. All 289 exit statuses, stdout
streams, stderr streams and emitted path sets matched, including every
refusal and the exception in `ConstructorThatThrows`.

| Inputs | Exit 0 | Exit 1 | Exit 134 | Staged C# files | Order changes |
| --- | ---: | ---: | ---: | ---: | ---: |
| 125 programs | 116 | 8 | 1 | 343 | 145 |
| 39 fact programs | 18 | 21 | 0 | 30 | 8 |
| 125 sample manifests | 80 | 45 | 0 | 649 | 229 |

Of 1,022 files, 640 were byte-identical. For the remaining 382, the
comparison retained the header, closing brace and each entire member,
including its attributes, body and whitespace. The multisets matched.
No conversion changed the emitted bytes in this corpus. The additional
`Acc` probe above went from refusal to emitted numeric conversions.
The separate staged `mist test samples/Testing` run passed five tests
on each revision with identical emitted C# and stderr. Restore and test
durations in the runner output varied.

Ten separate staged processes per sample gave identical exit status,
stdout, stderr and file bytes, including each project file.

| Sample | Files per run | Result |
| --- | ---: | --- |
| StructuredContext | 32 | `OpenKeyReader` forwards `Get__18` then `Get__19`. This order also happened to occur in the captured starting run. |
| UnknownType | 4 | `MyList__1` forwards `Size`, `Add(string)`, then `GetAt`, in declaration order. |
| AllFeaturesV2 | 0 | Exit 1 with `MIST0736: The staged pipeline cannot emit conversion: tuple to tuple.` |

The AllFeaturesV2 census matched all 9,721 lines byte for byte. Of 3,189
bodies, 3,047 lowered and 142 were refused. None crashed or failed the
check. Standard AllFeaturesV2 exited 0 with empty stderr and printed
the 112,314-byte baseline. All 248 standard C# files matched.

The stage boundary searches in [STAGES.md](../STAGES.md) returned only
`using Mist.ProgramAnalysis.Content;` outside Facts and no old backend
imports or thread-static declarations. The Tier 1 layout test supplies
signatures in reverse and verifies ordered generic forwarding and target
pairing. The existing ref-struct case supplies an empty slot lookup.

The solution built with zero warnings and zero errors.
`dotnet format Mist.slnx --verify-no-changes` exited 0. The full run at
`TestResults/ledger/20261227-130805-1-xERyUL` passed all 39,764 tests
with no skips. The corpus comparison used `09c4d563e`. After the final
style edit to infer a local variable's type, the rebuilt compiler
reproduced both AllFeaturesV2 runs, the census, StructuredContext,
UnknownType, CallsStorage, CallsOperators, ChosenPlaceAcrossWait,
ReadLentStruct and the WaitInGetter refusal.

<details>
<summary>Files with a different member order from the captured build</summary>

Each cell lists the file names under the project's output directory with
the common `.g.cs` suffix omitted. A forwarder file can match a particular
starting run by chance.

### `programs`

| Project | Files |
| --- | --- |
| `ArrayFactory` | `ArrayFactory.Program` |
| `ArraySizes` | `ArraySizes.Program` |
| `ArraySlots` | `ArraySlots.Cell__1` `ArraySlots.Program` |
| `ArrayStamp` | `ArrayStamp.Program` |
| `ArrayViews` | `ArrayViews.Window` |
| `CallsBits` | `CallsBits.Program` |
| `CallsConversions` | `CallsConversions.Cash` `CallsConversions.Lion` `CallsConversions.Money` `CallsConversions.Puma` |
| `CallsFunctions` | `CallsFunctions.Program` |
| `CallsPacks` | `CallsPacks.Program` |
| `CallsRefs` | `CallsRefs.Program` |
| `CaptureInArgument` | `CaptureInArgument.Program` |
| `CarrierThenWrite` | `CarrierThenWrite.Program` `CarrierThenWrite.Source` |
| `ChosenPlaceAcrossWait` | `ChosenPlaceAcrossWait.Program` |
| `CleanupThatWaits` | `CleanupThatWaits.Program` `CleanupThatWaits.TaskBox` |
| `ClosingRoutedCalls` | `RuntimeDependentValues.CaptureSource` `RuntimeDependentValues.ClosingRoutedCalls` `RuntimeDependentValues.GridCell__1` `RuntimeDependentValues.RoutedCallSource` `RuntimeDependentValues.RoutedReader` |
| `ConstructionStates` | `ConstructionStates.Handle` `ConstructionStates.Token` |
| `ConstructorThatThrows` | `ConstructorThatThrows.Handle` |
| `ContextsArray` | `ContextsArray.Program` |
| `ContextsConstruction` | `ContextsConstruction.Pair__3` `ContextsConstruction.Program` `ContextsConstruction.Ring__1` `ContextsConstruction.Tag__2` |
| `ContextsKeys` | `ContextsKeys.Program` |
| `ContextsNested` | `ContextsNested.Program` |
| `ContextsOrder` | `ContextsOrder.Box__1` `ContextsOrder.Source` |
| `ContextsRelease` | `ContextsRelease.Program` `ContextsRelease.Token` |
| `ContextsStatics` | `ContextsStatics.Counter__1` `ContextsStatics.Program` |
| `ContextsTest` | `ContextsTest.Program` |
| `CopiesAtCalls` | `CopiesAtCalls.Box` `CopiesAtCalls.Engine` `CopiesAtCalls.Handle` `CopiesAtCalls.Holder` `CopiesAtCalls.Program` |
| `DeclaredCopies` | `DeclaredCopies.Box__1` `DeclaredCopies.Other` |
| `DeclaredExtensions` | `DeclaredExtensions.MeterExtensions_Program_0` |
| `DeclaredInheritance` | `DeclaredInheritance.Middle` `DeclaredInheritance.Root__1` |
| `DeclaredOperators` | `DeclaredOperators.Number` |
| `DeclaredSlots` | `DeclaredSlots.Value` |
| `DropSemanticsSections` | `DropSemanticsSections.AuthToken` `DropSemanticsSections.FileHandle` `DropSemanticsSections.SharedResource` |
| `EnumComparisons` | `EnumComparisons.Program` |
| `EnumOptional` | `EnumOptional.Program` |
| `EnumPayloads` | `EnumPayloads.Program` |
| `EnumPlain` | `EnumPlain.Program` |
| `FoldControlEagerParts` | `FoldControlEagerParts.Log` `FoldControlEagerParts.Program` |
| `FoldControlLazyArguments` | `FoldControlLazyArguments.Program` |
| `FoldControlLoopTests` | `FoldControlLoopTests.Log` `FoldControlLoopTests.Program` |
| `FoldControlObservedSwitch` | `FoldControlObservedSwitch.Probe` `FoldControlObservedSwitch.Program` |
| `FoldControlThrowBetween` | `FoldControlThrowBetween.Program` |
| `FoldOwnedAwaitedReads` | `FoldOwnedAwaitedReads.Program` |
| `FoldOwnedCarrierBetweenSwaps` | `FoldOwnedCarrierBetweenSwaps.Program` `FoldOwnedCarrierBetweenSwaps.Source` |
| `FoldOwnedCopyBetweenCalls` | `FoldOwnedCopyBetweenCalls.Box` `FoldOwnedCopyBetweenCalls.Program` |
| `FoldOwnedDelegationSwapped` | `FoldOwnedDelegationSwapped.Counter` `FoldOwnedDelegationSwapped.Slot` |
| `FoldStructElementIndex` | `FoldStructElementIndex.Program` |
| `FoldStructFieldHolder` | `FoldStructFieldHolder.Program` |
| `FoldStructInheritedBump` | `FoldStructInheritedBump.Leaf` `FoldStructInheritedBump.Program` `FoldStructInheritedBump.Root` |
| `FoldStructReceiverCopy` | `FoldStructReceiverCopy.Program` `FoldStructReceiverCopy.Tally` |
| `FoldStructSelfArgument` | `FoldStructSelfArgument.Program` `FoldStructSelfArgument.Tally` |
| `FoldWriteAlias` | `FoldWriteAlias.Program` |
| `FoldWriteShortCircuit` | `FoldWriteShortCircuit.Program` |
| `FoldWriteStruct` | `FoldWriteStruct.Program` |
| `GenericsClosed` | `GenericsClosed.Program` `GenericsClosed.Scores` |
| `GenericsConstraints` | `GenericsConstraints.Program` `GenericsConstraints.Tag` |
| `GenericsContracts` | `GenericsContracts.Ticket` |
| `GenericsDefaults` | `GenericsDefaults.Program` |
| `GenericsOwnership` | `GenericsOwnership.Token` |
| `IndexerOffset` | `IndexerOffset.Program` |
| `IndexerOrder` | `IndexerOrder.Program` |
| `InheritedDefault` | `L22b.Leaf` `L22b.Root` |
| `Joined2LocalContext` | `Joined2LocalContext.Program` |
| `Joined2ResultList` | `Joined2ResultList.Program` |
| `Joined2RuntimeDefault` | `Joined2RuntimeDefault.Program` |
| `Joined2UnionSpread` | `Joined2UnionSpread.Program` |
| `L00` | `L00.Program` `L00.Runner` |
| `L01` | `L01.Program` |
| `L02` | `L02.Box` `L02.Program` |
| `L03` | `L03.Probe` `L03.Program` |
| `L05` | `L05.Probe` `L05.Program` |
| `L06` | `L06.Program` |
| `OwnedTypes` | `OwnedTypes.Car` `OwnedTypes.Engine` `OwnedTypes.Garage` `OwnedTypes.Vec2` |
| `PlacesAcrossWaits` | `PlacesAcrossWaits.Program` |
| `PropertyContract` | `PropertyContract.Program` |
| `PropertyInitializer` | `PropertyInitializer.Entry` `PropertyInitializer.Program` |
| `PropertyStorage` | `PropertyStorage.Meter` |
| `ReadLentStruct` | `ReadLentStruct.Gauge` `ReadLentStruct.Program` |
| `ReadOtherKinds` | `ReadOtherKinds.Program` `ReadOtherKinds.Tally` |
| `ReadStructSelf` | `ReadStructSelf.Program` `ReadStructSelf.Tally` |
| `ReadStructSelfSubject` | `ReadStructSelfSubject.Pair` `ReadStructSelfSubject.Program` |
| `ReadSwapHolder` | `ReadSwapHolder.Program` |
| `ReferenceInArgument` | `ReferenceInArgument.Program` |
| `SessionFromStorage` | `SessionFromStorage.Handle` `SessionFromStorage.Session` |
| `StoreInArgument` | `StoreInArgument.Program` |
| `UnionsCases` | `UnionsCases.Program` |
| `UnionsEndings` | `UnionsEndings.Program` `UnionsEndings.Receipt` `UnionsEndings.Ticket` |
| `UnionsHeld` | `UnionsHeld.Program` |
| `UnionsResults` | `UnionsResults.Program` |
| `UnionsStorage` | `UnionsStorage.Counter` |
| `UnionsTests` | `UnionsTests.Program` |
| `UnionsTypes` | `UnionsTypes.Program` |
| `UnionsUnit` | `UnionsUnit.Program` |

### `facts/programs`

| Project | Files |
| --- | --- |
| `ArgumentContextPackSuffix` | `ArgumentContextPackSuffix.Program` |
| `ArgumentFrozenPackSuffix` | `ArgumentFrozenPackSuffix.Program` |
| `ArgumentPackControl` | `ArgumentPackControl.Program` |
| `CallSwitchObservation` | `CallSwitchObservation.Program` |
| `CompoundReceiverAlias` | `CompoundReceiverAlias.Cell` |
| `PackRefTail` | `PackRefTail.Program` |
| `RefReturn` | `RefReturn.Cell` |
| `ReturnedPackTail` | `ReturnedPackTail.Cell` |

### `samples`

| Project | Files |
| --- | --- |
| `AbstractTypes` | `AbstractTypes.Person` `AbstractTypes.Program` `AbstractTypes.Robot` |
| `AdhocRefinementConstraints` | `AdhocRefinementConstraints.Bounded` `AdhocRefinementConstraints.DisplayWidget` `AdhocRefinementConstraints.Program` `AdhocRefinementConstraints.SafeList` |
| `ArityOverloads` | `ArityOverloads.Wrapper` |
| `ArrayBoundsFlowAnalysis` | `ArrayBoundsFlowAnalysis.BoundedBuffer` `ArrayBoundsFlowAnalysis.Program` |
| `ArrayLiterals` | `ArrayLiterals.Program` |
| `AsOperator` | `AsOperator.Program` |
| `AssemblyTypeProvider` | `AssemblyTypeProvider.Program` |
| `AssociatedTypes` | `AssociatedTypes.Boxed__17` `AssociatedTypes.Boxed__20` `AssociatedTypes.Converted__23` `AssociatedTypes.Converted__25` `AssociatedTypes.Input__2` `AssociatedTypes.Labelled__29` `AssociatedTypes.Labelled__31` `AssociatedTypes.Mapped__7` `AssociatedTypes.Mapped__9` `AssociatedTypes.Output__1` `AssociatedTypes.Output__27` `AssociatedTypes.Program` `AssociatedTypes.State__5` `AssociatedTypes.Value__11` |
| `AsyncDropChaining` | `AsyncDropChaining.Countdown` `AsyncDropChaining.DropChainBox` `AsyncDropChaining.ResourceHandle` |
| `Attributes` | `Attributes.Program` `Attributes.Settings` |
| `CSharpReferences/App` | `Lib.Widget` |
| `CSharpReferences/Lib` | `Lib.Widget` |
| `CallableInference` | `CallableInference.Api` `CallableInference.Box__2` `CallableInference.Program` |
| `CastOperators` | `CastOperators.Celsius` `CastOperators.Fahrenheit` `CastOperators.Kelvin` `CastOperators.Measurement` `CastOperators.Program` `CastOperators.Weight` |
| `Classes` | `Classes.Color` `Classes.Counter` `Classes.Point` `Classes.Program` |
| `ClosedOperators` | `ClosedOperators.Money` `ClosedOperators.Program` |
| `ClrFlags` | `ClrFlags.MarkAttribute` `ClrFlags.Vault` |
| `ClrRefInterop` | `ClrRefInterop.Program` |
| `ClrSlotFilling` | `ClrSlotFilling.Program` |
| `CompoundAssignment` | `CompoundAssignment.Counter` |
| `ConstructorConstraintSignatures` | `ConstructorConstraintSignatures.Program` |
| `DefaultKeyword` | `DefaultKeyword.Bare` `DefaultKeyword.Container` `DefaultKeyword.Declared` `DefaultKeyword.Derived` `DefaultKeyword.Gauge` `DefaultKeyword.Log` `DefaultKeyword.Mark` `DefaultKeyword.Settings` |
| `DefiniteAssignment` | `DefiniteAssignment.Label` |
| `DependentTypeRefinementConstraints` | `DependentTypeRefinementConstraints.Program` `DependentTypeRefinementConstraints.SizedCollection__1` |
| `DisposableDropInterop` | `DisposableDropInterop.MistResource` |
| `EnumReadonlyRestriction` | `EnumReadonlyRestriction.Color` `EnumReadonlyRestriction.Coordinate` |
| `EnumTypeArguments` | `EnumTypeArguments.Program` `EnumTypeArguments.Report` |
| `Enums` | `Enums.Animal` `Enums.Label` `Enums.Program` `Enums.SimpleMessage` `Enums.Vec2` |
| `ExtensionMethodBinding` | `ExtensionMethodBinding.Program` |
| `ExtensionMethods` | `ExtensionMethods.Program` |
| `FullAccessibilityModel` | `FullAccessibilityModel.Frozen` `FullAccessibilityModel.Ledger` `FullAccessibilityModel.Program` `FullAccessibilityModel.Shape` `FullAccessibilityModel.Square` `FullAccessibilityModel.UnitVector` |
| `GenericAbstractMembers` | `GenericAbstractMembers.DeepMappedWidget` `GenericAbstractMembers.DualMappedWidget` `GenericAbstractMembers.IntHolder` `GenericAbstractMembers.Program` `GenericAbstractMembers.SingleMappedWidget` `GenericAbstractMembers.Wrapper__10` |
| `GenericConstraints` | `GenericConstraints.Animal` `GenericConstraints.DerivedContainer__14` `GenericConstraints.OrderableInt` `GenericConstraints.Program` `GenericConstraints.Widget` |
| `GenericExtensionMethods` | `GenericExtensionMethods.Program` |
| `GenericOptionals` | `GenericOptionals.Program` |
| `GenericTypes` | `GenericTypes.GenericBox__1` `GenericTypes.GenericBox__3` |
| `GlobalUsings` | `GlobalUsings.Models.Product` `GlobalUsings.Services.Formatter` |
| `HelloMist` | `HelloMist.Color` `HelloMist.Point` `HelloMist.Program` |
| `Inheritance` | `Inheritance.Animal` `Inheritance.Dog` `Inheritance.GuideDog` `Inheritance.Program` |
| `InheritedGenericMembers` | `InheritedGenericMembers.Renamed__3` |
| `Iterators` | `Iterators.CountSequence` `Iterators.Enumerator__1` `Iterators.Enumerator__2` `Iterators.Program` `Iterators.Words` |
| `LocalFunctions` | `LocalFunctions.Program` |
| `NamedAllocationElements` | `NamedAllocationElements.Program` |
| `Namespaces` | `Namespaces.AppConfig` `Namespaces.Models.Game.GameState` `Namespaces.Models.Item` `Namespaces.Models.Player` |
| `NestedGenericTypes` | `NestedGenericTypes.Wrapper__1` |
| `NestedScoping` | `NestedScoping.ContainerStruct` `NestedScoping.Factory` `NestedScoping.Inventory` `NestedScoping.Item__3` `NestedScoping.Move__9` `NestedScoping.Program` |
| `Newtypes` | `Newtypes.Actor` `Newtypes.Entity` `Newtypes.Point` `Newtypes.Position` `Newtypes.Program` |
| `OperatorOverloads` | `OperatorOverloads.Money` `OperatorOverloads.Program` `OperatorOverloads.Vec2` |
| `OptionalTypeParameters` | `OptionalTypeParameters.Program` |
| `OptionalTypes` | `OptionalTypes.Inner` `OptionalTypes.Outer` `OptionalTypes.Program` |
| `OverloadedIndexers` | `OverloadedIndexers.Ledger` `OverloadedIndexers.Program` `OverloadedIndexers.Roster` |
| `Overloading` | `Overloading.Printer` `Overloading.Program` |
| `PatternMatching` | `PatternMatching.Circle` `PatternMatching.Program` `PatternMatching.Rectangle` `PatternMatching.Shape` |
| `Primitives` | `Primitives.Program` |
| `Properties` | `Properties.AccessorModifiers` `Properties.AutoProps` `Properties.BlockAccessors` `Properties.ComputedProps` `Properties.ExpressionBodied` `Properties.FieldKeyword` `Properties.IndexerDemo` `Properties.InitAccessors` `Properties.LabeledItem` `Properties.MixedAccessors` `Properties.StaticProps` |
| `PropertyInitializers` | `PropertyInitializers.Box__1` `PropertyInitializers.Box__2` `PropertyInitializers.Config` `PropertyInitializers.Data` `PropertyInitializers.MixedProps` `PropertyInitializers.MyStruct` `PropertyInitializers.Point` `PropertyInitializers.Record` |
| `Purity` | `Purity.Counter` `Purity.Money` `Purity.Program` `Purity.Ruler` |
| `RangesAndIndices` | `RangesAndIndices.Program` |
| `ReadonlyContexts` | `ReadonlyContexts.AllocDemo` `ReadonlyContexts.AutoGetterDemo` `ReadonlyContexts.CustomAccessorDemo` `ReadonlyContexts.Document` `ReadonlyContexts.ImmutablePoint` `ReadonlyContexts.ImmutableVec` `ReadonlyContexts.InferenceDemo` `ReadonlyContexts.PrivilegeRemovalDemo` `ReadonlyContexts.ReadonlyBlockDemo` `ReadonlyContexts.ReadonlyCtorDemo` `ReadonlyContexts.ReadonlyFieldDemo` `ReadonlyContexts.ReadonlyMethodDemo` `ReadonlyContexts.ReadonlyParamDemo` |
| `ReadonlyLocals` | `ReadonlyLocals.Configured` `ReadonlyLocals.Holder` |
| `RefParameters` | `RefParameters.Container` `RefParameters.Point` `RefParameters.Program` |
| `RefStructs` | `RefStructs.IntPair` `RefStructs.NestedRefStruct` `RefStructs.Program` |
| `RefinementTypes` | `RefinementTypes.Interval` `RefinementTypes.Person` `RefinementTypes.Program` |
| `ShapeAbstracts` | `ShapeAbstracts.Circle` `ShapeAbstracts.IResizable` `ShapeAbstracts.IShape` `ShapeAbstracts.Program` `ShapeAbstracts.Rectangle` |
| `StackOnlyTypes` | `StackOnlyTypes.Program` |
| `StormAnonymousGroups` | `StormAnonymousGroups.Program` |
| `StructInheritance` | `StructInheritance.Amount` `StructInheritance.ColorPoint3D` `StructInheritance.ExtendedContainer__2` `StructInheritance.Point` `StructInheritance.Point3D` `StructInheritance.Program` |
| `StructuredContext` | `StructuredContext.Consumers` `StructuredContext.Generics` |
| `TargetTypedNew` | `TargetTypedNew.Point` `TargetTypedNew.Program` `TargetTypedNew.Shape` `TargetTypedNew.Tag` `TargetTypedNew.Wrapper` |
| `TypeArgumentInference` | `TypeArgumentInference.Program` |
| `TypeValues` | `TypeValues.Gadget` `TypeValues.Program` |
| `UnknownReadonlySemantics` | `UnknownReadonlySemantics.GenericHelper__4` `UnknownReadonlySemantics.MyList__2` `UnknownReadonlySemantics.MyList__3` `UnknownReadonlySemantics.Program` |
| `UnknownType` | `UnknownType.MyList__1` `UnknownType.MyList__2` `UnknownType.Program` |
| `Variadics` | `Variadics.Program` |
| `VoidValueLiteral` | `VoidValueLiteral.Program` |

</details>
