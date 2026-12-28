# Windows validation of the staged backend

## Environment

The initial checkout was [d7dee4689781f50dea33a158b8fe463fd8c04e89](https://github.com/LynxStar/MistLang/commit/d7dee4689781f50dea33a158b8fe463fd8c04e89) from origin/main on 2026-12-28, with the Storm source-generator submodule at `b71f605438263e820b6271123f1eb703af458563`. The host ran Windows 11 Pro 25H2 x64, build 26200.8655. A temporary SDK pin selected .NET SDK 10.0.403, runtime 10.0.14 and MSBuild 18.9.15. Git checked out LF text as CRLF under its system configuration.

## 1. Solution build, formatter and tests

The repository test ledger ran `dotnet build Mist.slnx` and the full unfiltered `dotnet test Mist.slnx --no-build` with TRX logging. The formatter ran as `dotnet format Mist.slnx --verify-no-changes`.

| Check | On initial main | After the fixes |
| --- | --- | --- |
| Solution build | Exit 0, 0 warnings, 0 errors | Exit 0, 0 warnings, 0 errors |
| Solution format verification | Exit 2, IDE0005 at `TypeInitializer.cs(1,1)`, “Using directive is unnecessary.” | Exit 0, no diagnostics |
| Full solution test suite | Exit 1, 29,342 passed, 13 failed, 0 skipped | Exit 0, 29,355 passed, 0 failed, 0 skipped |

All 13 failures were in the Tier 2 `OptionalAndUnionLoweringTests` class and reported `Assert.Equal() Failure: Strings differ`. C# raw string literals kept the checkout's CRLF while the test trace used LF. The table gives each first mismatch from xUnit.

| Tier 2 test method | Expected (CRLF fixture) | Actual (LF trace) |
| --- | --- | --- |
| `ATypeTestOverAnOptionalAsksWhetherItHoldsAValueAndOpensIt` | `"declare value: Int32\r\ndeclare t1: Int32 \|"···` | `"declare value: Int32\ndeclare t1: Int32 \| "···` |
| `ASwitchOverAUnionAsksForEachConstituentInTheOrderWritten` | `"declare count: Int32\r\ndeclare t1: Int32 \|"···` | `"declare count: Int32\ndeclare t1: Int32 \| "···` |
| `CoalescingEvaluatesTheRightSideOnlyWhenTheLeftIsAbsent` | `"declare t1: Int32\r\ndeclare t2: Boolean = "···` | `"declare t1: Int32\ndeclare t2: Boolean = I"···` |
| `ATestForAbsenceAsksOnlyThat` | `···" Int32 \| Void = held\r\ndeclare t2: Boolean"···` | `···" Int32 \| Void = held\ndeclare t2: Boolean "···` |
| `AValueEntersAnOptionalByAStepOfItsOwn` | `···"d = Present(5) as Int32 \| Void\r\nreturn t1"` | `···"id = Present(5) as Int32 \| Void\nreturn t1"` |
| `ATypeTestBelowAConstituentAsksTheUnionFirstAndTheValueSecond` | `···"al \| String = either\r\ndeclare t2: Boolean"···` | `···"al \| String = either\ndeclare t2: Boolean "···` |
| `ANarrowedReadOpensTheOptionalWithoutAsking` | `···"t(5) as Int32 \| Void\r\ndeclare t1: Int32 ="···` | `···"t(5) as Int32 \| Void\ndeclare t1: Int32 = "···` |
| `ATypeTestOverAUnionAsksWhatItHoldsAndTakesThat` | `"declare word: String\r\ndeclare t1: Int32 \|"···` | `"declare word: String\ndeclare t1: Int32 \| "···` |
| `AConditionalReadOfAClassMemberOpensTheReceiverInATemporary` | `···"are t1: Int32 \| Void\r\ndeclare t2: Boolean"···` | `···"are t1: Int32 \| Void\ndeclare t2: Boolean "···` |
| `AConditionalCallOnAStructRunsOnWhatTheOptionalHoldsInPlace` | `···"auge \| Void = absent\r\ndeclare t1: Gauge \|"···` | `···"auge \| Void = absent\ndeclare t1: Gauge \| "···` |
| `AValueEntersAUnionThroughTheOnlyConstituentItConvertsTo` | `···"pcast(pet) as Animal\r\ndeclare t2: Animal "···` | `···"pcast(pet) as Animal\ndeclare t2: Animal \|"···` |
| `AValueEntersAUnionAsTheConstituentItIs` | `···"g = Enter(5) as Int32 \| String\r\nreturn t1"` | `···"ng = Enter(5) as Int32 \| String\nreturn t1"` |
| `ACoalescingAssignmentStoresOnlyWhenTheTargetIsAbsent` | `···"nt32 \| Void = absent\r\ndeclare t1: Int32 \|"···` | `···"nt32 \| Void = absent\ndeclare t1: Int32 \| "···` |

The fix normalizes the expected fixtures to LF before exact comparison. The existing Tier 2 cases exercise the fix with the test file checked out as CRLF. The unused import in `TypeInitializer.cs` was removed.

| Ledger run | Result |
| --- | --- |
| `TestResults/ledger/20261228-014628-1-Ixx5uR` | The direct Git Bash launch ended with `interrupted by SIGHUP during build after 0s`. The retry used a Git Bash parent shell for the ledger's Windows parent-process watcher. |
| `TestResults/ledger/20261228-014640-2-nHdXsL` | Initial main. Build exit 0, test exit 1. See `failures.txt` for the full messages and stacks. |
| `TestResults/ledger/20261228-015345-3-XUj45c` | Fix commit `65a81e589cffacedac056715be7d296b1e60b87b`. Build exit 0 and test exit 0 with all four test assemblies complete. |

## 2. AllFeaturesV2 baseline

`mist run samples/AllFeaturesV2 --quiet` with `LC_ALL=C` exited 0 and produced 116,177 bytes on stdout and zero bytes on stderr. Stdout matched the Windows checkout of the baseline byte for byte. Each contained 3,863 CRLF pairs. The Git baseline blob was 112,314 bytes and used LF. Replacing each CRLF pair in stdout with LF gave a byte-for-byte match to the blob, including the final newline. The comparison used raw bytes and preserved all other whitespace. The suite's Tier 6 baseline test also passed.

## 3. Windows start-up and locale

`mist build spikes/backend/staged/notes/old-tests/WindowsLocale --platform windows --quiet` exited 0. Running the generated executable assembly with `dotnet` on Windows exited 0 with empty stdout and stderr. Building the emitted project with `dotnet build WindowsLocale.csproj -r win-x64 --self-contained false` also succeeded with zero warnings. Running `WindowsLocale.exe` directly exited 0 with empty stdout and stderr, as expected from its empty `Main`. With `LC_ALL=tr_TR.UTF-8` and `DOTNET_JitDisasm=*:Initialize`, the CLR printed a JIT listing for `LocaleStartup.Initialize()` with a call to `PosixLocale.Apply()`. The traced run also exited 0.

A second Mist executable printed `1234.5`, a fixed `DateTime` of 2026-12-28 13:45 and a `Standard.List<string>` containing `idea, Ink, item, Irmak, iris, Icon` after `Sort()`. The same binary ran under these settings.

| Windows format and home location | Locale variables | CLR culture / UI culture | CLR control results for decimal separator, short date and comparison of I and i ignoring case |
| --- | --- | --- | --- |
| en-US, United States | Cleared | en-US / en-US | `.`, `12/28/2026`, 0 |
| tr-TR, Türkiye | Cleared | tr-TR / en-US | `,`, `28.12.2026`, -1 |
| tr-TR, Türkiye | `LC_ALL=tr_TR.UTF-8` | tr-TR / tr-TR | `,`, `28.12.2026`, -1 |

Windows accepted the Turkish display-language override and continued to use its sole installed display pack, en-US. The POSIX run separately exercised the startup hook setting the process's UI culture to tr-TR. The Windows regional format, home location and display-language override were restored after the runs.

Each run exited 0 with empty stderr. The eight stdout lines below were byte-identical across the three runs, at 65 bytes with CRLF.

```text
1234.5
12/28/2026 13:45:00
Icon
idea
Ink
iris
Irmak
item
```

During probe setup, Mist reported MIST0301 for calls to `string.Format` and `string.Compare` through the primitive string surface and MIST0385 for a one-argument numeric `ToString`. The working scratch probe reads the culture's decimal separator and calls `DateTime.ToString("d", culture)` and `CompareInfo.Compare`. These controls distinguish the cultures independently of Mist's invariant formatting.

## 4. Every sample

The run enumerated the tracked `mist.toml` files under `samples/`, including nested Mist projects for the C# references and Entity Framework demonstrations. Each command used `mist run samples/<project> --quiet` with the checkout's CLI and `LC_ALL=C`. The C# bridges also used this CLI via `MistCommand`. For a section match, the entire standalone stdout had to match contiguous lines of the orchestrator output after CRLF-to-LF conversion. The line numbers are one-based. Where a section match was unavailable, the table gives the first stdout line.

Of 125 commands, 118 exited 0. The orchestrator matched the full baseline, 114 standalone outputs matched its sections, and the remaining 3 successful runs are listed by first stdout line. The other 7 commands exited 1 and their diagnostics follow the table.

| Project | Exit | Comparison or first stdout line |
| --- | --- | --- |
| `AbstractTypes` | 0 | matches orchestrator at line 353 |
| `AdhocRefinementConstraints` | 0 | matches orchestrator at line 1241 |
| `AllFeaturesV2` | 0 | full baseline |
| `AnonymousTypes` | 0 | matches orchestrator at line 2036 |
| `ArityOverloads` | 0 | matches orchestrator at line 155 |
| `ArrayBoundsFlowAnalysis` | 0 | matches orchestrator at line 1040 |
| `ArrayLiterals` | 0 | matches orchestrator at line 36 |
| `AsOperator` | 0 | matches orchestrator at line 876 |
| `AssemblyTypeProvider` | 0 | matches orchestrator at line 1007 |
| `AssociatedTypes` | 0 | matches orchestrator at line 895 |
| `AsyncDropChaining` | 0 | matches orchestrator at line 1800 |
| `Attributes` | 0 | matches orchestrator at line 998 |
| `AutomaticClone` | 0 | matches orchestrator at line 2880 |
| `BitwiseOperators` | 0 | matches orchestrator at line 3529 |
| `CallableInference` | 0 | matches orchestrator at line 2286 |
| `CastOperators` | 0 | matches orchestrator at line 317 |
| `Classes` | 0 | matches orchestrator at line 101 |
| `ClosedOperators` | 0 | matches orchestrator at line 2531 |
| `ClrCallContracts` | 0 | matches orchestrator at line 2514 |
| `ClrCatch` | 0 | matches orchestrator at line 2768 |
| `ClrFlags` | 0 | matches orchestrator at line 3434 |
| `ClrRefInterop` | 0 | matches orchestrator at line 988 |
| `ClrRefReadonly` | 1 | Empty stdout |
| `ClrSlotFilling` | 0 | matches orchestrator at line 2618 |
| `CompoundAssignment` | 0 | matches orchestrator at line 2849 |
| `ConstructorConstraintSignatures` | 0 | matches orchestrator at line 2318 |
| `CSharpInteropV2` | 0 | matches orchestrator at line 2075 |
| `CSharpReferences/App` | 0 | `bridge:widget-1` |
| `CSharpReferences/Lib` | 1 | Empty stdout |
| `DefaultKeyword` | 0 | matches orchestrator at line 327 |
| `DefiniteAssignment` | 0 | matches orchestrator at line 1412 |
| `DelegateFuncConversion` | 0 | matches orchestrator at line 2087 |
| `DependentTypeRefinementConstraints` | 0 | matches orchestrator at line 1138 |
| `DependentTypes` | 0 | matches orchestrator at line 1066 |
| `DisposableDropInterop` | 0 | matches orchestrator at line 1420 |
| `DropSemantics` | 0 | matches orchestrator at line 1567 |
| `EfCoreMigrations/App` | 0 | `items=1, name=from Mist, quantity=7` |
| `EfCoreMigrations/App.Data` | 1 | Empty stdout |
| `EnumObjects` | 0 | matches orchestrator at line 3540 |
| `EnumReadonlyRestriction` | 0 | matches orchestrator at line 760 |
| `Enums` | 0 | matches orchestrator at line 677 |
| `EnumTypeArguments` | 0 | matches orchestrator at line 3560 |
| `ExplicitClosingImplementations` | 0 | matches orchestrator at line 3032 |
| `ExtensionMethodBinding` | 0 | matches orchestrator at line 1435 |
| `ExtensionMethods` | 0 | matches orchestrator at line 995 |
| `FirstClassFunctions` | 0 | matches orchestrator at line 1735 |
| `FlowFacts` | 0 | matches orchestrator at line 2865 |
| `FullAccessibilityModel` | 0 | matches orchestrator at line 308 |
| `GenericAbstractMembers` | 0 | matches orchestrator at line 2159 |
| `GenericConstraints` | 0 | matches orchestrator at line 290 |
| `GenericExtensionMethods` | 0 | matches orchestrator at line 2306 |
| `GenericOptionals` | 0 | matches orchestrator at line 2248 |
| `GenericSelfReceivers` | 0 | matches orchestrator at line 2602 |
| `GenericTypes` | 0 | matches orchestrator at line 150 |
| `GlobalUsings` | 0 | matches orchestrator at line 144 |
| `HelloMist` | 0 | matches orchestrator at line 70 |
| `Inheritance` | 0 | matches orchestrator at line 110 |
| `InheritedGenericMembers` | 0 | matches orchestrator at line 2155 |
| `Iterators` | 0 | matches orchestrator at line 942 |
| `LendableComposites` | 0 | matches orchestrator at line 3054 |
| `LocalFunctions` | 0 | matches orchestrator at line 2055 |
| `NamedAllocationElements` | 0 | matches orchestrator at line 1534 |
| `Namespaces` | 0 | matches orchestrator at line 137 |
| `NestedBlockNamespaces` | 0 | matches orchestrator at line 2350 |
| `NestedGenericTypes` | 0 | matches orchestrator at line 2171 |
| `NestedScoping` | 0 | matches orchestrator at line 376 |
| `NewtypeClones` | 0 | matches orchestrator at line 2178 |
| `Newtypes` | 0 | matches orchestrator at line 494 |
| `OpenUnions` | 0 | matches orchestrator at line 2259 |
| `OperatorOverloads` | 0 | matches orchestrator at line 2100 |
| `OptionalDefaultability` | 0 | matches orchestrator at line 1446 |
| `OptionalTypeParameters` | 0 | matches orchestrator at line 2241 |
| `OptionalTypes` | 0 | matches orchestrator at line 418 |
| `OverloadedIndexers` | 0 | matches orchestrator at line 2230 |
| `Overloading` | 0 | matches orchestrator at line 60 |
| `Ownership` | 0 | matches orchestrator at line 1932 |
| `PackedTypes` | 0 | matches orchestrator at line 3580 |
| `PatternMatching` | 0 | matches orchestrator at line 644 |
| `Primitives` | 0 | matches orchestrator at line 3 |
| `ProofArithmetic` | 0 | matches orchestrator at line 2802 |
| `Properties` | 0 | matches orchestrator at line 184 |
| `PropertyInitializers` | 0 | matches orchestrator at line 241 |
| `Purity` | 0 | matches orchestrator at line 2329 |
| `QualifiedArrayStorage` | 0 | matches orchestrator at line 2899 |
| `RangesAndIndices` | 0 | matches orchestrator at line 661 |
| `ReadonlyContexts` | 0 | matches orchestrator at line 1368 |
| `ReadonlyLocals` | 0 | matches orchestrator at line 1344 |
| `RefinementComparison` | 0 | matches orchestrator at line 1208 |
| `RefinementTypes` | 0 | matches orchestrator at line 1167 |
| `RefParameters` | 0 | matches orchestrator at line 974 |
| `RefStructs` | 0 | matches orchestrator at line 1476 |
| `RegexLiterals` | 0 | matches orchestrator at line 1293 |
| `ResourceTransfer` | 0 | matches orchestrator at line 2395 |
| `ResultFoundation` | 0 | matches orchestrator at line 2625 |
| `RuntimeDependentValues` | 0 | matches orchestrator at line 3064 |
| `ShapeAbstracts` | 0 | matches orchestrator at line 270 |
| `Simpliest` | 0 | matches orchestrator at line 2 |
| `SizedSequencePatterns` | 0 | matches orchestrator at line 2383 |
| `SliceableTypes` | 0 | matches orchestrator at line 2547 |
| `SourceList` | 0 | matches orchestrator at line 3657 |
| `StackOnlyTypes` | 0 | matches orchestrator at line 1511 |
| `StampableTypes` | 0 | matches orchestrator at line 1547 |
| `StandardList` | 0 | matches orchestrator at line 3709 |
| `StandardSurface` | 0 | matches orchestrator at line 2122 |
| `StormAnonymousGroups` | 0 | matches orchestrator at line 131 |
| `StructInheritance` | 0 | matches orchestrator at line 604 |
| `StructuredConcurrency` | 0 | matches orchestrator at line 1696 |
| `StructuredContext` | 0 | matches orchestrator at line 1843 |
| `SubstructuralFieldDiscipline` | 0 | matches orchestrator at line 1660 |
| `SwitchExpressions` | 0 | matches orchestrator at line 841 |
| `TargetTypedNew` | 0 | matches orchestrator at line 228 |
| `Testing` | 1 | Empty stdout |
| `TopLevelStatements` | 0 | `=== Variable Declarations ===` |
| `TuplePatternMatching` | 0 | matches orchestrator at line 544 |
| `Tuples` | 1 | Empty stdout |
| `TypeAliases` | 1 | Empty stdout |
| `TypeArgumentInference` | 0 | matches orchestrator at line 222 |
| `TypeUnions` | 1 | Empty stdout |
| `TypeValues` | 0 | matches orchestrator at line 2613 |
| `UnknownReadonlySemantics` | 0 | matches orchestrator at line 1144 |
| `UnknownType` | 0 | matches orchestrator at line 811 |
| `Variadics` | 0 | matches orchestrator at line 1015 |
| `VariadicSpecialization` | 0 | matches orchestrator at line 2361 |
| `VoidType` | 0 | matches orchestrator at line 435 |
| `VoidValueLiteral` | 0 | matches orchestrator at line 464 |

- `ClrRefReadonly` exited 1.

  ```text
  samples\ClrRefReadonly\mist.toml: error MIST0108: Project 'ClrRefReadonly' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library.
  ```

- `CSharpReferences/Lib` exited 1.

  ```text
  samples/CSharpReferences/Lib\mist.toml: error MIST0450: 'mist run' can only be used with executable projects. This project has output_type = "library".
  ```

- `EfCoreMigrations/App.Data` exited 1.

  ```text
  samples/EfCoreMigrations/App.Data\mist.toml: error MIST0450: 'mist run' can only be used with executable projects. This project has output_type = "library".
  ```

- `Testing` exited 1.

  ```text
  samples/Testing\mist.toml: error MIST0450: 'mist run' can only be used with executable projects. This project has output_type = "library".
  ```

- `Tuples` exited 1.

  ```text
  samples\Tuples\mist.toml: error MIST0108: Project 'Tuples' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library.
  ```

- `TypeAliases` exited 1.

  ```text
  samples\TypeAliases\mist.toml: error MIST0108: Project 'TypeAliases' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library.
  ```

- `TypeUnions` exited 1.

  ```text
  samples\TypeUnions\mist.toml: error MIST0108: Project 'TypeUnions' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library.
  ```

The three MIST0450 cases are library projects. The bridge applications exercise their libraries, and `mist test samples/Testing --quiet` exited 0 with five passed and zero failed.

The four MIST0108 cases (`ClrRefReadonly`, `Tuples`, `TypeAliases` and `TypeUnions`) expose `RunDemo()` for the orchestrator. Their manifests default to executable and their source supplies no standalone `Main()`. The orchestrator imports all four and calls each demo, and its output matches the baseline.

## 5. Committed line endings

The Git blobs for this report, `OptionalAndUnionLoweringTests.cs` and `TypeInitializer.cs` were checked for CR bytes. All three use LF. `git diff --cached --check` passed.
