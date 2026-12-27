# Staged sample comparison

**124 projects** across both pipelines.

| matches | differs | refused | fails to compile |
| ---: | ---: | ---: | ---: |
| 80 | 0 | 44 | 0 |

Run `spikes/backend/staged/samples.sh` with .NET 10 to regenerate this table. Each executable must exit successfully with byte-identical stdout. Libraries compare build success, except `Testing`, which runs `mist test`. A shared entry-point refusal counts as refused. The [census](CENSUS.md) covers `AllFeaturesV2` separately.

| Project | Staged result | First diagnostic or comparison |
| --- | --- | --- |
| `AbstractTypes` | matches |  |
| `AdhocRefinementConstraints` | matches |  |
| `AnonymousTypes` | refused | MIST0736: The staged pipeline cannot emit type: AnonymousType (local). |
| `ArityOverloads` | matches |  |
| `ArrayBoundsFlowAnalysis` | matches |  |
| `ArrayLiterals` | matches |  |
| `AsOperator` | matches |  |
| `AssemblyTypeProvider` | matches |  |
| `AssociatedTypes` | matches |  |
| `AsyncDropChaining` | matches |  |
| `Attributes` | matches |  |
| `AutomaticClone` | refused | MIST0736: The staged pipeline cannot emit bodyless member Clone. |
| `BitwiseOperators` | refused | MIST0736: The staged pipeline cannot emit pattern: RegexPattern. |
| `CSharpInteropV2` | refused | MIST0736: The staged pipeline cannot emit conversion: closed class to class. |
| `CSharpReferences/App` | matches |  |
| `CSharpReferences/Lib` | matches | library builds |
| `CallableInference` | matches |  |
| `CastOperators` | matches |  |
| `Classes` | matches |  |
| `ClosedOperators` | matches |  |
| `ClrCallContracts` | refused | MIST0736: The staged pipeline cannot emit conversion: primitive to class. |
| `ClrCatch` | refused | MIST0736: The staged pipeline cannot emit call: local function. |
| `ClrFlags` | matches |  |
| `ClrRefInterop` | matches |  |
| `ClrRefReadonly` | refused | MIST0108: Project 'ClrRefReadonly' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `ClrSlotFilling` | matches |  |
| `CompoundAssignment` | matches |  |
| `ConstructorConstraintSignatures` | matches |  |
| `DefaultKeyword` | matches |  |
| `DefiniteAssignment` | matches |  |
| `DelegateFuncConversion` | refused | MIST0736: The staged pipeline cannot emit access: conditional through closed class. |
| `DependentTypeRefinementConstraints` | matches |  |
| `DependentTypes` | refused | MIST0736: The staged pipeline cannot emit access: property with accessor bodies or on an abstract. |
| `DisposableDropInterop` | matches |  |
| `DropSemantics` | refused | MIST0736: The staged pipeline cannot emit release of elements in supplied storage ListʹUnrestricted<SharedResource>. |
| `EfCoreMigrations/App` | refused | MIST0736: The staged pipeline cannot emit call: local function. |
| `EfCoreMigrations/App.Data` | refused | MIST0736: The staged pipeline cannot emit base constructor without a layout. |
| `EnumObjects` | refused | MIST0736: The staged pipeline cannot emit conversion: primitive to class. |
| `EnumReadonlyRestriction` | matches |  |
| `EnumTypeArguments` | matches |  |
| `Enums` | matches |  |
| `ExplicitClosingImplementations` | refused | MIST0736: The staged pipeline cannot emit bodyless member Set_Label. |
| `ExtensionMethodBinding` | matches |  |
| `ExtensionMethods` | matches |  |
| `FirstClassFunctions` | refused | MIST0736: The staged pipeline cannot emit coalescing: over closed class. |
| `FlowFacts` | refused | MIST0736: The staged pipeline cannot emit pattern: RegexPattern. |
| `FullAccessibilityModel` | matches |  |
| `GenericAbstractMembers` | matches |  |
| `GenericConstraints` | matches |  |
| `GenericExtensionMethods` | matches |  |
| `GenericOptionals` | matches |  |
| `GenericSelfReceivers` | refused | MIST0736: The staged pipeline cannot emit call: static member of a generic type no closing is known for. |
| `GenericTypes` | matches |  |
| `GlobalUsings` | matches |  |
| `HelloMist` | matches |  |
| `Inheritance` | matches |  |
| `InheritedGenericMembers` | matches |  |
| `Iterators` | matches |  |
| `LendableComposites` | refused | MIST0736: The staged pipeline cannot emit parameter: an optional or a union of an owned struct lent as its lender's storage. |
| `LocalFunctions` | matches |  |
| `NamedAllocationElements` | matches |  |
| `Namespaces` | matches |  |
| `NestedBlockNamespaces` | matches |  |
| `NestedGenericTypes` | matches |  |
| `NestedScoping` | matches |  |
| `NewtypeClones` | refused | MIST0736: The staged pipeline cannot emit access: static member of a generic type no closing is known for. |
| `Newtypes` | matches |  |
| `OpenUnions` | refused | MIST0736: The staged pipeline cannot emit newtype conversion with readonly, owned or dependent storage. |
| `OperatorOverloads` | matches |  |
| `OptionalDefaultability` | matches |  |
| `OptionalTypeParameters` | matches |  |
| `OptionalTypes` | matches |  |
| `OverloadedIndexers` | matches |  |
| `Overloading` | matches |  |
| `Ownership` | refused | MIST0736: The staged pipeline cannot emit pattern: moving an owned scrutinee. |
| `PackedTypes` | refused | MIST0736: The staged pipeline cannot emit expression: CastExpression. |
| `PatternMatching` | matches |  |
| `Primitives` | matches |  |
| `ProofArithmetic` | refused | MIST0736: The staged pipeline cannot emit call: local function. |
| `Properties` | matches |  |
| `PropertyInitializers` | matches |  |
| `Purity` | matches |  |
| `QualifiedArrayStorage` | refused | MIST0736: The staged pipeline cannot emit expression: AsyncBlockExpression. |
| `RangesAndIndices` | matches |  |
| `ReadonlyContexts` | matches |  |
| `ReadonlyLocals` | matches |  |
| `RefParameters` | matches |  |
| `RefStructs` | matches |  |
| `RefinementComparison` | matches |  |
| `RefinementTypes` | matches |  |
| `RegexLiterals` | refused | MIST0736: The staged pipeline cannot emit expression: RegexLiteralExpression. |
| `ResourceTransfer` | refused | MIST0736: The staged pipeline cannot emit pattern: moving an owned scrutinee. |
| `ResultFoundation` | refused | MIST0736: The staged pipeline cannot emit call: local function. |
| `RuntimeDependentValues` | refused | MIST0736: The staged pipeline cannot emit pattern: type test through a union, a refinement or dependent captures. |
| `ShapeAbstracts` | matches |  |
| `Simpliest` | matches |  |
| `SizedSequencePatterns` | refused | MIST0736: The staged pipeline cannot emit pattern: tuple over a tuple value. |
| `SliceableTypes` | refused | MIST0736: The staged pipeline cannot emit expression: IndexExpression. |
| `SourceList` | refused | MIST0736: The staged pipeline cannot emit discard of CsElement. |
| `StackOnlyTypes` | matches |  |
| `StampableTypes` | refused | MIST0736: The staged pipeline cannot emit call: open argument slot. |
| `StandardList` | refused | MIST0736: The staged pipeline cannot emit conversion: closed class to class. |
| `StandardSurface` | refused | MIST0736: The staged pipeline cannot emit expression: RegexLiteralExpression. |
| `StormAnonymousGroups` | matches |  |
| `StructInheritance` | matches |  |
| `StructuredConcurrency` | refused | MIST0736: The staged pipeline cannot emit different wait conventions on abstract slot Read. |
| `StructuredContext` | matches |  |
| `SubstructuralFieldDiscipline` | refused | MIST0736: The staged pipeline cannot emit expression: AsyncBlockExpression. |
| `SwitchExpressions` | refused | MIST0736: The staged pipeline cannot emit pattern: member outside the supported places. |
| `TargetTypedNew` | matches |  |
| `Testing` | matches | tests pass |
| `TopLevelStatements` | refused | MIST0736: The staged pipeline cannot emit top-level statements or an unresolved entry point. |
| `TuplePatternMatching` | refused | MIST0736: The staged pipeline cannot emit conversion: tuple to tuple. |
| `Tuples` | refused | MIST0108: Project 'Tuples' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `TypeAliases` | refused | MIST0108: Project 'TypeAliases' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `TypeArgumentInference` | matches |  |
| `TypeUnions` | refused | MIST0108: Project 'TypeUnions' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `TypeValues` | matches |  |
| `UnknownReadonlySemantics` | matches |  |
| `UnknownType` | matches |  |
| `VariadicSpecialization` | refused | MIST0736: The staged pipeline cannot emit unfilled slot Apply. |
| `Variadics` | matches |  |
| `VoidType` | refused | MIST0736: The staged pipeline cannot emit constructor delegation after other steps or inside a guarded region. |
| `VoidValueLiteral` | matches |  |
