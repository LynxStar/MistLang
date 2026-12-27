# Staged emitter trial switch

Measured from `3000cae49` on `spike/staged-trial-switch`. The switch at
`9ecd5fead` changes the CLI parser, its argument record and help, and the
driver's `CompilerOptions` default. The shared test helpers use those
defaults. `RepeatedLexesThenStandardBuild_ReadOnlyTheProjectsOwnSources`
explicitly exercises the standard selector and still does so. The two
emitters, test expectations and checked-in book tabs are the inputs to
this measurement.

## Verification and timing

| Check | Standard default | Staged default |
| --- | --- | --- |
| Full solution tests | 39,796 run, 39,796 passed, 0 failed, 0 skipped | 39,796 run, 39,790 passed, 6 failed, 0 skipped |
| Test command wall time | 190 s, exit 0 | 126 s, exit 1 |
| Solution build plus full test ledger wall time | 240.86 s | 171.07 s |
| Solution build | 49.07 s, 0 warnings, 0 errors | 43.60 s, 0 warnings, 0 errors |
| `AllFeaturesV2` build wall time | 25.39 s, exit 0, 248 C# files | 11.50 s, exit 1 in Stage 6, 0 C# files, `MIST0736` for a query requiring a lambda expression tree |
| `AllFeaturesV2` run | 25.20 s, exit 0, all 3,863 lines and 112,314 bytes match the baseline | 10.92 s, exit 1 on the same refusal, empty stdout |
| `mist test samples/Testing` | 5 passed, 0 failed, exit 0 | 5 passed, 0 failed, exit 0 |
| Book | 495 checked, 495 passed, 0 failed | 495 checked, 419 passed, 76 failed |

The standard ledger is `TestResults/ledger/20261227-153417-1-bE97X6`.
The staged ledger is `TestResults/ledger/20261227-154126-2-gDuWCR`.
Both ran the full solution, four test assemblies, with the ledger's
`dotnet build Mist.slnx` followed by `dotnet test Mist.slnx --no-build`
and TRX logging. VSTest used a ten-minute hang timeout. Both runs
finished and produced all four TRX files, with no hangs. The relevant
classified tests include the Tier 1 CLI default check, the Tier 5
interop and culture cases, and the Tier 6 `AllFeaturesV2` baseline.
The separate `Testing` CLI run repeats the Tier 5 suite check.
`dotnet format Mist.slnx --verify-no-changes` exited 0.

Builds and program runs used macOS background priority, .NET SDK
10.0.113, the pinned Storm generator, and
`DOTNET_USE_POLLING_FILE_WATCHER=1`. Timings are single observations on
a shared machine. The ledger includes the initial standard build and
the staged rebuild. Standalone sample timings use the already-built
CLI and separate output locations. The staged build stops before
generating C#, so its shorter time measures an earlier endpoint.

The book check used the repository's `SnippetEmitter` and disposable
copies of `book/snippets`. Both copies resolve the cross-tree companion
for `introduction/glimpse/list.mist` through a scratch `samples` link.
The first standard pass processed all 495 pairs with five updated
tabs, 489 unchanged tabs and one missing-companion exception caused by
the scratch layout. The single affected pair passed unchanged with
the standard binaries after the link was added. Staged validated and
updated 419 tabs in scratch and left 76 failed pairs.

## Failure classification

The categories are exclusive. Suite cases and book pairs are separate
measurements. The standalone sample reruns and the reduction of the
culture-test failure are rechecks of observations, so they add no cases.
Book paths below are relative to `book/snippets/`.

| Category | Failed suite cases | Failed book pairs |
| --- | ---: | ---: |
| A. Direct old-emitter coverage | 0 | 0 |
| B. Staged refusal, `MIST0736` | 3 | 6 |
| C. Changed program output or diagnostic | 1 | 16 |
| D. Emitted C# text assertion | 0 | 0 |
| E. Old-emitter-only diagnostic expectation | 0 | 0 |
| F. Rejected C#, internal compiler error or hang | 1 | 6 |
| G. Other | 1 | 48 |
| **Total** | **6** | **76** |

### A. Direct old-emitter coverage

Zero failed. The names and counts by test namespace, together with
the call-site criteria and examples, are in the deletion inventory.
The trial sends the default driver and CLI path to staged. A test
calling old classes directly still exercises them, even in the
staged-default run.

### B. Staged refusals

The table counts each first `MIST0736` once and orders constructs by
combined failures. The branch column uses the refusal titles and
families in [wave three](wave-3.md#first-refusal-of-every-remaining-sample).
The three branch tips were at the trial base when inspected. The table
uses the notes to identify coverage and marks possible overlap where
the notes do not give the exact case. The comparison records a waiting constructor under
Wait safety for `spike/staged-waits`. No trial case reached that refusal.

| Construct in the diagnostic | Suite | Book | Wave-three branch coverage | Failed cases or snippets |
| --- | ---: | ---: | --- | --- |
| `conversion: analysis gives no route` | 0 | 3 | `spike/staged-routes`, exact title under Conversions | `object-model/packed-structs/header.mist`, `type-system/dependent-types/runtime-abstracts.mist`, `type-system/newtypes/newtype-over-newtype.mist` |
| `missing signature for Int32.op_Multiply` | 0 | 2 | Exact title under Member reach. `spike/staged-routes` is a possible match for member reach | `standard-library/results/arithmetic.mist`, `updates/2026-12-16/division.mist` |
| `call: static member of a generic type no closing is known for` | 0 | 1 | Possible `spike/staged-supplied` overlap. Wave three shows a similar earlier refusal for `NewtypeClones` under Supplied storage | `advanced/structured-concurrency/catch-task.mist` |
| `query operator requiring a lambda expression tree` | 1 | 0 | `spike/staged-supplied`, the supplied query named for `DropSemantics` | `SamplesCompileAndMatchBaselineTest.AllFeaturesV2_CompilesRunsAndMatchesBaseline` (Tier 6) |
| `type: UnknownValueType (value)` | 1 | 0 | No matching wave-three title | `GeneratedProjectNullabilityTests.EmitterToMSBuild_TheGeneratedProjectRaisesNoNullableWarning` (Tier 5) |
| `unfilled slot Greet` | 1 | 0 | Possible `spike/staged-supplied` overlap. The unfilled slot is a supplied CLR default interface method and has no matching wave-three title | `NativeDefaultInterfaceRuntimeTests.ADefaultAnAnswerAndARestatement_RunAlikeDirectlyAndThroughTheInterface` (Tier 5) |

### C. Changed program output or diagnostic

`SamplesCompileAndMatchBaselineTest.CSharpReferences_RunsFromACleanTree`
runs the `CSharpReferences/App` sample through a C# bridge built against
the separately compiled Mist library. The standard program exits 0
and writes these three lines with empty stderr.

```text
bridge:widget-1
list:True:2
owner:True 3,99,2
```

Staged exits 134 with empty stdout and this stderr.

```text
Unhandled exception. System.MissingFieldException: Field not found: 'Lib.Widget.Name'.
   at Bridge.Gateway.Describe(Widget widget)
   at App.Program.Main(String[] args)
```

A clean standalone replay explicitly selected each pipeline for both
the outer command and the bridge's nested Mist build. It reproduced
both outputs. In staged C#, `Lib/out/Lib.Widget.g.cs` exposes `Name`
and `Marks` as public fields, while `App/out/Lib.Widget.g.cs`
exposes them as public properties. The facade forwards the bridge's
field reference to the composed type. Wave three lists the sample as
matching, so this is a regression at the default switch. Its older
comparator selected the top-level pipeline explicitly while the
nested CLI still defaulted to standard.

For each of the following 16 book pairs, the standard output is a
validated C# tab with no error diagnostic. Staged reports
`MIST0002: No C# source files found to compile.` and produces no C#
tab. Each program declares generic or dependent types without a
reachable concrete closing. This is consistent with
`CloseDeclarations.From` skipping generic roots until they are
reached. The diagnostic comes from the shared C# compilation driver.
Wave three records no deliberate differences for these book pairs.

| Chapter | Count | Snippet stems (`.mist`) |
| --- | ---: | --- |
| `type-system/associated-types/` | 1 | `generic-slot` |
| `type-system/dependent-types/` | 6 | `allowed-types`, `classes`, `refinement-constraints`, `structs`, `syntax`, `using-values` |
| `type-system/generic-constraints/` | 4 | `class-constraint`, `multiple-constructors`, `new-parameterized`, `struct-constraint` |
| `type-system/generics/` | 5 | `abstracts`, `classes`, `implementing`, `multiple-params`, `structs` |

### D. Emitted C# text assertions

Zero failures. Direct old-emitter assertions stayed on their own
entry points. For example, `TypeModifierEmissionTests` guards
accessibility and sealing, which are properties of the generated
program. `NameResolutionTests` includes assertions on the old
emitter's shortest unambiguous qualification, which is a spelling
choice. The field/property mismatch in C is observable from a
separate compiled caller. Its test asserts runtime output.

### E. Old-emitter-only diagnostic expectations

Zero failing cases and no affected diagnostic numbers. Tests that
ask the old classes to report their own diagnostics still run through
those classes. `MIST0002` and `MIST0003` are declared in
`BackendDiagnostics.cs` and both come from shared code that staged
also calls. They are accounted for in C and F.

### F. Rejected C#, internal compiler error or hang

The one suite failure is
`CultureInvariantEmissionTests.AProgramRunUnderTheTurkishCulture_PrintsTheInvariantText`
(Tier 5), the `Invariant.Program.Main` source in that fixture.
`BodyCheckException` reports a settled-operand violation because
`Declare` takes a `PayloadPlace` as a value without a read. A
reduced program with `double? maybe = 2.5` and
`Console.WriteLine(maybe?.ToString())` prints `2.5` under standard
and reproduces the same violation as `MIST0423` through the staged CLI.

All six book pairs below passed standard compilation. Staged emitted
C# and Roslyn rejected it with `MIST0003`. There were no hangs.

| Snippet | Roslyn rejection |
| --- | --- |
| `advanced/structured-concurrency/async-functor.mist` | `await` appears in a non-async method, `int` has no `GetAwaiter`, and an `int` result is emitted where `Task<int>` is required |
| `advanced/structured-concurrency/auto-unwrap.mist` | `await` appears in a non-async method and `int` has no `GetAwaiter` |
| `advanced/structured-concurrency/await-functor.mist` | `int` is returned where `Task<int>` is required, `await` appears in a non-async method, and Roslyn treats another `await` as an unresolved type or namespace |
| `advanced/structured-concurrency/multi-await.mist` | `int` is returned where `Task<int>` is required and `await` appears in a non-async method |
| `advanced/structured-concurrency/yield-points.mist` | `int` is returned where `Task<int>` is required, `await` appears in a non-async method, and Roslyn treats another `await` as an unresolved type or namespace |
| `type-system/newtypes/clonable-classes.mist` | `Jaguar` is less accessible than `IClonable__2.Clone()` and `Tiger.made` is inaccessible |

### G. Other

`CliPipelineArgumentTests.NoPipeline_SelectsStandard` (Tier 1)
asserts the old default. It still expects `"standard"`, and the trial
returns `"staged"`.

For the 48 book pairs below, the compiler succeeds, leaving
`__MistEntry__1.g.cs` and `Snippet.csproj`. The tool reports
`FAILED (no emitted output)` because
`SnippetCompiler.SelectEmittedPath` excludes names starting with
`__`. The standard pipeline supplies a selectable file for each.
The tool checks the existence of an emitted tab here. The assertion
does not inspect C# text.

| Chapter | Count | Snippet stems (`.mist`) |
| --- | ---: | --- |
| `advanced/stack-only-spans/` | 1 | `stackalloc-basics` |
| `advanced/structured-concurrency/` | 1 | `scope-exit-await` |
| `basics/array-literals/` | 5 | `bracket-syntax`, `empty-arrays`, `explicit-type`, `nested`, `trailing-comma` |
| `basics/indexes-and-ranges/` | 7 | `array-slice`, `from-end-bounds`, `index-from-end`, `range-forms`, `span-slice`, `stored-index-range`, `string-slice` |
| `basics/intrinsic-types/` | 10 | `binary-literals`, `bool`, `char`, `digit-separators`, `escape-sequences`, `floating-point`, `hex-literals`, `integer-types`, `string-interpolation`, `string` |
| `basics/regex-type/` | 4 | `explicit-type`, `is-full-match`, `is-match`, `literal-syntax` |
| `basics/tuples/` | 5 | `deconstruction-typed`, `deconstruction-var`, `named`, `nested`, `positional` |
| `basics/variables/` | 5 | `deconstruction-typed`, `deconstruction-var`, `explicit-types`, `mutability`, `scoping` |
| `basics/void-type/` | 6 | `equality`, `fire-and-forget`, `parameter-type`, `value-returning`, `var-inference`, `variable-type` |
| `getting-started/` | 1 | `installation-verify` |
| `getting-started/top-level-statements/` | 3 | `args-example`, `hello-tls`, `return-example` |

## Deletion inventory

The standard-default ledger provides the executed case count. A source
audit resolves references from each test method through its fixture and
helpers, then joins methods to the ledger by class and method. The test
candidates exercise the old implementation through classes such as
`CSharpEmitterV2`, `TypeEmitter`, `BodyEmitter`, `DropInsertion`, or
the naming and analysis helpers exclusive to that implementation.
Mixed fixtures are counted by method. Several assertions in those
fixtures also express language properties. Their replacement coverage
would need a staged entry point.

| Test namespace under `Mist.Tests` | Methods | Executed cases | Classes with candidates |
| --- | ---: | ---: | ---: |
| `Backend` | 5,231 | 10,339 | 660 |
| `Integration` | 10 | 13 | 7 |
| `ProgramAnalysis` | 104 | 185 | 20 |
| `RuntimeDependentValues` | 17 | 42 | 4 |
| `Semantics` | 5 | 8 | 3 |
| **Total** | **5,367** | **10,587** | **694** |

These include `Backend.TypeModifierEmissionTests`, which directly
calls `TypeEmitter.Emit` and guards accessibility and `sealed`,
`Backend.Naming.NameResolutionTests` for the old name-marker pass,
and `ProgramAnalysis.EnumMemberDemandTests` and
`EnumMemberInliningTests` for its enum support. Outside the backend
namespace, tests such as `UnionReleasePlanEmissionBoundaryTests`
explicitly call the old body emitter through a fixture. Shared
ambient metadata, Roslyn build, project file and staged-emitter tests
were outside this deletion count. All 10,587 candidates passed in
both runs because their old dependencies are still present.

Physical source lines count blank lines, comments and a final line without
a newline. The counts use the tracked files at the trial base.

| Folder under `Source/Mist/Backends/CSharpTranspiler` | Files | Lines |
| --- | ---: | ---: |
| `Emitter` | 348 | 70,943 |
| `Lowering` | 266 | 47,078 |
| **Total** | **614** | **118,021** |

A reverse reference audit of `Source/Mist` finds 14 additional source
files whose production callers are confined to this deletion set.

- `Backends/CSharpTranspiler/Naming/` has six files. They resolve the
  standard emitter's textual type markers, namespace index and name
  scopes. Staged emission prints its own names.
- `ProgramAnalysis/` has eight files. `EnumDemandGroups.cs`,
  `EnumMemberDemand.cs`, `EnumMemberInlining.cs`, `EnumMemberWaits.cs`
  and `EnumValueReads.cs` support the standard enum emitter.
  `Flow/HeldAssignments.cs` serves standard body emission.
  `TaskSources.cs` serves `LentCopies`, and `ThisReach.cs` serves
  `LocalReceiverLambdas`, `ReceiverDefaults` and `SelfRunDefaults`.
- The standard arm of `StandardPipeline.Emit` is the production entry
  point to remove from a shared file. The old emission-only descriptors
  in `BackendDiagnostics.cs` would also need a diagnostic catalog
  review. Their current report sites cover `MIST0001`,
  `MIST0007`–`MIST0028`, `MIST0424`, `MIST0492`, `MIST0499`,
  `MIST0500`, `MIST0502`, `MIST0572`, `MIST0581`,
  `MIST0626`–`MIST0628`, `MIST0678`, `MIST0697`, `MIST0702`,
  `MIST0721`, `MIST0729` and `MIST0733`. Shared build diagnostics
  such as `MIST0003` and the staged refusal `MIST0736` are used in
  the trial. `CSharpCompilationDriver`,
  project generation, the ambient provider and the language analysis
  gate all have callers outside the deletion set.

## Ten highest-yield changes

These are counts of observed cases at the first stopping point.
Clearing a stop can expose another. The five one-case entries favor
suite regressions that exercise behavior beyond the book. The other
one-case items are the `catch-task` static closing refusal,
`clonable-classes` access errors, and the CLI's old-default expectation.

| Rank | Change | Observed cases addressed |
| ---: | --- | ---: |
| 1 | Let the book tool select the generated top-level entry source when it represents the snippet | 48 |
| 2 | Define how the book represents generic declarations without reached closings, so declaration-only snippets produce a validated tab | 16 |
| 3 | Align emitted async bodies, task return types and await operands for top-level code and async functors | 5 |
| 4 | Supply the missing conversion routes for the packed header, runtime abstract and nested newtype examples | 3 |
| 5 | Reach the selected `Int32.op_Multiply` signature | 2 |
| 6 | Support the supplied expression-tree call in the `AllFeaturesV2` query | 1 |
| 7 | Keep the public C# member shape consistent between separate and composed Mist libraries | 1 |
| 8 | Read the optional payload before passing it as a value in a conditional call | 1 |
| 9 | Support the `UnknownValueType (value)` construct reached by the generated-project nullability fixture | 1 |
| 10 | Resolve inherited CLR default interface slots including `IGreeter.Greet` | 1 |
