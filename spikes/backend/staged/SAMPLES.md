# Staged sample comparison

**124 projects** across both pipelines.

| matches | differs | refused | fails to compile |
| ---: | ---: | ---: | ---: |
| 42 | 0 | 82 | 0 |

Run `spikes/backend/staged/samples.sh` with .NET 10 to regenerate this table. Each executable must exit successfully with byte-identical stdout. Libraries compare build success, except `Testing`, which runs `mist test`. A shared entry-point refusal counts as refused. The [census](CENSUS.md) covers `AllFeaturesV2` separately.

| Project | Staged result | First diagnostic or comparison |
| --- | --- | --- |
| `AbstractTypes` | matches |  |
| `AdhocRefinementConstraints` | refused | MIST0736: The staged pipeline cannot emit call: member of a constraint through a type parameter. |
| `AnonymousTypes` | refused | MIST0736: The staged pipeline cannot emit type: AnonymousType (local). |
| `ArityOverloads` | refused | MIST0736: The staged pipeline cannot emit type: generic construction Standard.ListʹOwnedʹUnrestricted<Int32> (local). |
| `ArrayBoundsFlowAnalysis` | matches |  |
| `ArrayLiterals` | matches |  |
| `AsOperator` | refused | MIST0736: The staged pipeline cannot emit expression: AsExpression. |
| `AssemblyTypeProvider` | refused | MIST0736: The staged pipeline cannot emit type: generic construction Standard.ListʹOwnedʹUnrestricted<Int32> (local). |
| `AssociatedTypes` | refused | MIST0736: The staged pipeline cannot emit call: member of a constraint through a type parameter. |
| `AsyncDropChaining` | matches |  |
| `Attributes` | matches |  |
| `AutomaticClone` | refused | MIST0736: The staged pipeline cannot emit type: optional of owned value (value). |
| `BitwiseOperators` | refused | MIST0736: The staged pipeline cannot emit operator: bitwise. |
| `CSharpInteropV2` | refused | MIST0736: The staged pipeline cannot emit conversion: closed class to class. |
| `CSharpReferences/App` | refused | MIST0736: The staged pipeline cannot emit type: generic construction Standard.ListʹOwnedʹUnrestricted<Int32> (local). |
| `CSharpReferences/Lib` | refused | MIST0736: The staged pipeline cannot emit type: generic construction Standard.ListʹOwnedʹUnrestricted<Int32> (result). |
| `CallableInference` | refused | MIST0736: The staged pipeline cannot emit function reference without a matching static signature. |
| `CastOperators` | matches |  |
| `Classes` | matches |  |
| `ClosedOperators` | matches |  |
| `ClrCallContracts` | refused | MIST0736: The staged pipeline cannot emit call: spread, variadic or defaulted arguments. |
| `ClrCatch` | refused | MIST0736: The staged pipeline cannot emit call: local function. |
| `ClrFlags` | refused | MIST0736: The staged pipeline cannot emit parameter: variadic. |
| `ClrRefInterop` | refused | MIST0736: The staged pipeline cannot emit call: output argument. |
| `ClrRefReadonly` | refused | MIST0108: Project 'ClrRefReadonly' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `ClrSlotFilling` | refused | MIST0736: The staged pipeline cannot emit conversion: optional to unknown. |
| `CompoundAssignment` | refused | MIST0736: The staged pipeline cannot emit pattern: type test through a union, a refinement or dependent captures. |
| `ConstructorConstraintSignatures` | refused | MIST0736: The staged pipeline cannot emit construction: of a type parameter, whose constructor was chosen for the constraint and not for the closed type. |
| `DefaultKeyword` | refused | MIST0736: The staged pipeline cannot emit expression: DefaultExpression. |
| `DefiniteAssignment` | matches |  |
| `DelegateFuncConversion` | refused | MIST0736: The staged pipeline cannot emit construction: initializer block. |
| `DependentTypeRefinementConstraints` | matches |  |
| `DependentTypes` | refused | MIST0736: The staged pipeline cannot emit access: property with accessor bodies or on an abstract. |
| `DisposableDropInterop` | refused | MIST0736: The staged pipeline cannot emit abstract conformance IDisposable. |
| `DropSemantics` | refused | MIST0736: The staged pipeline cannot emit statement: WithBlockStatement. |
| `EfCoreMigrations/App` | refused | MIST0736: The staged pipeline cannot emit call: local function. |
| `EfCoreMigrations/App.Data` | refused | MIST0736: The staged pipeline cannot emit base constructor without a layout. |
| `EnumObjects` | refused | MIST0736: The staged pipeline cannot emit call: spread, variadic or defaulted arguments. |
| `EnumReadonlyRestriction` | matches |  |
| `EnumTypeArguments` | refused | MIST0736: The staged pipeline cannot emit supplied generic method GetValues. |
| `Enums` | matches |  |
| `ExplicitClosingImplementations` | refused | MIST0736: The staged pipeline cannot emit bodyless member Set_Label. |
| `ExtensionMethodBinding` | refused | MIST0736: The staged pipeline cannot emit call: generic method. |
| `ExtensionMethods` | refused | MIST0736: The staged pipeline cannot emit expression: TypeLiteralExpression. |
| `FirstClassFunctions` | refused | MIST0736: The staged pipeline cannot emit function value: declared async or carried as a union. |
| `FlowFacts` | refused | MIST0736: The staged pipeline cannot emit pattern: RegexPattern. |
| `FullAccessibilityModel` | matches |  |
| `GenericAbstractMembers` | refused | MIST0736: The staged pipeline cannot emit access: member of a generic type reached through a base. |
| `GenericConstraints` | refused | MIST0736: The staged pipeline cannot emit construction: of a type parameter, whose constructor was chosen for the constraint and not for the closed type. |
| `GenericExtensionMethods` | refused | MIST0736: The staged pipeline cannot emit call: member of a constraint through a type parameter. |
| `GenericOptionals` | matches |  |
| `GenericSelfReceivers` | refused | MIST0736: The staged pipeline cannot emit call: spread, variadic or defaulted arguments. |
| `GenericTypes` | matches |  |
| `GlobalUsings` | matches |  |
| `HelloMist` | matches |  |
| `Inheritance` | matches |  |
| `InheritedGenericMembers` | matches |  |
| `Iterators` | refused | MIST0736: The staged pipeline cannot emit representation of Standard.IEnumerable<>.Enumerator. |
| `LendableComposites` | refused | MIST0736: The staged pipeline cannot emit parameter: an optional or a union of an owned struct lent as its lender's storage. |
| `LocalFunctions` | refused | MIST0736: The staged pipeline cannot emit call: local function. |
| `NamedAllocationElements` | matches |  |
| `Namespaces` | matches |  |
| `NestedBlockNamespaces` | matches |  |
| `NestedGenericTypes` | matches |  |
| `NestedScoping` | refused | MIST0736: The staged pipeline cannot emit expression: TypeLiteralExpression. |
| `NewtypeClones` | refused | MIST0736: The staged pipeline cannot emit method group Three. |
| `Newtypes` | matches |  |
| `OpenUnions` | refused | MIST0736: The staged pipeline cannot emit newtype conversion with readonly, owned or dependent storage. |
| `OperatorOverloads` | matches |  |
| `OptionalDefaultability` | refused | MIST0736: The staged pipeline cannot emit expression: DefaultExpression. |
| `OptionalTypeParameters` | matches |  |
| `OptionalTypes` | matches |  |
| `OverloadedIndexers` | matches |  |
| `Overloading` | matches |  |
| `Ownership` | refused | MIST0736: The staged pipeline cannot emit type: optional of owned value (parameter). |
| `PackedTypes` | refused | MIST0736: The staged pipeline cannot emit supplied generic method SizeOf. |
| `PatternMatching` | refused | MIST0736: The staged pipeline cannot emit operation Test. |
| `Primitives` | matches |  |
| `ProofArithmetic` | refused | MIST0736: The staged pipeline cannot emit expression: ResultIdentityExpression. |
| `Properties` | matches |  |
| `PropertyInitializers` | matches |  |
| `Purity` | refused | MIST0736: The staged pipeline cannot emit type: generic construction Standard.ListʹOwnedʹUnrestricted<Int32> (local). |
| `QualifiedArrayStorage` | refused | MIST0736: The staged pipeline cannot emit call: returns a reference or a loan. |
| `RangesAndIndices` | matches |  |
| `ReadonlyContexts` | matches |  |
| `ReadonlyLocals` | refused | MIST0736: The staged pipeline cannot emit statement: TupleDeconstructionStatement. |
| `RefParameters` | refused | MIST0736: The staged pipeline cannot emit readonly or unbound reference local. |
| `RefStructs` | matches |  |
| `RefinementComparison` | refused | MIST0736: The staged pipeline cannot emit pattern: type test through a union, a refinement or dependent captures. |
| `RefinementTypes` | refused | MIST0736: The staged pipeline cannot emit pattern: type test through a union, a refinement or dependent captures. |
| `RegexLiterals` | refused | MIST0736: The staged pipeline cannot emit expression: RegexLiteralExpression. |
| `ResourceTransfer` | refused | MIST0736: The staged pipeline cannot emit statement: WithBlockStatement. |
| `ResultFoundation` | refused | MIST0736: The staged pipeline cannot emit expression: ResultIdentityExpression. |
| `RuntimeDependentValues` | refused | MIST0736: The staged pipeline cannot emit inherited field initializer on ConstantTag<15>. |
| `ShapeAbstracts` | matches |  |
| `Simpliest` | matches |  |
| `SizedSequencePatterns` | refused | MIST0736: The staged pipeline cannot emit type: unknown (result). |
| `SliceableTypes` | refused | MIST0736: The staged pipeline cannot emit expression: IndexExpression. |
| `SourceList` | refused | MIST0736: The staged pipeline cannot emit abstract conformance IComparable<ClearingItem>. |
| `StackOnlyTypes` | matches |  |
| `StampableTypes` | refused | MIST0736: The staged pipeline cannot emit call: spread, variadic or defaulted arguments. |
| `StandardList` | refused | MIST0736: The staged pipeline cannot emit base ListʹOwnedʹUnrestricted<Int32>. |
| `StandardSurface` | refused | MIST0736: The staged pipeline cannot emit expression: IndexExpression. |
| `StormAnonymousGroups` | matches |  |
| `StructInheritance` | matches |  |
| `StructuredConcurrency` | refused | MIST0736: The staged pipeline cannot emit type: unit value (local). |
| `StructuredContext` | refused | MIST0736: The staged pipeline cannot emit member: context clause. |
| `SubstructuralFieldDiscipline` | refused | MIST0736: The staged pipeline cannot emit statement: WithBlockStatement. |
| `SwitchExpressions` | refused | MIST0736: The staged pipeline cannot emit pattern: member outside the supported places. |
| `TargetTypedNew` | matches |  |
| `Testing` | refused | MIST0736: The staged pipeline cannot emit supplied generic method Equal. |
| `TopLevelStatements` | refused | MIST0736: The staged pipeline cannot emit top-level statements or an unresolved entry point. |
| `TuplePatternMatching` | refused | MIST0736: The staged pipeline cannot emit pattern: tuple over a tuple value. |
| `Tuples` | refused | MIST0108: Project 'Tuples' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `TypeAliases` | refused | MIST0108: Project 'TypeAliases' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `TypeArgumentInference` | matches |  |
| `TypeUnions` | refused | MIST0108: Project 'TypeUnions' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library. |
| `TypeValues` | refused | MIST0736: The staged pipeline cannot emit expression: TypeLiteralExpression. |
| `UnknownReadonlySemantics` | refused | MIST0736: The staged pipeline cannot emit type: constructed generic closed with unknown (parameter). |
| `UnknownType` | refused | MIST0736: The staged pipeline cannot emit type: unknown (parameter). |
| `VariadicSpecialization` | refused | MIST0736: The staged pipeline cannot emit call: spread, variadic or defaulted arguments. |
| `Variadics` | refused | MIST0736: The staged pipeline cannot emit call: spread, variadic or defaulted arguments. |
| `VoidType` | refused | MIST0736: The staged pipeline cannot emit type: unknown (local). |
| `VoidValueLiteral` | refused | MIST0736: The staged pipeline cannot emit type: unit value (local). |
