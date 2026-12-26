# One copy per closing

**110 of 119 samples matched their output when run separately.** Eight stopped in Roslyn and one exposed the generated names. The combined program matched its baseline with the switch off. With copying on it stopped at C# compilation. No combined stdout comparison is possible in that mode.

The strongest limit is the assumption of a finite set of closings. An unused method on an otherwise useful type can force an infinite family. Runtime values need a separate route, and a closed-world list of copies cannot provide an open public .NET API. Even for finite programs, copying leaves hidden parameters in the generated C# and sometimes multiplies them.

## Experiment

I used the existing whole-program `UnionSpecialization` planner. Set `MIST_SPIKE_SPECIALIZE_ALL=1` before starting the CLI to add seeds. With the variable unset the ordinary selection rules apply. The experiment covers emitted Mist member types, their generic methods, operators through the existing path, and generic extensions. The block's arguments travel with each method or getter. A block still gets a non-generic C# holder. Projected CLR types, erased aliases and types supplied by the target have no Mist declaration to copy.

I first seeded everything in the source model. Even [GenericTypes](../../../samples/GenericTypes) hit `MIST0027` on the intrinsic `Task<TResult>.WhenAll` as it reached `Task<TResult[]>`. Using the emitter's declaration filter removed that spurious family. [Growth](Growth/Program.mist) demonstrates the same problem on a real emitted type.

The planner normalizes value-routed slots out of the key. A mixed declaration can therefore copy its type arguments and keep a hidden value. I also withheld extra seeds for declarations with a closing whose argument contains a routed type. This is conservative at **declaration** granularity. A single such use can keep even literal uses shared. Existing mandatory copies and propagation still apply. This is a limit of the experiment for mixed families. It does not implement simultaneous shared and copied entry points for one declaration.

## Output

I ran each reference in [the manifest](../../../samples/AllFeaturesV2/mist.toml) separately with both settings, comparing exit status, stderr and stdout bytes. Four lack a standalone entry point. For `ClrRefReadonly`, `Tuples`, `TypeAliases` and `TypeUnions` I used temporary referencing projects whose only action was to call the same `Program.RunDemo()` as the orchestrator. All 119 controls ran cleanly. For 118, the entire control output also occurs in [the baseline](../../../samples/__baselines__/AllFeaturesV2.out). `TopLevelStatements` has a different standalone entry point, so its comparison uses the standalone control. The separate `Testing` library is outside this manifest.

### Matching samples

See [SAMPLES.tsv](SAMPLES.tsv) for individual output lengths, generated sizes and error counts.

- [AbstractTypes](../../../samples/AbstractTypes), [AdhocRefinementConstraints](../../../samples/AdhocRefinementConstraints), [AnonymousTypes](../../../samples/AnonymousTypes), [ArityOverloads](../../../samples/ArityOverloads), [ArrayBoundsFlowAnalysis](../../../samples/ArrayBoundsFlowAnalysis), [ArrayLiterals](../../../samples/ArrayLiterals), [AsOperator](../../../samples/AsOperator), [AssemblyTypeProvider](../../../samples/AssemblyTypeProvider), [AssociatedTypes](../../../samples/AssociatedTypes), [AsyncDropChaining](../../../samples/AsyncDropChaining)
- [Attributes](../../../samples/Attributes), [BitwiseOperators](../../../samples/BitwiseOperators), [CSharpInteropV2](../../../samples/CSharpInteropV2), [CastOperators](../../../samples/CastOperators), [Classes](../../../samples/Classes), [ClosedOperators](../../../samples/ClosedOperators), [ClrCallContracts](../../../samples/ClrCallContracts), [ClrCatch](../../../samples/ClrCatch), [ClrFlags](../../../samples/ClrFlags), [ClrRefInterop](../../../samples/ClrRefInterop)
- [ClrRefReadonly](../../../samples/ClrRefReadonly), [ClrSlotFilling](../../../samples/ClrSlotFilling), [CompoundAssignment](../../../samples/CompoundAssignment), [DefaultKeyword](../../../samples/DefaultKeyword), [DefiniteAssignment](../../../samples/DefiniteAssignment), [DelegateFuncConversion](../../../samples/DelegateFuncConversion), [DependentTypeRefinementConstraints](../../../samples/DependentTypeRefinementConstraints), [DependentTypes](../../../samples/DependentTypes), [DisposableDropInterop](../../../samples/DisposableDropInterop), [DropSemantics](../../../samples/DropSemantics)
- [EnumObjects](../../../samples/EnumObjects), [EnumReadonlyRestriction](../../../samples/EnumReadonlyRestriction), [EnumTypeArguments](../../../samples/EnumTypeArguments), [Enums](../../../samples/Enums), [ExplicitClosingImplementations](../../../samples/ExplicitClosingImplementations), [ExtensionMethodBinding](../../../samples/ExtensionMethodBinding), [ExtensionMethods](../../../samples/ExtensionMethods), [FlowFacts](../../../samples/FlowFacts), [FullAccessibilityModel](../../../samples/FullAccessibilityModel), [GenericAbstractMembers](../../../samples/GenericAbstractMembers)
- [GenericConstraints](../../../samples/GenericConstraints), [GenericOptionals](../../../samples/GenericOptionals), [GenericSelfReceivers](../../../samples/GenericSelfReceivers), [GenericTypes](../../../samples/GenericTypes), [GlobalUsings](../../../samples/GlobalUsings), [HelloMist](../../../samples/HelloMist), [Inheritance](../../../samples/Inheritance), [InheritedGenericMembers](../../../samples/InheritedGenericMembers), [Iterators](../../../samples/Iterators), [LendableComposites](../../../samples/LendableComposites)
- [LocalFunctions](../../../samples/LocalFunctions), [NamedAllocationElements](../../../samples/NamedAllocationElements), [Namespaces](../../../samples/Namespaces), [NestedBlockNamespaces](../../../samples/NestedBlockNamespaces), [NestedGenericTypes](../../../samples/NestedGenericTypes), [NestedScoping](../../../samples/NestedScoping), [NewtypeClones](../../../samples/NewtypeClones), [Newtypes](../../../samples/Newtypes), [OpenUnions](../../../samples/OpenUnions), [OperatorOverloads](../../../samples/OperatorOverloads)
- [OptionalDefaultability](../../../samples/OptionalDefaultability), [OptionalTypeParameters](../../../samples/OptionalTypeParameters), [OptionalTypes](../../../samples/OptionalTypes), [OverloadedIndexers](../../../samples/OverloadedIndexers), [Overloading](../../../samples/Overloading), [PackedTypes](../../../samples/PackedTypes), [PatternMatching](../../../samples/PatternMatching), [Primitives](../../../samples/Primitives), [ProofArithmetic](../../../samples/ProofArithmetic), [Properties](../../../samples/Properties)
- [PropertyInitializers](../../../samples/PropertyInitializers), [Purity](../../../samples/Purity), [QualifiedArrayStorage](../../../samples/QualifiedArrayStorage), [RangesAndIndices](../../../samples/RangesAndIndices), [ReadonlyContexts](../../../samples/ReadonlyContexts), [ReadonlyLocals](../../../samples/ReadonlyLocals), [RefParameters](../../../samples/RefParameters), [RefStructs](../../../samples/RefStructs), [RefinementComparison](../../../samples/RefinementComparison), [RefinementTypes](../../../samples/RefinementTypes)
- [RegexLiterals](../../../samples/RegexLiterals), [ResourceTransfer](../../../samples/ResourceTransfer), [ResultFoundation](../../../samples/ResultFoundation), [ShapeAbstracts](../../../samples/ShapeAbstracts), [Simpliest](../../../samples/Simpliest), [SizedSequencePatterns](../../../samples/SizedSequencePatterns), [SliceableTypes](../../../samples/SliceableTypes), [SourceList](../../../samples/SourceList), [StackOnlyTypes](../../../samples/StackOnlyTypes), [StampableTypes](../../../samples/StampableTypes)
- [StandardList](../../../samples/StandardList), [StandardSurface](../../../samples/StandardSurface), [StormAnonymousGroups](../../../samples/StormAnonymousGroups), [StructInheritance](../../../samples/StructInheritance), [StructuredConcurrency](../../../samples/StructuredConcurrency), [StructuredContext](../../../samples/StructuredContext), [SubstructuralFieldDiscipline](../../../samples/SubstructuralFieldDiscipline), [SwitchExpressions](../../../samples/SwitchExpressions), [TargetTypedNew](../../../samples/TargetTypedNew), [TopLevelStatements](../../../samples/TopLevelStatements)
- [TuplePatternMatching](../../../samples/TuplePatternMatching), [Tuples](../../../samples/Tuples), [TypeAliases](../../../samples/TypeAliases), [TypeArgumentInference](../../../samples/TypeArgumentInference), [TypeUnions](../../../samples/TypeUnions), [TypeValues](../../../samples/TypeValues), [UnknownReadonlySemantics](../../../samples/UnknownReadonlySemantics), [UnknownType](../../../samples/UnknownType), [VoidType](../../../samples/VoidType), [VoidValueLiteral](../../../samples/VoidValueLiteral)

### Separate failures

| Samples | Observed with copying |
| --- | --- |
| AutomaticClone, Ownership | Missing open clone interface and consequent invalid clone calls |
| CallableInference, FirstClassFunctions | Value-returning delegate becomes an action |
| ConstructorConstraintSignatures | Duplicate constructor factory |
| RuntimeDependentValues | Default method copies, explicit implementations and void callbacks |
| Variadics, VariadicSpecialization | Incompatible tuple tests, lost pack element types and calls |
| GenericExtensionMethods | Compiled and ran. Only the four `stated`, `widened`, `inferred` and `group` lines changed. For example, ``Shelf`1[GenericExtensionMethods.Animal]`` became `Shelf__GenericExtensionMethods_Animal`. |

The failures depend on the other assemblies present. In the combined model a routed argument keeps `Standard.IClonable<T>` shared. The two standalone clone failures disappear. The combined build produces no executable, so the evidence for the type-name change comes from the standalone run.

### Combined run

The control produced 3,863 lines, byte-identical to the baseline (SHA-256 `2a07f1aea9bc67700f4085ec700e683ebd557c65060a595d0ef22d790739cb52`). With the switch on, the compiler wrote the C# and returned exit 1 with **51 errors**. These are occurrences, including follow-on errors. The six groups account for all of them.

| Obstacle | Location | Native errors | Count |
| --- | --- | --- | ---: |
| Void as a delegate result | FirstClassFunctions (3), CallableInference (2), RuntimeDependentValues/ClosingRoutedCalls (2) | CS0029, CS1503, CS8030 | 7 |
| Constructor factory collision | ConstructorConstraintSignatures | CS0111, CS0121 | 3 |
| Invalid receiver and method pairs | RuntimeDependentValues/ClosingConversions | CS0029, CS0030, CS1662 | 20 |
| Generic forwarding to a copied default | RuntimeDependentValues/ClosingConversions | CS0539, CS0308 | 6 |
| Impossible closed tuple type test | Variadics | CS8121 | 4 |
| Pack bindings and wrong-width branches | VariadicSpecialization/PackPatterns | CS0266, CS1501, CS1503, CS0103 | 11 |

The associated-type adjustment removed eight errors from the 59-error run. No sample, baseline, diagnostic gate or generated C# was edited to get these results.

## Small programs and causes

Each link opens the whole program. Its directory contains a manifest. The controls all ran. The diagnostic numbers below are Roslyn's native codes where the CLI reports `MIST0003`.

### Limits of the idea

- [Growth](Growth/Program.mist) prints `7` with sharing. Copying stops with `MIST0027`. The signature of `Next` turns `Nest<int>` into `Nest<int[]>` and repeats even though the program only calls `Read`. Emitting every member of every closing cannot finish. A different reachability policy could avoid this particular unused edge.
- [Names](Names/Program.mist) changes ``Names.Box`1[System.Int32]`` to `Names.Box__Standard_Int32`. The default string representation exposes CLR identity. An unrelated named class has a different identity even if all its fields and methods behave identically.
- [RuntimeSlot](RuntimeSlot/Program.mist) prints `4` in both final modes. Seeding the outer generic unconditionally left no way to get the length into the default of the element. Before the routed-argument guard, the combined run reported `MIST0499` three times in `ClosingOperations.mist` at lines 57, 321 and 325 for `TypeWitness`, `Blank` and `BlankStack`. The final emitted `Blank<T>` takes `MistClosing<T>`. Some runtime representation is necessary. Keeping all closings of that declaration shared is a choice of this spike.

### Limits of today's copy machinery

- [CloneContract](CloneContract/Program.mist) prints `3` off. On, `CS0246` and `CS0120` follow. The generated base list still names `IClonable<Node>` after the declaration becomes a family of named interfaces. The generic clone helper also uses an open interface in a type test and with `MakeGenericType`. The helper needs a runtime contract.
- [VoidResult](VoidResult/Program.mist) prints `3` and `result=Void` off. On, `CS0029` and `CS8030` follow. The copied method returns the data value `Standard.Void`, while substituting the same closing into the function type produces `Action`. The lambda returns a value and the call no longer does. Passing a function value instead gives `CS1503` in `CallableInference`.
- [Factories](Factories/Program.mist) prints `7` and `x` off. On, `CS0111` and `CS0121` follow. One constraint demands a factory taking `int` and another demands one taking the box's parameter. Both are emitted on the same copy as `__New(int)`. Distinct demands need reconciliation after substitution.
- [DefaultSlot](DefaultSlot/Program.mist) prints `a` and `3` off. On, `CS0029` follows. The planner collects method arguments independently of the enclosing receiver. Both receivers get both methods. The string receiver gets a body returning an integer and vice versa. Casts and deferred lambdas in the sample add `CS0030` and `CS1662`.
- [RoutedDefault](RoutedDefault/Program.mist) prints `a` off. On, `CS0539` and `CS0308` occur even with one receiver. The explicit interface implementation still declares `Copy<T>` and forwards type arguments while both the slot and the restated method have become non-generic. The hidden value route must agree with the copy naming and signature.
- [PackTest](PackTest/Program.mist) prints `2` off. On, `CS8121` follows. Substituting concrete elements makes the tuple statically incompatible with the tested tuple. Roslyn rejects a test that the width-based body could execute and answer false.
- [PackElement](PackElement/Program.mist) prints `1x` and `other` off. On, `CS0266`, `CS1503` and `CS0103` follow. `PackTuplePatterns` reads width from the active monomorph. A closing copy alone gives it no such scope. Bindings become `object` while the body expects concrete elements. The wrong-width branch also survives with a call to the missing generic `Same`. In the sample an invariant-culture `ToString` call on such an object gives `CS1501`.
- [Associated](Associated/Program.mist) prints `4` in both final modes. Initially it failed with `CS0246`. The interface lifts an associated type into an extra C# parameter. Using both arguments to look up the copy left the conformer naming `IBox<int, Box.Item>`. Splitting at the Mist arity now produces `IBox__Standard_Int32<Box.Item>` and restored the entire `AssociatedTypes` sample.

## Size and time

The combined output grew by **4,353 lines (5.5%) and 208,998 bytes (7.4%)**. File count fell by one. Most copies share their original source file. Both `GenericTypes` and the larger `SourceList` completed in both modes.

| Program | Switch | Files | Lines | Bytes | Emission ms | C# compile ms | Result |
| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| GenericTypes | Off | 18 | 2,359 | 82,570 | 624 | 468 | Matched |
| GenericTypes | On | 16 | 2,302 | 76,117 | 627 | 440 | Matched |
| SourceList | Off | 19 | 6,448 | 196,001 | 955 | 512 | Matched |
| SourceList | On | 18 | 6,562 | 195,898 | 968 | 506 | Matched |
| AllFeaturesV2 | Off | 248 | 78,591 | 2,805,861 | 4,822 | 1,349 | Matched |
| AllFeaturesV2 | On | 247 | 82,944 | 3,014,859 | 4,687 | 854 | 51 errors |

Fresh CLI processes, Debug build, macOS arm64, .NET SDK 10.0.113, background priority. Each row counts the `.cs` files under a fresh `out`, including support files, physical lines including blanks and bytes on disk. The times are medians of three serial runs per setting, alternating the starting setting between pairs. Emission measures `Transpile` through writing the sources and project. Compilation covers the in-process C# driver call, including reference setup and output handling. The timers exclude the plan dump and inspection of Roslyn trees. Lightweight counting, JIT and host load still affect them. Frontend work and program execution are outside both timers. **The failed compile ends before deployment. Its time cannot establish a speedup.**

### Forms and closings

[CLOSINGS.tsv](CLOSINGS.tsv) gives both modes for all 509 generic declaration rows in the combined model. An extension row is one member with its block parameters included. Projected ownership variants are separate rows. The two pairs of same-signature overloads in `EnumTypeArguments` are identified by their constraints.

| Planner route | Declarations off | Forms off | Closings off | Declarations on | Forms on | Closings on |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Shared | 392 | 392 | 2,151 | 134 | 134 | 1,772 |
| Width | 29 | 55 | 63 | 0 | 0 | 0 |
| Per closing | 88 | 175 | 175 | 375 | 641 | 646 |
| Total | 509 | 622 | 2,389 | 509 | 775 | 2,418 |

Forms count logical plans. A shared declaration counts once, a width family once per planned width vector and a copied declaration once per admitted specialization. The copy planner admitted zero instances for 28 declarations off and 31 on. These counts precede final placement, slot restatement and suppression of intrinsic helpers. A method on two receiver copies still has only one row. Its physical definitions can multiply again, as in [DefaultSlot](DefaultSlot/Program.mist).

Closings count distinct closed keys seen in the model plus the plan. Type keys use the planner's normalized instance name. Method keys use the fully qualified argument list, including block arguments. Counts include interned constructions that might never be printed. They omit symbolic calls until the planner closes them. They are neither call counts nor an exhaustive reachability analysis of the shared program. The plan itself can discover more keys. In particular `Standard.IClonable` contributes 1,554 closing keys in each mode. The five excess keys for copied declarations with the switch on are in `Shelf.Kept`, `Outer.Inner`, `LoopTag` and `ClosingRoutedCalls.Load`. Enclosing context and routed arguments affect which keys yield separate copies.

Examples from the combined build follow.

| Declaration | Closings off → on | Forms off → on |
| --- | ---: | ---: |
| GenericTypes.GenericBox | 2 → 2 | 1 → 2 |
| GenericExtensionMethods, Box extension Put | 2 → 2 | 1 → 2 |
| Variadics.Tup | 6 → 6 | 4 → 6 |
| VariadicSpecialization.PackPatterns.Same | 0 → 2 | 1 → 2 |
| RuntimeDependentValues.ClosingOperations.Blank | 2 → 2 | 1 → 1 |

## What still fires

These are **combined-build** counts. They measure decisions or emitted sites, never the number of times a helper was queried. A zero here is specific to this program. The syntax counts include sites in C# that failed compilation.

| Mechanism | Off | On | Unit and remaining use |
| --- | ---: | ---: | --- |
| ClosingWitnesses | 27 | 25 | Hidden `__closing_` parameters. All 25 are in ClosingOperations, including descriptions for tests and stamped storage such as `Blank<T>`. |
| ConstructorWitnesses | 56 | 58 | Hidden `__construct_` parameters. ConstructorConstraintSignatures alone goes from 17 to 25 as constrained factories repeat across copies. |
| DefaultWitnesses | 30 | 34 | Hidden `__default_` parameters including default constraints. StampableTypes grows from 3 to 9. Factories still thread element defaults into storage. |
| ContextKeyWitnesses | 11 | 19 | Hidden `__context_` parameters. StructuredContext repeats the exact key channel for copies such as `GetGeneric<int>` and `GetGeneric<string>`. |
| ZeroedFactories | 0 | 0 | Reads of `Supplied` or `Of` on the four generated factory registries. |
| HeldFactories | 0 | 0 | Fields stored in a `MistHeldFactory` wrapper. |
| StampInstantiations | 1,849 | 1,851 | Distinct candidate type names entering the instance map before the final reachability filter. It still enumerates potential storage defaults and factory holders, including open candidates. |
| StampRepresentation | 0 | 0 | Stampable parameters selected for managed representation. |
| StorageStamping | 7 | 6 | `MistStamp` calls. Four allocation fills remain in StampableTypes and two support lookups remain for defaults and statics. |
| SlotSensitivity | 2,272 | 2,272 | Parameters marked by discovery, including tests, storage, statics and forwarding. Marking precedes deciding which actually need witnesses. |
| MonomorphSet | 70 | 70 | Type and method width vectors discovered, including forwarded pack widths. 57 → 2 entries are outside the copy plan. Among the source rows in CLOSINGS, 55 → 0 width forms remain. Discovery and growth checking still run. |
| HeldUnions | 0 | 0 | Generated `MistUnion.Held` calls. |
| PassedClosings | 0 | 0 | Parameters recorded with a foreign enclosing slot after propagation. |
| DividedSlots | 0 | 0 | Methods found to bring the same slot from distinct origins. Neither run entered this conditional analysis. |

The four witness channels together go from 124 to 136 parameters. Their work is still visible in closed signatures because much of the emitter asks about the original declaration. The clear displacement is the per-width emission of source generics. Even there, pack pattern lowering still depends on the width scope.

## What C# callers lose

[Assembly references, requirement 7](../../../specs/csharp-and-assembly-references/requirements.md#requirement-7-one-identity-through-facades) forwards the public types Roslyn actually declares, including arity and nested identities. A C# consumer loses the open definition of `Box<T>`. It cannot mention `Box<U>` in its own generic API, use `typeof(Box<>)`, or choose a new closing after the Mist build. Even a known closing has a generated name. A previously compiled reference to the generic metadata identity cannot bind to that unrelated class, and different whole-program builds may supply different sets. [Interop v2](../../../specs/csharp-interop-v2/requirements.md) covers consuming CLR assemblies and projecting their members into Mist. It supplies no reverse mapping that would restore the missing public definition.

## Reproduce

Use an SDK 10 shell from the repository root. I initialized the Storm submodule at the pinned commit and used a temporary local SDK selection. The timed runs and combined measurements use `95b97c19e`. The standalone sweep used the same selection logic before a formatting fix changed the switch field to a read-only property. The initial off controls predate the measurement hooks. The four temporary hosts ran with the hooks. On macOS I ran the builds and programs at background priority.

```sh
taskpolicy -a dotnet build Mist.slnx
cli=Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll
unset MIST_SPIKE_SPECIALIZE_ALL
MIST_SPIKE_REPORT="$PWD/off.tsv" taskpolicy -a dotnet "$cli" run samples/AllFeaturesV2 --quiet > off.out
cmp off.out samples/__baselines__/AllFeaturesV2.out
MIST_SPIKE_REPORT="$PWD/on.tsv" MIST_SPIKE_SPECIALIZE_ALL=1 taskpolicy -a dotnet "$cli" run samples/AllFeaturesV2 --quiet
MIST_SPIKE_SPECIALIZE_ALL=1 taskpolicy -a dotnet "$cli" run spikes/backend/specialize-all/Names --quiet
```

Use fresh generated output directories for size comparisons. `MIST_SPIKE_REPORT` is optional and names a file to overwrite. [SpikeReport](../../../Source/Mist/Backends/CSharpTranspiler/Lowering/SpikeReport.cs) writes tab-separated rows. `plan` records declaration, route, forms and closings. `site` records the counted syntax and its location. `error` preserves native diagnostics. Other rows hold individual counters or elapsed milliseconds. A planning refusal can stop before C# inspection. The assignment excluded new tests and the full test run. I did not try to restore all failures or benchmark runtime performance.
