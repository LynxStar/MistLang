# Which staged programs belong in samples?

**Use 159 programs as material for the composed suite and keep one entry-point example standalone.** Most additions can extend existing samples. I propose two new samples, `EvaluationOrder` and `CollectionInitializers`. Start with the former. One short trace of a value before and after a mutating argument can distinguish a saved copy from a live location. The same idea works when the mutation is hidden in a conversion, formatting call or condition.

## What I ran

I audited `main` at `a5bcd8bc25e348b19d7da10531ef6c9539214c61` using the program method from `spikes/architecture/AUDIT.md` on `origin/spike/architecture` (blob `2819af40b`). I built `Source/Mist.CLI` once with SDK 11.0.101, with zero warnings and errors. The first launch of `ArrayConverted` requested .NET 10.0.16. This machine had 10.0.13 and 11.0.1. I restarted from the first folder with `DOTNET_ROLL_FORWARD=Major` for the child programs, using 11.0.1.

I ran the built `mist run spikes/backend/staged/programs/<folder> --quiet` serially on the default pipeline and inspected exit status, stdout and stderr. All 293 folders contain a project. All have an entry point, including the top-level statements in `FunctionsEntry`. No library needed a build-only check. The adjacent `RESULTS.md` is historical evidence. For example, all six L probes now agree with their controls. In `L00` the conversion sees the earlier tuple read preserved, and in `L02` both paths observe the increment before copying.

**250** printed and exited zero. Two more printed with nonzero status.

- `ChosenExit` chose the statements over the other Main and returned **7** as written. The entry shape has a Tier 1 test. Calling a demo from an existing Main cannot test process exit.
- `ConstructorThatThrows` released handles 0 and 1 on its ordinary path, then released handle 60 before an unhandled `ArgumentOutOfRangeException` (exit **134**). Count the observable cleanup as new valid behavior. A demonstration must catch the exception and continue. The probe itself cannot run inside the suite unchanged.

The remaining **41** were compile-time refusals. In particular, today's growing specializations report `MIST0027`. The older staged notes used `MIST0736` for these.

After the last staged run I ran `mist run samples/AllFeaturesV2 --quiet` with the same binary and runtime setting. Exit was zero, stderr was empty and all 3,863 lines matched the stored baseline byte for byte (SHA-256 `2a07f1aea9bc67700f4085ec700e683ebd557c65060a595d0ef22d790739cb52`).

## What I read and how to read the tables

I compared the staged sources and their notes with `samples/AllFeaturesV2/mist.toml`, calls in `samples/AllFeaturesV2/Program.mist`, the sample bodies and `samples/__baselines__/AllFeaturesV2.out`. I read the cited tests and their tier metadata. I did not execute xUnit, run the ledger or change code. Formatting checks for Source and Test do not apply to this report.

- **Prints** gives the number of stdout lines. An unmarked exit is zero. A refusal exited 1 with the indicated diagnostic and no stdout.
- **Covered** cites the printing site and the corresponding one-based baseline lines after **B**. I applied sample Rule 2 to the behavior named in the row. Losing it must break compilation or change the recorded output. Different literals, labels and incidental setup do not define new behavior.
- **New** means I found no composed sample demonstrating the stated observation. The name is its proposed home. Where part already exists, the row focuses on the missing part. The totals count programs, so several rows can contribute to one demonstration.
- **Tested** points to a named Tier 1 or 2 rule test in the refusal table. A test can establish the same decision using a smaller input. This does not assert that every source spelling has a separate test.
- **Nothing new** covers comparison controls without an additional sample observation. In particular, printing a constant after declaring a graph does not show how an unused branch behaves. Naming choices are exercised directly by `ClosingNamesTests.ALongNameKeepsItsPrefixAndDistinguishesTheTruncatedArguments` and `StructuralArgumentsPreserveTheirShapeAndOwnership`. For finite calls I kept cases where removing the capability would break a reached call, and recommend threading data through them instead of keeping constant sentinels.

### Where a similar sample falls short

- `samples/DelegateFuncConversion/Program.mist:35` (B 2089–2090) iterates two initialized list entries. `CallsInitializer` makes a user-defined Add method assemble the number 123. This would catch a compiler handling only familiar list types.
- `samples/CompoundAssignment/Program.mist:78` (B 2851) shows an index evaluated before a value. `IndexerOrder` also exposes the receiver, getter and setter. `PropertyHolder` goes further by changing the variable that names the receiver while evaluating the right side.
- `samples/DropSemantics/Program.mist:372,375` (B 1633–1634) exercises a quoted filter and a nested callback. That covers `SuppliedQuery`. `SuppliedQueryChain` needs the second filter to act on the first one's result. `SuppliedQueryBlock` instead reaches a refusal.
- `samples/RuntimeDependentValues/ClosingContracts.mist:231` (B 3238,3240) shows both outcomes of a length test. A name in a slot tests the range known at that point, per `specs/runtime-dependent-values/requirements.md` Requirement 9. This explains why `ContextsTest` accepts 3 against a name holding 2 and rejects 8. The issue in `PatternsBoxed` is the additional comparison of three tests on a single boxed struct.

## For the owner

- I treated the approval to expand samples as planning authority only. When authorizing implementation, identify the named destinations as in scope under sample Rule 1. A single demonstration can combine cases across several program folders.
- Keep the standalone implicit argument example in `TopLevelStatements`. Its composed demonstration calls an explicit Main with supplied arguments (`samples/TopLevelStatements/Disambiguation.mist:26`, B 182). If actual startup and process exit warrant separate coverage, that is a system-test budget decision. I would keep the existing entry checks and avoid another runner.
- For `L01`, choose a deterministic throwing initializer instead of relying on an allocation of 2,147,483,647 elements. For `OptionalText`, restore the incoming culture even on failure. For the finite recursive examples, show which payload reaches the next closing. Keep long generated identifiers and scaling probes out of the baseline.

## Program inventory

### Arrays, calls and construction

| Program | Run | Observable behavior or limit | Decision and evidence |
|---|---|---|---|
| `ArrayConverted` | Prints 4 | Foreach converts each array element on demand and stops converting at break | New · `ArrayLiterals` |
| `ArrayFactory` | Prints 12 | Index factory runs in order and two nested entries alias the same sized array | New · `ArrayLiterals` |
| `ArraySizes` | Prints 1 | Guarded uint heap length and long, ulong and uint stack lengths | Covered · `samples/RuntimeDependentValues/ClosingComposition.mist:316` · B 3319 |
| `ArraySlots` | Prints 2 | Dependent elements retain the captured size even through a readonly stack view | New · `StampableTypes` |
| `ArrayStamp` | Prints 4 | Evaluate stack length once, update a generic field and read blank readonly elements | New · `StampableTypes` |
| `ArrayViews` | Prints 5 | Mutating a span slice inside a ref struct leaves an earlier array slice independent | New · `RangesAndIndices` |
| `CallsBits` | Prints 1 | Compound masks and shifts preserve byte width | Covered · `samples/BitwiseOperators/Program.mist:59` · B 3530 |
| `CallsConversions` | Prints 1 | Readonly money round trip and a clone hook advancing state in each direction | Covered · `samples/NewtypeClones/Program.mist:505,541` · B 2188,2201 |
| `CallsDelegate` | Prints 1 | Invoke both a named predicate and its conversion back to a function | Covered · `samples/DelegateFuncConversion/Program.mist:58,67` · B 2094,2096 |
| `CallsFunctions` | Prints 1 | Bound method values keep the original object after changing its field and rebinding the variable | New · `FirstClassFunctions` |
| `CallsInitializer` | Prints 1 | User Add calls accumulate digits in source order | New · `CollectionInitializers` |
| `CallsOperators` | Prints 1 | Intrinsic clone arithmetic and widening to a wider underlying number | Covered · `samples/NewtypeClones/Program.mist:483` · B 2180 |
| `CallsPackStorage` | Prints 1 | Write one expanded pack field after assigning the pack as a whole | New · `Variadics` |
| `CallsPacks` | Prints 4 | Deconstruct and spread separate effectful tuple calls once each beside empty and populated params arrays | New · `Variadics` |
| `CallsRefs` | Prints 1 | Rebind a returned ref local to another slot and observe a CLR remainder through ref | New · `RefParameters` |
| `CallsStorage` | Prints 1 | Widen a dependent struct to an unknown slot, mutate its source and read the saved field and size | New · `RuntimeDependentValues` |
| `CaptureInArgument` | Prints 3 | A captured write separates two reads in one call, including inside an assignment argument. Both expressions yield 142 | New · `EvaluationOrder` |
| `CapturedTypeValue` | Refused `MIST0492` | Type object requested for a closing whose parameter lives in the instance | Tested · R1 |
| `CarrierThenWrite` | Prints 3 | Inferred length and array come from the same earlier read despite a later local, field or ref replacement. All three paths yield 1516 | New · `RuntimeDependentValues` |
| `ChosenExit` | Prints 1 · exit 7 | Top-level statements beat Main and set process status 7. `ClosedProgramTests.TopLevelStatementsCarryTheirExitCodeThroughAnIntegerEntry` checks the entry shape. Composition cannot show the exit status | Nothing new |
| `ChosenPlaceAcrossWait` | Prints 4 | A switch selects which struct field a waiting call mutates. The two fields finish at 35 and 7 | New · `StructuredConcurrency` |
| `CleanupThatWaits` | Prints 11 | Task-returning Drop starts before either return and a captured lambda invokes work with pending cleanup | New · `AsyncDropChaining` |
| `ClosingRoutedCalls` | Prints 16 | Routed receiver across await and ordered unit calls in loop headers and a lambda | Covered · `samples/RuntimeDependentValues/ClosingRoutedCalls.mist:112,219` · B 3372,3387 |
| `ClosingsAnonymous` | Prints 1 | Structurally identical anonymous values compare equal | Covered · `samples/AnonymousTypes/Program.mist:66` · B 2052 |
| `ClosingsBase` | Prints 1 | Inherited and cloned dependent members and static access through the derived closing | Covered · `samples/RuntimeDependentValues/ClosingComposition.mist:122,132` · B 3272,3274 |
| `ClosingsDefaults` | Prints 1 | A default block fills a numeric newtype field beside explicit construction | New · `OptionalDefaultability` |
| `ClosingsDerived` | Prints 2 | Derived instance and inherited static read distinct dependent parameters | Covered · `samples/RuntimeDependentValues/ClosingContracts.mist:153` · B 3227 |
| `ClosingsInterop` | Prints 2 | A CLR collection subclass calls its capacity constructor and a discarded index read still evaluates the index | New · `CSharpInteropV2` |
| `ClosingsPack` | Prints 1 | Dispatch through an abstract pack with a fixed leading argument | Covered · `samples/VariadicSpecialization/Program.mist:336` · B 2372 |
| `ClosingsRelease` | Prints 3 | Scope exit releases other elements even when one release throws | Covered · `samples/StandardList/Program.mist:18,222` · B 3848–3852 |
| `ClosingsRuntime` | Prints 2 | Abstract defaults read their closing and nested objects read their enclosing slot | Covered · `samples/RuntimeDependentValues/ClosingOperations.mist:285,340` · B 3393,3412 |
| `ClosingsSlices` | Prints 1 | Pass a stored Range to Memory alongside literal and open-ended slices | New · `SliceableTypes` |
| `ClosingsSlots` | Prints 1 | A default method updates a struct through an explicitly qualified dependent property | New · `ExplicitClosingImplementations` |
| `ClosingsTypePack` | Prints 2 | Iterate the whole type pack as an array of type objects, including zero width | New · `VariadicSpecialization` |
| `ConstructionStates` | Prints 40 | Distinguish first store from replacement on divergent constructor and local paths | New · `DropSemantics` |
| `ConstructorThatThrows` | Prints 10 · exit 134 | Failure during construction releases the first handle before the exception escapes. Catch it for composition | New · `DropSemantics` |
| `ContextsArray` | Prints 2 | Grow optional backing storage with FromSource and recover an earlier value | Covered · `samples/QualifiedArrayStorage/Program.mist:108,109` · B 3021,3022 |
| `ContextsConstruction` | Prints 3 | Context supplied to a dependent constructor alongside slot-initialized base and derived struct fields | New · `RuntimeDependentValues` |
| `ContextsKeys` | Prints 4 | Static counters distinguish a pair of struct and numeric keys and reunite equal pairs | New · `RuntimeDependentValues` |
| `ContextsNested` | Prints 4 | Inner shadow, restore, two context keys and consumption by a constructor | Covered · `samples/StructuredContext/Program.mist:341,345,366,406` · B 1855,1856,1865,1878 |
| `ContextsOrder` | Prints 3 | Trace a slot getter against the argument in a static write, static call and typed context installation. The typed installation reads the slot twice before the argument | New · `RuntimeDependentValues` |
| `ContextsRelease` | Prints 5 | Borrow a linear context without ending it, then leave an owned context by return | New · `StructuredContext` |

### Contexts, conversions and declarations

| Program | Run | Observable behavior or limit | Decision and evidence |
|---|---|---|---|
| `ContextsStatics` | Prints 4 | Per-value static counter and slot-sized static array | Covered · `samples/RuntimeDependentValues/Program.mist:139,140,142` · B 3099,3100,3101 |
| `ContextsTest` | Prints 4 | Captured names test the proven range even for unequal values. Array and span tests take both branches | Covered · `samples/RuntimeDependentValues/ClosingContracts.mist:231` · B 3238,3240 |
| `ConversionsClone` | Prints 2 | Cloning an owned graph isolates both required and optional children | Covered · `samples/AutomaticClone/Program.mist:213,214,216,217` · B 2884–2887 |
| `ConversionsDeclared` | Prints 1 | Conversion operators read literal and captured dependent parameters | New · `CastOperators` |
| `ConversionsIdentity` | Prints 8 | Write through literal, unknown and narrowed class aliases and read each change back through another view | New · `RuntimeDependentValues` |
| `ConversionsRoutes` | Prints 6 | Convert tuple components once before boxing and widen an optional into a union on both presence paths | New · `OptionalTypes` |
| `ConversionsStorage` | Prints 2 | Optional widening copies a dependent struct independently and nullable newtype conversion preserves private state | New · `RuntimeDependentValues` |
| `ConvertedPattern` | Prints 3 | User conversion to regex runs once per optional destination, including text | New · `RegexLiterals` |
| `CopiesAtCalls` | Prints 11 | Observe when a borrowed argument is copied relative to later mutation in a constructor call. The constructor sees the incremented value | New · `AutomaticClone` |
| `CopyOfNestedOwned` | Prints 1 | Implicit copy from a loan and recursive copying of nested owned fields | Covered · `samples/AutomaticClone/Program.mist:207,213,214` · B 2882,2884,2885 |
| `DeclaredCopies` | Prints 4 | Observe the ordinary generic class copy keeping private state without rerunning construction | New · `NewtypeClones` |
| `DeclaredExtensions` | Prints 5 | Infer the extension method parameter and invoke the bound group on a generic receiver | Covered · `samples/GenericExtensionMethods/Program.mist:119,122` · B 2309,2310 |
| `DeclaredInheritance` | Prints 5 | Two constructor chains and a base alias writing private generic state observed from the leaf | New · `InheritedGenericMembers` |
| `DeclaredNested` | Prints 3 | A nested type stores and returns its enclosing type argument | Covered · `samples/NestedGenericTypes/Program.mist:65,68` · B 2172,2173 |
| `DeclaredOperators` | Prints 2 | Combine unary and binary overloads, then invoke addition through compound assignment and cast back | New · `OperatorOverloads` |
| `DeclaredQualified` | Prints 5 | Mutate an explicitly implemented struct twice through the abstract reference itself | New · `ExplicitClosingImplementations` |
| `DeclaredSlots` | Prints 5 | Two generic closings of the same abstract dispatch to different qualified members | Covered · `samples/ExplicitClosingImplementations/Program.mist:112,113` · B 3034,3035 |
| `DeclaredStack` | Prints 1 | Mutating a stack-only receiver persists in its field | New · `RefStructs` |
| `DelegateLimit` | Refused `MIST0028` | Built-in function with seventeen inputs exceeds the delegate limit | Tested · R2 |
| `DropSemanticsSections` | Prints 47 | Scope and path cleanup, moves, value-returning Drop, reverse release and relevant references | Covered · `samples/DropSemantics/Program.mist:24,48,76,444` · B 1580,1585–1590,1607–1611 |
| `EnumClr` | Prints 4 | Compare exact and containment patterns on a CLR set and remove its named bits with bitwise operators | New · `ClrFlags` |
| `EnumComparisons` | Prints 5 | Compare and pattern-match both ways across payloads, including a cast between two enum types | New · `Enums` |
| `EnumFlags` | Prints 6 | Containment versus exact match, snapshot iteration, gaps and the signed high bit | Covered · `samples/PackedTypes/Enums.mist:59,68,75,87,91` · B 3641,3643,3645,3650,3652 |
| `EnumOptional` | Prints 5 | Numeric and textual reverse lookups yield present and absent enum values | Covered · `samples/Enums/Program.mist:355,365,371,377` · B 754–757 |
| `EnumPayloads` | Prints 8 | Observe equal computed payloads initializing once, distinct display names and first-match lookup alongside boxed identity | New · `EnumObjects` |
| `EnumPlain` | Prints 3 | Long-backed enum preserves a value beyond 32 bits | Covered · `samples/EnumTypeArguments/Program.mist:84` · B 3574 |
| `EnumWide` | Prints 8 | Unusual width, high bits, large reserved gaps and a flag newtype round trip | Covered · `samples/PackedTypes/Enums.mist:81,89,102,106` · B 3647,3651,3655,3656 |
| `ErasedText` | Prints 1 | Display a runtime-sized struct with and without an ordinary type argument, omitting the runtime slot | New · `TypeValues` |
| `FlagsDeclaration` | Refused `MIST0702` | CLR flags attribute on a Mist class | Tested · R3 |

### Evaluation order

| Program | Run | Observable behavior or limit | Decision and evidence |
|---|---|---|---|
| `FoldControlEagerParts` | Prints 6 | Even a mismatching first tuple pattern evaluates the second input, including its exception | New · `EvaluationOrder` |
| `FoldControlLazyArguments` | Prints 6 | Conditional argument calls and switch arms write only on the selected path | New · `EvaluationOrder` |
| `FoldControlLoopTests` | Prints 8 | Recompute a guarded index and an effectful loop test on every check, including the last | New · `EvaluationOrder` |
| `FoldControlObservedSwitch` | Prints 3 | Share one property read across failed arms while an explicit arm read runs again | New · `PatternMatching` |
| `FoldControlThrowBetween` | Prints 12 | A throwing middle operand prevents later arguments only when evaluated | New · `EvaluationOrder` |
| `FoldOwnedAwaitedReads` | Prints 4 | Observe reads on both sides of waits and assignments inside nested waiting calls | New · `StructuredConcurrency` |
| `FoldOwnedCarrierBetweenSwaps` | Prints 2 | Infer the array length between two replacements of the field or ref parameter | New · `RuntimeDependentValues` |
| `FoldOwnedCopyBetweenCalls` | Prints 4 | Place implicit copies on either side of a mutation and between two mutating calls. The middle copy sees 6 and the lender finishes at 7 | New · `AutomaticClone` |
| `FoldOwnedDelegationSwapped` | Prints 9 | Delegating linear constructors reorder and duplicate evaluated inputs without repeating effects or release | New · `DropSemantics` |
| `FoldStructElementIndex` | Prints 3 | Freeze an element receiver before its index variable changes in the argument | New · `EvaluationOrder` |
| `FoldStructFieldHolder` | Prints 3 | Keep the selected struct field even if a closure replaces its holder | New · `EvaluationOrder` |
| `FoldStructInheritedBump` | Prints 3 | Compare base snapshots across a derived mutation, then call a mutating inherited default | New · `StructInheritance` |
| `FoldStructReceiverCopy` | Prints 5 | Separate struct snapshots around a call and compare assigned and returned temporary receivers | New · `EvaluationOrder` |
| `FoldStructSelfArgument` | Prints 2 | Pass struct self by value before the next argument mutates it | New · `EvaluationOrder` |
| `FoldWriteAlias` | Prints 4 | Compare aliased writable and readonly references with a value copy around a write | New · `RefParameters` |
| `FoldWriteShortCircuit` | Prints 5 | Observe ref mutations in taken and skipped nested boolean operands | New · `EvaluationOrder` |
| `FoldWriteStruct` | Prints 4 | Read a struct field before the right operand mutates it and compare local and field receivers | New · `CompoundAssignment` |

### Functions and generics

| Program | Run | Observable behavior or limit | Decision and evidence |
|---|---|---|---|
| `ForeignWith` | Refused `MIST0019` | A with block tries to adapt a CLR type | Tested · R4 |
| `FunctionsAsync` | Prints 1 | Capture an argument in an async block, await it and consume the enclosing asynchronous result | New · `StructuredConcurrency` |
| `FunctionsCapture` | Prints 1 | Rebinding a method group captures the new size without changing the previous group. Reusing the first group gives 15 after the second sees 16 | Covered · `samples/RuntimeDependentValues/ClosingOperations.mist:223` · B 3348 |
| `FunctionsCatch` | Prints 1 | Pass a named CLR predicate to Catch and match its result | Covered · `samples/ClrCatch/Boundaries.mist:56` · B 2781 |
| `FunctionsCopy` | Prints 1 | A consuming call mutates its implicit nested copy while the lender keeps the original | New · `AutomaticClone` |
| `FunctionsDelegation` | Prints 3 | Unit-producing side effect precedes base constructor and derived body | New · `Inheritance` |
| `FunctionsEntry` | Prints 1 | Implicit argument array in top-level code. Standalone only in `samples/TopLevelStatements/Program.mist:105` | New · `TopLevelStatements` |
| `FunctionsLoans` | Prints 4 | Abstract dispatch combines an optional struct loan with ref state and repeated union visits | New · `LendableComposites` |
| `FunctionsLocal` | Prints 2 | Local functions capture a generic parameter and forward an ambient context | New · `LocalFunctions` |
| `FunctionsReferences` | Prints 1 | Invoke both inferred and explicitly packed method groups | Covered · `samples/VariadicSpecialization/ResidualShapes.mist:78` · B 2378 |
| `FunctionsWait` | Prints 2 | Mix waiting and immediate abstract implementations with a waiting struct getter and CLR callback | New · `StructuredConcurrency` |
| `GenericsClosed` | Prints 1 | Derived list feeds a second list of boxes read by an inferred generic call | New · `StandardList` |
| `GenericsConstraints` | Prints 2 | Generic construction selects different constructors by argument type | Covered · `samples/ConstructorConstraintSignatures/Program.mist:106,107` · B 2324,2325 |
| `GenericsContracts` | Prints 2 | One class fills generic comparison and disposal contracts and is called through both CLR interfaces | New · `ClrSlotFilling` |
| `GenericsDefaults` | Prints 3 | Recursive default fills nested generic boxes with independent instances | New · `OptionalDefaultability` |
| `GenericsEnum` | Prints 1 | Read a nested enum member and its default through different owner arguments | New · `NestedGenericTypes` |
| `GenericsNested` | Prints 2 | Read a list through its concrete nested enumerator and through foreach | New · `StandardList` |
| `GenericsOwnership` | Prints 3 | Ending a list of loans leaves release to the lender | Covered · `samples/StandardList/Program.mist:5,154,160` · B 3783–3787 |
| `GenericsSupplied` | Prints 1 | Combine dictionary indexing with inferred LINQ calls and an explicitly typed empty sequence | New · `CSharpInteropV2` |
| `GrowingUse` | Refused `MIST0027` | Recursive method wraps its argument at each call | Tested · R5 |

### Indexers, inheritance and combined examples

| Program | Run | Observable behavior or limit | Decision and evidence |
|---|---|---|---|
| `IndexerContract` | Prints 1 | Postincrement through a read-write abstract indexer returns the old value | New · `OverloadedIndexers` |
| `IndexerOffset` | Prints 11 | Trace offset and Count for from-end reads, stores and compound updates. Offset precedes Count on all three accesses | New · `OverloadedIndexers` |
| `IndexerOrder` | Prints 13 | Trace receiver, key, getter, right side and setter through assignment and increment | New · `OverloadedIndexers` |
| `IndexerReference` | Prints 4 | A ref indexer supplies the storage for simple and compound writes | New · `OverloadedIndexers` |
| `IndexerStruct` | Prints 1 | A write-only overload mutates a nested struct observed by a different read-only overload | New · `OverloadedIndexers` |
| `InheritedDefault` | Prints 2 | An inherited body calls its original default even when the derived struct hides the name | New · `StructInheritance` |
| `InheritedState` | Prints 1 | Conversion preserves private state declared in a base class | Covered · `samples/NewtypeClones/Program.mist:604` · B 2219 |
| `IntrinsicGrandchild` | Prints 4 | A grandchild of Index projects to both ancestors and separates copied state | New · `StructInheritance` |
| `IntrinsicIndex` | Prints 4 | Construct an Index base from the end and compare inherited and projected offsets | New · `StructInheritance` |
| `IntrinsicInteger` | Prints 3 | Invoke intrinsic members through an Int32-derived struct and project its numeric value | New · `StructInheritance` |
| `IntrinsicSpan` | Prints 4 | A derived sized span writes, enumerates and converts to its base | New · `RefStructs` |
| `Joined2LocalContext` | Prints 3 | One captured local reads shadowed and restored ambient values across repeated calls | New · `LocalFunctions` |
| `Joined2ResultList` | Prints 2 | Propagate a failed list result before iteration and extract the first item on success | New · `ResultFoundation` |
| `Joined2RuntimeDefault` | Prints 2 | A dependent generic label formats its slot via a CLR call with omitted optional input | New · `RuntimeDependentValues` |
| `Joined2UnionSpread` | Prints 2 | Spread an effectful tuple of unions once and narrow the two arguments independently | New · `Variadics` |
| `Joined3Async` | Prints 2 | An awaited block returns an unknown payload tested on both branches | New · `StructuredConcurrency` |
| `Joined3Local` | Prints 1 | Widen through a capturing local function and mutate through the returned alias | New · `RuntimeDependentValues` |
| `Joined3Tuple` | Prints 2 | Typed deconstruction widens and boxes before tuple matching a single produced pair | New · `Tuples` |
| `JoinedEnumArray` | Prints 3 | A fresh enum array contains the designated default beside an explicitly stored member | Covered · `samples/StampableTypes/Program.mist:98` · B 1560 |
| `JoinedIndex` | Prints 1 | Compound update of an inherited indexer is visible through the base alias and a derived property | New · `OverloadedIndexers` |
| `JoinedNested` | Prints 1 | An array of nested class instances starts with the nested enum property default and permits independent writes | New · `Enums` |
| `L00` | Prints 2 | A user cast that mutates a capture must follow the earlier tuple read just like a call | New · `EvaluationOrder` |
| `L01` | Prints 4 | Default and explicit construction both throw before the later argument. Replace the huge allocation with a deterministic throwing initializer | New · `EvaluationOrder` |
| `L02` | Prints 2 | Compare copy timing before an effectful property pattern and a direct getter. Both calls see 1 | New · `AutomaticClone` |
| `L03` | Prints 3 | Interpolation and concatenation invoke a mutating formatter after the earlier tuple read | New · `EvaluationOrder` |
| `L05` | Prints 4 | Share getter reads through an abstract receiver and preserve the prior tuple value | New · `PatternMatching` |
| `L06` | Prints 2 | A list pattern invokes Count after the earlier tuple value has been read | New · `PatternMatching` |

### Specialization and naming

| Program | Run | Observable behavior or limit | Decision and evidence |
|---|---|---|---|
| `LandAdmitFirst` | Refused `MIST0027` | Constrained recursion wraps one argument alongside a swap, admitted receiver first | Tested · R5 |
| `LandAdmitLast` | Refused `MIST0027` | Same recursion with the admitted receiver created last | Tested · R5 |
| `LandAnonymous` | Refused `MIST0690` | Inference would close a generic parameter with an anonymous object | Tested · R6 |
| `LandAsciiFits` | Prints 1 | ASCII naming boundary at 1,023 bytes in the comparison. Constant result cannot identify the generated name | Nothing new |
| `LandAsciiOver` | Prints 1 | One more ASCII byte with the same name-only observation | Nothing new |
| `LandBranches` | Refused `MIST0027` | Two recursive fields grow different positions | Tested · R7 |
| `LandBytesFits` | Prints 1 | Inferred multibyte namespace below the historical limit. Same constant name probe | Nothing new |
| `LandBytesOver` | Prints 1 | Inferred multibyte namespace above the historical limit. Same constant name probe | Nothing new |
| `LandChoicesFirst` | Prints 1 | Matching pair of guards listed first. Only the original union case is read | Nothing new |
| `LandChoicesLast` | Prints 1 | Same guard choices in reverse order. The guarded method never runs | Nothing new |
| `LandChoicesStop` | Prints 1 | No pair passes both guards. Same original union case, no traversal | Nothing new |
| `LandClrPack` | Prints 1 | One call constructs a deeper fixed-width pack without infinite expansion. Read the new element type in the sample | New · `VariadicSpecialization` |
| `LandCreateDirect` | Refused `MIST0027` | A method argument creates a growing receiver for the next call | Tested · R5 |
| `LandCreateStop` | Prints 1 | Constrained entry creates a wrapper and swaps parameters with finite recursion | New · `GenericConstraints` |
| `LandCreateSwap` | Refused `MIST0027` | Creation of the growing receiver competes with a recursive swap | Tested · R5 |
| `LandDeeper` | Refused `MIST0027` | An extension property reads itself at a deeper closing | Tested · R8 |
| `LandEnclosing` | Refused `MIST0027` | Recursion grows the enclosing type of a nested argument | Tested · R5 |
| `LandField` | Refused `MIST0027` | A field requires the same generic owner with another wrapper | Tested · R7 |
| `LandFixedPack` | Refused `MIST0027` | A recursive field wraps the same fixed pack position | Tested · R9 |
| `LandForward` | Prints 1 | Shift arguments through two constrained calls until the guard changes | New · `GenericConstraints` |
| `LandFour` | Prints 1 | A finite chain of distinct methods nests union arguments four times. Carry a real payload through it | New · `OpenUnions` |
| `LandGetter` | Prints 1 | An extension getter reaches a different getter on a deeper receiver | New · `GenericExtensionMethods` |
| `LandGuardClass` | Prints 1 | A constrained method changes its receiver argument from struct to class | New · `GenericConstraints` |
| `LandGuardStruct` | Prints 1 | A struct wrapper still satisfies the guard, yet only one deeper use is needed | New · `GenericConstraints` |
| `LandIndependent` | Prints 1 | Three hundred independent instantiations sum identical returns. This measures compilation scale | Nothing new |
| `LandInput` | Refused `MIST0027` | Recursive type appears in a function input | Tested · R5 |
| `LandKept` | Prints 1 | Very long tuple labels change naming only | Nothing new |
| `LandLong` | Prints 1 | Nested argument crosses the shortening threshold without observing the name | Nothing new |
| `LandMerge` | Prints 1 | Union alternatives coincide after substitution but the method ignores the union | Nothing new |
| `LandMethods` | Prints 1 | An extension method reaches a sibling method at a deeper closing | New · `GenericExtensionMethods` |
| `LandMutual` | Refused `MIST0027` | Mutual recursion moves growth between argument positions | Tested · R5 |
| `LandNamedTuple` | Refused `MIST0027` | Recursive argument nested in a named tuple | Tested · R5 |
| `LandNames` | Prints 8 | Eight argument spellings all call the same constant method. Only generated names vary | Nothing new |
| `LandNestedCalled` | Prints 1 | A called generic method returns the owner closed over its own nested type | New · `NestedGenericTypes` |
| `LandNestedField` | Refused `MIST0027` | A field reintroduces the owner over its own nested type | Tested · R7 |

### Nested types, packs and recursive calls

| Program | Run | Observable behavior or limit | Decision and evidence |
|---|---|---|---|
| `LandNestedIdle` | Prints 1 | The nested growth method is idle and the result ignores it | Nothing new |
| `LandNestedNone` | Prints 1 | A nested declaration without a growing use leaves only an ordinary union match | Nothing new |
| `LandNestedUnion` | Prints 1 | Only an unused generic method mentions the nested union | Nothing new |
| `LandOffset` | Refused `MIST0027` | A prefixed spread shifts the growing position into a second pack | Tested · R9 |
| `LandOwned` | Prints 1 | Ownership-qualified argument affects naming but the method never consumes or reads it | Nothing new |
| `LandPackNames` | Prints 2 | Fixed and spread pack names lead to identical constant reads | Nothing new |
| `LandPlainCall` | Refused `MIST0027` | Ordinary recursive wrapping even with a runtime stop | Tested · R5 |
| `LandRefineLoop` | Prints 1 | Recursive refinement of the incoming parameter reuses a finite closing | New · `GenericTypes` |
| `LandRefineStorage` | Prints 3 | A refinement and its underlying type share a static counter while an unrelated type gets its own. The calls return 1, 2 and 1 | New · `GenericTypes` |
| `LandRefineWrap` | Refused `MIST0027` | A refinement hides a wrapper that grows on each recursive call | Tested · R10 |
| `LandRefined` | Prints 1 | A refinement in a generated name has no effect on the returned value | Nothing new |
| `LandRelation` | Prints 1 | A relation between arguments admits two successive constrained uses | New · `GenericConstraints` |
| `LandReorder` | Prints 1 | Swapping type arguments recursively returns to an existing closing | New · `GenericTypes` |
| `LandRepeated` | Prints 1 | Four levels of repeated tuple elements stress naming only | Nothing new |
| `LandReset` | Prints 1 | A fixed second argument stops recursive wrapping after a finite number of substitutions | New · `GenericTypes` |
| `LandResetPack` | Prints 1 | Resetting a fixed pack element makes recursive storage finite. Follow the field in the sample | New · `VariadicSpecialization` |
| `LandResetSpread` | Prints 1 | An empty tail stops growth in a recursive spread. Read the resulting link | New · `VariadicSpecialization` |
| `LandResult` | Refused `MIST0027` | Recursive type nested in a function result | Tested · R5 |
| `LandRotateThree` | Prints 1 | Three permutations accompany one guarded step. No permutation field is followed | Nothing new |
| `LandRotateThreeDead` | Prints 1 | Extra dead branch on the three-permutation case never contributes to the result | Nothing new |
| `LandRotateTwo` | Prints 1 | Two unused permutations accompany the same single guarded step | Nothing new |
| `LandRotateTwoDead` | Prints 1 | Extra dead branch on the two-permutation case never contributes to the result | Nothing new |
| `LandRoundThree` | Prints 1 | Three reorderings and two guarded steps declared, only the first step called | Nothing new |
| `LandRoundTwo` | Prints 1 | Same first step with two reorderings. No second call | Nothing new |
| `LandSameOuter` | Prints 2 | Compare constrained calls with identical outer type names but different inner arguments | New · `GenericConstraints` |

### Reachability and growth

| Program | Run | Observable behavior or limit | Decision and evidence |
|---|---|---|---|
| `LandScopeBefore` | Prints 1 | Oversized method reached directly. Only successful name generation is in question | Nothing new |
| `LandScopeBlocked` | Prints 1 | Constraint blocks the oversized method. The unrelated union result carries no naming evidence | Nothing new |
| `LandScopeDuring` | Prints 1 | Oversized method reached via a factory. Same name-only comparison | Nothing new |
| `LandScopeLater` | Prints 1 | A later receiver admits the oversized method. Same constant result | Nothing new |
| `LandScopeMethodLongIdle` | Prints 1 | Long nested method under an unused owner. Main prints a literal | Nothing new |
| `LandScopeMethodLongUsed` | Prints 1 | Reached long nested method. Only the spelling is stressed | Nothing new |
| `LandScopeMethodLoopIdle` | Prints 1 | Recursive nested method under an unused owner. Main prints a literal | Nothing new |
| `LandScopeMethodLoopUsed` | Refused `MIST0027` | Reached nested method calls itself over a wrapper | Tested · R5 |
| `LandScopeNever` | Prints 1 | No receiver reaches the oversized method. Main prints a literal | Nothing new |
| `LandScopeTypeLongIdle` | Prints 1 | Long nested type under an unused owner. Main prints a literal | Nothing new |
| `LandScopeTypeLongUsed` | Prints 1 | Reached long nested type with the same name-only check | Nothing new |
| `LandScopeTypeLoopIdle` | Prints 1 | Recursive nested type under an unused owner. Main prints a literal | Nothing new |
| `LandScopeTypeLoopUsed` | Refused `MIST0027` | Reached nested type requires itself over a wrapper | Tested · R7 |
| `LandShared` | Prints 2 | Named and unnamed tuples return the same constant without observing storage identity | Nothing new |
| `LandSiblings` | Prints 3 | A generic extension calls its union-valued sibling alongside a plain getter | New · `GenericExtensionMethods` |
| `LandSpread` | Refused `MIST0027` | A recursive field nests the spread inside the next pack | Tested · R9 |
| `LandSwap` | Refused `MIST0027` | A swapping field coexists with a growing one | Tested · R7 |
| `LandThree` | Refused `MIST0027` | A three-method cycle wraps, forwards and repeats | Tested · R5 |
| `LandTuple` | Refused `MIST0027` | Recursive argument nested in a positional tuple | Tested · R5 |
| `LandTwenty` | Prints 1 | Twenty constrained shifts stress depth. The final constant adds no observation beyond the short chain | Nothing new |
| `LandTwoLoops` | Refused `MIST0027` | Independent direct and mutual cycles compete for the reported location | Tested · R11 |
| `LandUnionCall` | Refused `MIST0027` | Recursive wrapping under a union | Tested · R5 |
| `LandUnionStable` | Prints 1 | Adding the same union alternative recursively reaches a fixed point | New · `OpenUnions` |
| `LandUnused` | Prints 1 | Uninstantiated growing cycle. Main prints a literal | Nothing new |
| `LandViaB` | Refused `MIST0027` | Growth through an intermediate declaration beside a swap | Tested · R7 |
| `LandViaBridge` | Refused `MIST0027` | Growth through a bridge field beside a swap | Tested · R7 |
| `LandViaTheDeclarationBetween` | Refused `MIST0027` | Growth through the same intermediate field with a longer declaration name | Tested · R7 |
| `LandWidth` | Refused `MIST0027` | Width changes once, then the argument keeps growing at that width | Tested · R9 |

### Lengths, patterns and properties

| Program | Run | Observable behavior or limit | Decision and evidence |
|---|---|---|---|
| `LengthArgument` | Refused `MIST0013` | An unknown input cannot prove the inner length of a list argument | Tested · R12 |
| `LengthAs` | Refused `MIST0013` | Narrowing as would need to inspect each nested array length | Tested · R13 |
| `LocalWaiting` | Prints 1 | A synchronous-looking local waits for the async call it returns | Covered · `samples/LocalFunctions/Program.mist:111` · B 2068 |
| `MappedWait` | Prints 1 | A mapped synchronous slot starts one waiting method and observes its gated completion once. The result is 7 and the call count is 1 | New · `StructuredConcurrency` |
| `NestedLength` | Refused `MIST0013` | A length test on the outer array cannot establish its inner lengths | Tested · R14 |
| `OptionalText` | Prints 3 | Format present and absent holes invariantly and observe the calling culture afterwards. Restore the original culture for composition | New · `OptionalTypes` |
| `OwnedTypes` | Prints 15 | Owned engine fields end with the linear holder on both normal and early constructor return | New · `Ownership` |
| `PackedComparison` | Refused `MIST0732` | Packed equality would call a component equality returning an integer | Tested · R15 |
| `PackedLimit` | Refused `MIST0733` | A packed enum requests 65,536 bytes of element storage | Tested · R16 |
| `PatternsBoxed` | Prints 4 | Compare exact, unknown and range tests on the same boxed dependent struct and an unrelated input | New · `RuntimeDependentValues` |
| `PatternsCaptures` | Prints 3 | Typed deconstruction captures its slot before evaluating the tuple producer | Covered · `samples/RuntimeDependentValues/ClosingEvaluation.mist:97` · B 3369 |
| `PatternsCorrelation` | Prints 1 | A refined first component selects the type bound for the second in a union of tuples | New · `TuplePatternMatching` |
| `PatternsMove` | Prints 5 | Moving an optional resource into a branch transfers cleanup to consumption or branch exit | Covered · `samples/Ownership/ExchangeDemos.mist:180,275` · B 2029–2034 |
| `PatternsOptional` | Prints 1 | A struct copied from a narrowed optional mutates separately | Covered · `samples/RuntimeDependentValues/ClosingComposition.mist:230` · B 3304 |
| `PatternsPack` | Prints 1 | A pair pattern binds positions using narrowed pack types and rejects other widths | Covered · `samples/VariadicSpecialization/PackPatterns.mist:87` · B 2382 |
| `PatternsReads` | Prints 9 | Trace demanded length, items and slice on success and failure and shared reads across tuple arms. The failing first item skips the slice | New · `SizedSequencePatterns` |
| `PatternsRegex` | Prints 4 | Contrast search and full match with multiline anchors, trailing free-spacing comments and a regex refinement | New · `RegexLiterals` |
| `PatternsSlots` | Prints 4 | Switch on the inherited closing without a binding as well as testing array and span sizes (see ContextsTest) | Covered · `samples/RuntimeDependentValues/ClosingComposition.mist:165` · B 3281 |
| `PatternsTuples` | Prints 5 | Match a boxed tuple with a sized array component, checking wrong length and discard paths | New · `TuplePatternMatching` |
| `PlacesAcrossWaits` | Prints 4 | Mutate local and field struct receivers after a waiting argument | New · `StructuredConcurrency` |
| `PropertyContract` | Prints 6 | A compound update through an abstract property orders getter, right operand and setter | New · `Properties` |
| `PropertyEnding` | Prints 6 | Compare replacement and clearing of relevant values by automatic and explicit backing-field setters | New · `DropSemantics` |
| `PropertyHolder` | Prints 1 | A right operand rebinds the property holder while the original still receives the update. The original ends at 12 and the replacement stays at zero | New · `CompoundAssignment` |
| `PropertyInitializer` | Prints 6 | Repeated coalescing assignment traces optional getter, conditional initializer and setter beside an init-only value | New · `PropertyInitializers` |
| `PropertyReference` | Prints 4 | A ref property returns a struct field location for simple and compound writes | New · `RefParameters` |
| `PropertyStorage` | Prints 2 | Combine a guarded backing field, static construction count and exchange returning the old auto-property value | New · `Properties` |
| `PropertySupplied` | Prints 1 | A supplied mutable string builder exposes length and indexed writes on the same instance | New · `CSharpInteropV2` |

### Reads, storage and supplied members

| Program | Run | Observable behavior or limit | Decision and evidence |
|---|---|---|---|
| `ReadLentOptional` | Prints 2 | A borrowed optional struct updates the lender | Covered · `samples/LendableComposites/Program.mist:122` · B 3055 |
| `ReadLentSlot` | Prints 1 | A borrowed struct passed through an abstract member changes the caller | New · `LendableComposites` |
| `ReadLentStruct` | Prints 11 | Preserve a loan to self or an earlier field across later mutation and holder replacement, including open types | New · `LendableComposites` |
| `ReadOtherKinds` | Prints 4 | Contrast captured, loop, pattern-bound and dependent reads around writes | New · `EvaluationOrder` |
| `ReadReferenceSlot` | Prints 1 | A ref passed through an abstract call updates its caller | New · `RefParameters` |
| `ReadSelfCaptured` | Prints 1 | Compare a lambda reading captured struct self with a direct read after mutation | New · `FirstClassFunctions` |
| `ReadStructSelf` | Prints 7 | Observe struct self at constructor, argument, tuple, replacement and receiver sites around mutations | New · `EvaluationOrder` |
| `ReadStructSelfSubject` | Prints 3 | A mutating guard distinguishes the saved struct subject from later reads of self or a local. Both switches observe the pre-guard field | New · `PatternMatching` |
| `ReadSwapHolder` | Prints 1 | A swap retains the original field holder while computing the opposite index rebinds it | New · `Ownership` |
| `ReferenceInArgument` | Prints 3 | An intervening ref call changes only the later read, including when its result is stored | New · `EvaluationOrder` |
| `RoutesClosings` | Prints 1 | A dependent type argument distinguishes runtime tests and static state for different closings | Covered · `samples/RuntimeDependentValues/ClosingOperations.mist:313,318` · B 3401,3403 |
| `RoutesMembers` | Prints 1 | Generic body and direct call select different overloads when the optional parameter types coincide. The body returns 1 and the direct call returns 2 | New · `Overloading` |
| `RoutesPacked` | Prints 2 | Signed refinement and padding in a numeric round trip, invalid encoding and out-of-width input | New · `PackedTypes` |
| `SessionFromStorage` | Prints 24 | Release initialized linear fields on early return, constructor delegation and transfer to a callee | New · `DropSemantics` |
| `StackDefaults` | Prints 1 | A stack receiver inherits a base-copying method and an abstract default calling its concrete answer | New · `RefStructs` |
| `StaticOverride` | Prints 1 | Overridden initializers contribute no static dependency while a live field still depends on the written order. The first two values are 9 and the dependent pair is 10 | New · `OptionalDefaultability` |
| `StoreInArgument` | Prints 1 | An assignment used as the middle argument separates two local reads | New · `EvaluationOrder` |
| `StructMemberThatWaits` | Prints 4 | A waiting member writes through a field, a switched choice of fields and a local | New · `StructuredConcurrency` |
| `SuppliedClone` | Prints 1 | A string clone exposes length and returns its own type from a supplied transformation | Covered · `samples/NewtypeClones/Program.mist:484` · B 2181 |
| `SuppliedCursor` | Prints 1 | A copied array enumerator advances independently | Covered · `samples/StandardSurface/Program.mist:141` · B 2142 |
| `SuppliedExchange` | Prints 1 | Two optional enum compare-exchanges distinguish absence from an occupied slot | Covered · `samples/EnumObjects/Program.mist:117` · B 3553 |
| `SuppliedList` | Prints 4 | Removing owned list elements releases them while clearing readonly loans leaves cleanup to the lender | Covered · `samples/StandardList/Program.mist:5,158` · B 3725,3784–3787 |
| `SuppliedOperator` | Prints 1 | Arithmetic following fallible division passes through success and error | Covered · `samples/ProofArithmetic/Program.mist:89,92` · B 2807,2808 |
| `SuppliedQuery` | Prints 1 | A quoted Where predicate is visible in the query text and executes against its input | Covered · `samples/DropSemantics/Program.mist:372,375` · B 1633,1634 |
| `SuppliedQueryBlock` | Refused `MIST0736` | A quoted predicate has a statement effect before returning | Tested · R17 |
| `SuppliedQueryChain` | Prints 1 | Chain two captured query predicates and observe the count after both filters | New · `CSharpInteropV2` |

### Unions and suspension

| Program | Run | Observable behavior or limit | Decision and evidence |
|---|---|---|---|
| `UnionsCases` | Prints 5 | Explicit outcomes for identical types and a successful optional payload including absence | Covered · `samples/ResultFoundation/Cases.mist:285,286,289,290` · B 2635–2638 |
| `UnionsEndings` | Prints 5 | Only present and active resource alternatives owe cleanup across parameters and scope exit | New · `ResourceTransfer` |
| `UnionsFunction` | Prints 1 | A function held in a union can be narrowed and invoked | Covered · `samples/RuntimeDependentValues/ClosingUnions.mist:60` · B 3419 |
| `UnionsHeld` | Prints 11 | Preserve optional zero through boxing, recover a concrete generic through an unknown view and widen a union before refinement | New · `OpenUnions` |
| `UnionsResults` | Prints 5 | Propagation evaluates its input once and skips the remaining work on error | Covered · `samples/ResultFoundation/Cases.mist:278,279,280,281` · B 2628–2631 |
| `UnionsStorage` | Prints 3 | A conditional struct mutation persists through boxing while an empty optional boxes as absence | New · `OptionalTypes` |
| `UnionsTests` | Prints 3 | A derived union case survives narrowing and a mismatching sized array cast produces absence | New · `AsOperator` |
| `UnionsTypes` | Prints 2 | Capture a resultless invocation as a printable unit value | Covered · `samples/VoidType/VoidDemo.mist:53` · B 440 |
| `UnionsUnit` | Prints 5 | Propagate a unit success and skip subsequent effects on failure | Covered · `samples/ResultFoundation/Cases.mist:291,292,293,294` · B 2639–2643 |
| `UnknownViewWrites` | Prints 3 | Write one and three levels into struct fields through an unknown view and observe the original object | New · `UnknownType` |
| `WaitInGetter` | Prints 1 | A computed class property implicitly waits for its result | New · `StructuredConcurrency` |
| `WaitingFunctionToSuppliedCode` | Prints 5 | Compare direct invocation and a synchronous CLR parallel callback containing a wait | New · `StructuredConcurrency` |
| `WaitsCalls` | Prints 2 | Pass waiting and immediate functions with the same signature through separate callers | New · `FirstClassFunctions` |
| `WaitsConstructor` | Prints 2 | A delegating constructor waits before the initialized field becomes visible | New · `StructuredConcurrency` |
| `WaitsPack` | Prints 1 | An empty pack precedes a returned ref that rebinds a local and follows a later write | New · `Variadics` |
| `WaitsView` | Prints 2 | A readonly call works on both a direct unknown closing and a widened concrete receiver | New · `UnknownType` |
| `WritingWait` | Prints 1 | A waiting struct mutation survives dispatch through a boxed abstract and through a constrained parameter | New · `StructuredConcurrency` |

## Refusal tests

Each R number names the test on the reporting decision. Paths start at `Test/Mist.Tests/`. The direct growth tests include both direct and mutual calls. The pack cases here grow **types** inside or alongside a pack, even where width changes initially. The separate width-only diagnostic is not the result observed here.

| Key | Tier | Test | File |
|---|---:|---|---|
| R1 | 2 | `RuntimeTypeTests.ATypeObjectCannotCarryACapturedValue` | `ProgramAnalysis/RuntimeTypeTests.cs:62` |
| R2 | 1 | `FunctionStorageTests.OnlyInputsCountTowardTheBuiltInDelegateCeiling` | `Backend/Emitter/Storage/FunctionStorageTests.cs:14` |
| R3 | 1 | `ClrDeclarationTests.OnlyTheClrFlagsMarkerIsRefused` | `ProgramAnalysis/ClrDeclarationTests.cs:19` |
| R4 | 1 | `ClrDeclarationTests.AWithBlockCanAdaptMistSourceAcrossProjects` | `ProgramAnalysis/ClrDeclarationTests.cs:32` |
| R5 | 2 | `ClosingPathTests.GrowthThroughOneOrTwoMethodsEndsAtTheRepeatedUse` | `Backend/Emitter/Declarations/ClosingPathTests.cs:93` |
| R6 | 2 | `AnonymousTypeArgumentSiteTests.ACallIsReportedAtItselfWithTheTypeAndTheParameter` | `ProgramAnalysis/AnonymousTypeArgumentSiteTests.cs:29` |
| R7 | 2 | `ClosingPathTests.ARecursiveFieldIsCheckedEvenBeforeAnyBodyIsQueued` | `Backend/Emitter/Declarations/ClosingPathTests.cs:163` |
| R8 | 2 | `ClosingPathTests.AccessorCopiesRetainTheIdentityOfTheProperty` | `Backend/Emitter/Declarations/ClosingPathTests.cs:151` |
| R9 | 2 | `ClosingPathTests.NestingInsideAPackAfterItsWidthSettlesIsTypeGrowth` | `Backend/Emitter/Declarations/ClosingPathTests.cs:134` |
| R10 | 2 | `ClosingPathTests.ARefinementCannotHideGrowthFromDiscoveryOrTheCensus` | `Backend/Emitter/Declarations/ClosingPathTests.cs:64` |
| R11 | 2 | `ClosingPathTests.IndependentExpansionsStopAtTheirOwnLimitsAndReportTheLastInQueueOrder` | `Backend/Emitter/Declarations/ClosingPathTests.cs:78` |
| R12 | 1 | `RuntimeTypeTests.EachUnionEntryThatCanPassMustEstablishTheGenericArgumentLength` | `ProgramAnalysis/RuntimeTypeTests.cs:136` |
| R13 | 2 | `RuntimeTypeTests.AsChecksAnInnerLengthOnlyWhenItTestsTheValue` | `ProgramAnalysis/RuntimeTypeTests.cs:123` |
| R14 | 2 | `RuntimeTypeTests.TestingAnUnknownSequenceRefusesOnlyAnUnobservedInnerLength` | `ProgramAnalysis/RuntimeTypeTests.cs:99` |
| R15 | 2 | `PackedComparisonTests.ANonBooleanComponentIsRefusedAtTheComparison` | `ProgramAnalysis/Packed/PackedComparisonTests.cs:20` |
| R16 | 1 | `EnumStorageTests.FlagTablesRefuseTheFirstBitPastTheArrayElementLimitAtTheLength` | `Backend/Emitter/Storage/EnumStorageTests.cs:37` |
| R17 | 1 | `TreeCleanupTests.AQuotedFunctionWithAnEffectBeforeTheResultIsRefused` | `Backend/Emitter/Cleanup/TreeCleanupTests.cs:165` |

## Counts

| Already covered | New valid behavior | Refusals with a test | Refusals without one | Nothing new | Total |
|---:|---:|---:|---:|---:|---:|
| 52 | 160 | 41 | 0 | 40 | 293 |

Refusals by diagnostic were `MIST0013` × 3, `MIST0019` × 1, `MIST0027` × 30, `MIST0028` × 1, `MIST0492` × 1, `MIST0690` × 1, `MIST0702` × 1, `MIST0732` × 1, `MIST0733` × 1, `MIST0736` × 1.

## Sample plan

Each row groups material for one feature. Combine the listed observations into a small demonstration. A group with several programs can use the same objects and trace across calls. The two proposed new sample names are marked **new**. The entry-point row is a standalone exception.

| Destination | What the output should distinguish | Member programs |
|---|---|---|
| `CollectionInitializers` **new** | Expose custom Add order through the accumulated value | `CallsInitializer` |
| `EvaluationOrder` **new** | Read a value before and after a mutating operand. Include a skipped operand and a thrown one, then repeat on struct locations | `CaptureInArgument`, `FoldControlEagerParts`, `FoldControlLazyArguments`, `FoldControlLoopTests`, `FoldControlThrowBetween`, `FoldStructElementIndex`, `FoldStructFieldHolder`, `FoldStructReceiverCopy`, `FoldStructSelfArgument`, `FoldWriteShortCircuit`, `L00`, `L01`, `L03`, `ReadOtherKinds`, `ReadStructSelf`, `ReferenceInArgument`, `StoreInArgument` |
| `ArrayLiterals` | Trace factory and conversion calls, then break early and check aliases | `ArrayConverted`, `ArrayFactory` |
| `AsOperator` | Compare successful derived narrowing with sized cast failure | `UnionsTests` |
| `AsyncDropChaining` | Show where cleanup begins relative to return and caller progress | `CleanupThatWaits` |
| `AutomaticClone` | Use a callee that changes a child and compare copies around an argument with side effects | `CopiesAtCalls`, `FoldOwnedCopyBetweenCalls`, `FunctionsCopy`, `L02` |
| `CastOperators` | Make the conversion depend on the closing value | `ConversionsDeclared` |
| `ClrFlags` | Contrast exact and subset patterns while retaining unnamed bits | `EnumClr` |
| `ClrSlotFilling` | Invoke generic and ordinary CLR interfaces on one object | `GenericsContracts` |
| `CompoundAssignment` | Make the right side change the selected value or holder | `FoldWriteStruct`, `PropertyHolder` |
| `CSharpInteropV2` | Exercise CLR constructors and writable members, then compare counts from one and two filters | `ClosingsInterop`, `GenericsSupplied`, `PropertySupplied`, `SuppliedQueryChain` |
| `DropSemantics` | Track identities through first stores, replacements, delegation and partial failure | `ConstructionStates`, `ConstructorThatThrows`, `FoldOwnedDelegationSwapped`, `PropertyEnding`, `SessionFromStorage` |
| `EnumObjects` | Count computed initializers and show the first reverse lookup for ties | `EnumPayloads` |
| `Enums` | Show cross-type payload matches and nested defaults | `EnumComparisons`, `JoinedNested` |
| `ExplicitClosingImplementations` | Check struct mutation through the qualified property and through an abstract view | `ClosingsSlots`, `DeclaredQualified` |
| `FirstClassFunctions` | Contrast captured class and struct state and call immediate and waiting functions | `CallsFunctions`, `ReadSelfCaptured`, `WaitsCalls` |
| `GenericConstraints` | Carry distinct data through a finite chain of constrained calls | `LandCreateStop`, `LandForward`, `LandGuardClass`, `LandGuardStruct`, `LandRelation`, `LandSameOuter` |
| `GenericExtensionMethods` | Exercise deeper receivers and union-valued sibling members | `LandGetter`, `LandMethods`, `LandSiblings` |
| `GenericTypes` | Show which closures share counters and which finite recursive calls reuse a type | `LandRefineLoop`, `LandRefineStorage`, `LandReorder`, `LandReset` |
| `Inheritance` | Trace side effects before the base and derived bodies | `FunctionsDelegation` |
| `InheritedGenericMembers` | Write through a base view and read from the leaf | `DeclaredInheritance` |
| `LendableComposites` | Read back loan mutations through abstract, optional and open receivers | `FunctionsLoans`, `ReadLentSlot`, `ReadLentStruct` |
| `LocalFunctions` | Read the current ambient binding and captured value on successive invocations | `FunctionsLocal`, `Joined2LocalContext` |
| `NestedGenericTypes` | Use an enclosing argument through a nested enum and an owner closed over its own nested type | `GenericsEnum`, `LandNestedCalled` |
| `NewtypeClones` | Observe generic private state and construction count | `DeclaredCopies` |
| `OpenUnions` | Read the active case through nested, stabilized and widened alternatives | `LandFour`, `LandUnionStable`, `UnionsHeld` |
| `OperatorOverloads` | Show compound arithmetic invoking the user operator | `DeclaredOperators` |
| `OptionalDefaultability` | Read independent nested defaults and order statics using only live initializers | `ClosingsDefaults`, `GenericsDefaults`, `StaticOverride` |
| `OptionalTypes` | Trace widening, formatted absence and mutations before boxing | `ConversionsRoutes`, `OptionalText`, `UnionsStorage` |
| `OverloadedIndexers` | Trace keys and receivers through abstract, inherited, overloaded and ref accesses | `IndexerContract`, `IndexerOffset`, `IndexerOrder`, `IndexerReference`, `IndexerStruct`, `JoinedIndex` |
| `Overloading` | Contrast selection in a generic body with selection at a closed call site | `RoutesMembers` |
| `Ownership` | Trace early return and retained locations during exchange | `OwnedTypes`, `ReadSwapHolder` |
| `PackedTypes` | Show a numeric round trip and both invalid encodings | `RoutesPacked` |
| `PatternMatching` | Count reads across alternatives and compare a saved subject with a mutated one | `FoldControlObservedSwitch`, `L05`, `L06`, `ReadStructSelfSubject` |
| `Properties` | Trace custom accessors and read back the displaced value | `PropertyContract`, `PropertyStorage` |
| `PropertyInitializers` | Count reads and writes on repeated coalescing assignment | `PropertyInitializer` |
| `RangesAndIndices` | Compare a mutable window with an independent copy | `ArrayViews` |
| `RefParameters` | Show aliasing and write through the actual returned location | `CallsRefs`, `FoldWriteAlias`, `PropertyReference`, `ReadReferenceSlot` |
| `RefStructs` | Follow writes, base projections and inherited defaults on stack values | `DeclaredStack`, `IntrinsicSpan`, `StackDefaults` |
| `RegexLiterals` | Compare matched text, full input and optional conversion targets | `ConvertedPattern`, `PatternsRegex` |
| `ResourceTransfer` | Trace release of the active alternative only | `UnionsEndings` |
| `ResultFoundation` | Iterate a returned list only on success | `Joined2ResultList` |
| `RuntimeDependentValues` | Follow slot values through copies, construction, keyed statics, tests and reordered effects | `CallsStorage`, `CarrierThenWrite`, `ContextsConstruction`, `ContextsKeys`, `ContextsOrder`, `ConversionsIdentity`, `ConversionsStorage`, `FoldOwnedCarrierBetweenSwaps`, `Joined2RuntimeDefault`, `Joined3Local`, `PatternsBoxed` |
| `SizedSequencePatterns` | Count only demanded reads and slices | `PatternsReads` |
| `SliceableTypes` | Pass a stored range to a memory slice | `ClosingsSlices` |
| `StampableTypes` | Read dependent and blank elements through readonly stack views | `ArraySlots`, `ArrayStamp` |
| `StandardList` | Exercise a derived list, nested values and the concrete cursor | `GenericsClosed`, `GenericsNested` |
| `StructInheritance` | Compare derived and copied base state, including intrinsic bases | `FoldStructInheritedBump`, `InheritedDefault`, `IntrinsicGrandchild`, `IntrinsicIndex`, `IntrinsicInteger` |
| `StructuredConcurrency` | Trace the chosen receiver, call count and final field on each side of suspension | `ChosenPlaceAcrossWait`, `FoldOwnedAwaitedReads`, `FunctionsAsync`, `FunctionsWait`, `Joined3Async`, `MappedWait`, `PlacesAcrossWaits`, `StructMemberThatWaits`, `WaitInGetter`, `WaitingFunctionToSuppliedCode`, `WaitsConstructor`, `WritingWait` |
| `StructuredContext` | Trace the lifetimes of borrowed and owned installations | `ContextsRelease` |
| `TopLevelStatements` | Keep the implicit argument check standalone. Entry selection lies outside the composed demo | `FunctionsEntry` |
| `TuplePatternMatching` | Use one component to narrow another and test lengths after boxing | `PatternsCorrelation`, `PatternsTuples` |
| `Tuples` | Count the producer and inspect typed components after widening | `Joined3Tuple` |
| `TypeValues` | Compare displayed type arguments with different runtime slots | `ErasedText` |
| `UnknownType` | Write nested fields and call readonly members through widened views | `UnknownViewWrites`, `WaitsView` |
| `Variadics` | Combine field writes, single evaluation of spreads and a ref following an empty pack | `CallsPackStorage`, `CallsPacks`, `Joined2UnionSpread`, `WaitsPack` |
| `VariadicSpecialization` | Inspect pack types and actually read finite recursive links after the pack resets | `ClosingsTypePack`, `LandClrPack`, `LandResetPack`, `LandResetSpread` |

## Refusals without a test

None at the reporting-rule level. Keep these inputs out of the samples. The 30 growth refusals share six tests on the decision, including one that checks which independent expansion is reported. Those tests do not enumerate every wrapper spelling or graph topology.
