# Staged sample comparison

**124 projects** across both pipelines.

| matches | differs | refused | fails to compile |
| ---: | ---: | ---: | ---: |
| 109 | 0 | 15 | 0 |

Run `spikes/backend/staged/samples.sh` with .NET 10 to regenerate this table. Each executable must exit successfully with byte-identical stdout. Libraries compare build success, except `Testing`, which runs `mist test`. A shared entry-point refusal counts as refused. The [census](CENSUS.md) covers `AllFeaturesV2` separately.

| Project | Staged result | First diagnostic or comparison |
| --- | --- | --- |
| `AbstractTypes` | matches |  |
| `AdhocRefinementConstraints` | matches |  |
| `AnonymousTypes` | matches |  |
| `ArityOverloads` | matches |  |
| `ArrayBoundsFlowAnalysis` | matches |  |
| `ArrayLiterals` | matches |  |
| `AsOperator` | matches |  |
| `AssemblyTypeProvider` | matches |  |
| `AssociatedTypes` | matches |  |
| `AsyncDropChaining` | matches |  |
| `Attributes` | matches |  |
| `AutomaticClone` | matches |  |
| `BitwiseOperators` | matches |  |
| `CSharpInteropV2` | matches |  |
| `CSharpReferences/App` | matches |  |
| `CSharpReferences/Lib` | matches | library builds |
| `CallableInference` | matches |  |
| `CastOperators` | matches |  |
| `Classes` | matches |  |
| `ClosedOperators` | matches |  |
| `ClrCallContracts` | matches |  |
| `ClrCatch` | matches |  |
| `ClrFlags` | matches |  |
| `ClrRefInterop` | matches |  |
| `ClrRefReadonly` | refused | MIST0108: Project 'ClrRefReadonly' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `ClrSlotFilling` | matches |  |
| `CompoundAssignment` | matches |  |
| `ConstructorConstraintSignatures` | matches |  |
| `DefaultKeyword` | matches |  |
| `DefiniteAssignment` | matches |  |
| `DelegateFuncConversion` | matches |  |
| `DependentTypeRefinementConstraints` | matches |  |
| `DependentTypes` | matches |  |
| `DisposableDropInterop` | matches |  |
| `DropSemantics` | refused | MIST0736: The staged pipeline cannot emit query operator requiring a lambda expression tree. |
| `EfCoreMigrations/App` | matches |  |
| `EfCoreMigrations/App.Data` | matches | library builds |
| `EnumObjects` | refused | MIST0736: The staged pipeline cannot emit optional value storage by reference to a supplied generic method. |
| `EnumReadonlyRestriction` | matches |  |
| `EnumTypeArguments` | matches |  |
| `Enums` | matches |  |
| `ExplicitClosingImplementations` | matches |  |
| `ExtensionMethodBinding` | matches |  |
| `ExtensionMethods` | matches |  |
| `FirstClassFunctions` | matches |  |
| `FlowFacts` | matches |  |
| `FullAccessibilityModel` | matches |  |
| `GenericAbstractMembers` | matches |  |
| `GenericConstraints` | matches |  |
| `GenericExtensionMethods` | matches |  |
| `GenericOptionals` | matches |  |
| `GenericSelfReceivers` | matches |  |
| `GenericTypes` | matches |  |
| `GlobalUsings` | matches |  |
| `HelloMist` | matches |  |
| `Inheritance` | matches |  |
| `InheritedGenericMembers` | matches |  |
| `Iterators` | matches |  |
| `LendableComposites` | matches |  |
| `LocalFunctions` | matches |  |
| `NamedAllocationElements` | matches |  |
| `Namespaces` | matches |  |
| `NestedBlockNamespaces` | matches |  |
| `NestedGenericTypes` | matches |  |
| `NestedScoping` | matches |  |
| `NewtypeClones` | refused | MIST0736: The staged pipeline cannot emit supplied member ToUpper on an intrinsic newtype. |
| `Newtypes` | matches |  |
| `OpenUnions` | refused | MIST0736: The staged pipeline cannot emit overloads with identical closed signatures. |
| `OperatorOverloads` | matches |  |
| `OptionalDefaultability` | matches |  |
| `OptionalTypeParameters` | matches |  |
| `OptionalTypes` | matches |  |
| `OverloadedIndexers` | matches |  |
| `Overloading` | matches |  |
| `Ownership` | matches |  |
| `PackedTypes` | refused | MIST0736: The staged pipeline cannot emit conversion: analysis gives no route. |
| `PatternMatching` | matches |  |
| `Primitives` | matches |  |
| `ProofArithmetic` | refused | MIST0736: The staged pipeline cannot emit missing signature for Int32.op_Multiply. |
| `Properties` | matches |  |
| `PropertyInitializers` | matches |  |
| `Purity` | matches |  |
| `QualifiedArrayStorage` | matches |  |
| `RangesAndIndices` | matches |  |
| `ReadonlyContexts` | matches |  |
| `ReadonlyLocals` | matches |  |
| `RefParameters` | matches |  |
| `RefStructs` | matches |  |
| `RefinementComparison` | matches |  |
| `RefinementTypes` | matches |  |
| `RegexLiterals` | matches |  |
| `ResourceTransfer` | matches |  |
| `ResultFoundation` | refused | MIST0736: The staged pipeline cannot emit access: field outside the supported places. |
| `RuntimeDependentValues` | refused | MIST0736: The staged pipeline cannot emit conversion: analysis gives no route. |
| `ShapeAbstracts` | matches |  |
| `Simpliest` | matches |  |
| `SizedSequencePatterns` | matches |  |
| `SliceableTypes` | matches |  |
| `SourceList` | matches |  |
| `StackOnlyTypes` | matches |  |
| `StampableTypes` | matches |  |
| `StandardList` | refused | MIST0736: The staged pipeline cannot emit readonly reference parameter on a target-stored collection. |
| `StandardSurface` | refused | MIST0736: The staged pipeline cannot emit representation of Standard.Array<Int32, unknown>.Enumerator. |
| `StormAnonymousGroups` | matches |  |
| `StructInheritance` | matches |  |
| `StructuredConcurrency` | matches |  |
| `StructuredContext` | matches |  |
| `SubstructuralFieldDiscipline` | refused | MIST0736: The staged pipeline cannot emit wait in a constructor (RelevantTaskHolder<>). |
| `SwitchExpressions` | matches |  |
| `TargetTypedNew` | matches |  |
| `Testing` | matches | tests pass |
| `TopLevelStatements` | matches |  |
| `TuplePatternMatching` | matches |  |
| `Tuples` | refused | MIST0108: Project 'Tuples' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `TypeAliases` | refused | MIST0108: Project 'TypeAliases' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `TypeArgumentInference` | matches |  |
| `TypeUnions` | refused | MIST0108: Project 'TypeUnions' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `TypeValues` | matches |  |
| `UnknownReadonlySemantics` | matches |  |
| `UnknownType` | matches |  |
| `VariadicSpecialization` | matches |  |
| `Variadics` | matches |  |
| `VoidType` | matches |  |
| `VoidValueLiteral` | matches |  |
