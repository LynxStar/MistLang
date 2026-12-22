# Stdlib-loading model builds outside the Standard helper: per-site map

Source `2a2b3f5ed8f06f2bf7184ba25d47defcfc34194f`. Forty builds per suite run load the 38 Standard units without passing through `StandardModelProbe.Build`. `sites.json` holds the join rule for each row and `analyze.py` checks that every one of the forty builds matches exactly one site and that each site has the count stated here (table 17 of `TABLES.md`: 40 builds, 0 unmatched).

This is a source read. No test was changed and no smaller input was built or run, so no site is called "demonstrably equivalent". The two judgements are:

- **required**: an assertion reads something that exists only at or after Stage 4 through the entry point under test (a stage list that includes 4 or 5, a Stage 4 or 5 diagnostic, C# acceptance, a model-derived project-file fact, runtime output, or the Standard model itself).
- **undetermined**: the asserted fact is decided before Stage 4, or by a function that takes no model. That makes the site a candidate. Equivalence of a smaller input is not demonstrated.

Paths: `T/` is `Test/Mist.Tests/`. Tier is the runnable `[Trait("Tier", ...)]` value.

## Facts that hold for every driver site

- Two production call sites reach `ProgramModelBuilder.Build`: `Source/Mist/Driver/StandardPipeline.cs:103` (S01 to S15 and S17) and `Source/Mist/Backends/CSharpTranspiler/TypeInspector.cs:132` (S16).
- The driver always loads the stdlib: `StdlibLoader.LoadFor` at `Source/Mist/Driver/CompilerDriver.cs:241`, with no switch. `HasStandardLibrary` is set from the result at `:294`. A test whose subject is `CompilerDriver.Compile` therefore cannot be given a smaller input; a cheaper equivalent would have to enter at a different seam.
- `StandardPipeline.Execute` returns before Stage 4 when the main bag has errors (`StandardPipeline.cs:47-50`). Load failures return earlier (`CompilerDriver.cs:87-90`).
- Stage 1.5 package-resolution failures do not stop Stage 4. They are kept in a separate `ResolutionDiagnostics` (`CompilerDriver.cs:96`) and joined into the result after the pipeline has run (`:122`). A resolution-failure test therefore builds the full model after its asserted fact is already fixed, unless it asserts on Stages 4 or 5 itself.
- Stage 6 writes the sources and project file and then compiles the C# in process, so `result.Succeeded == true` covers Stages 1 to 6 and the C# compile.

## Sites

| Site | Where | Tier | Builds | Units | Provider | Test program uses Standard declarations | What the assertions read | Judgement |
|---|---|---|---:|---|---|---|---|---|
| S01 | `T/Driver/CompilerDriverGlobalUsingsTests.cs`, helper `Errors` `:66`, compile `:86` | 4 | 3 | 39 | stub | Yes: `Console.WriteLine` with no `using`, on purpose | Error diagnostics empty or non-empty (`:51`, `:57`, `:63`): whether `Console` binds when the driver hands `Standard` to the unit as a global using | required |
| S02 | `T/Integration/FunctionTypeBridgeTests.cs`, helper `:91`, compile `:98` | 4 | 2 | 39 | stub | Yes: `Func`, `Action`, interpolation; the class comment says "against the real standard library, deliberately" | Zero errors and `Succeeded` (`:121-124`); zero Stage 4 errors (`:135-143`) | required |
| S03 | `T/Driver/EntryPointManifestSeamTests.cs`, helper `:103`, compile `:112` | 4 | 3 | 39, 39, 41 | stub | No, beyond `void` and an integer literal | `Succeeded` through the C# compile (`:51`, `:72`, `:91`); project and unit fields of the captured `PipelineInput` (`:73-81`) | required |
| S04a | `T/Backend/LibraryOutputEmissionTests.cs`, helper `:45`, compile `:50`; facts `:75`, `:101` | 4 | 2 | 39, 40 | stub | No | `Succeeded`; project file `OutputType` and `GenerateProgramFile`, which the emitter derives from the model (`:94-97`, `:136-137`) | required |
| S04b | same file, fact `ALibraryWithTopLevelStatements_IsRefused` `:141` | 4 | 1 | 39 | stub | Yes: `Console.WriteLine` | `Succeeded` false and `MIST0116` (`:160-161`). The refusal is `EntryPointSelection.Decide` (`Source/Mist/ProgramAnalysis/EntryPointSelection.cs:36-46`), a static function of files, mains, setting and `isLibrary` that takes no model | undetermined |
| S05a | `T/Driver/PackageResolutionStageTests.cs`, facts `:210`, `:227`, `:282` | 4 | 3 | 39 | stub | No | Started stages equal 1 to 5 (`:220`, `:247`); Stage 4 diagnostics `MIST0293` and `MIST0298` (`:249-251`); `"complete 5"` in the timeline (`:299`) | required |
| S05b | same file, facts `:103`, `:122`, `:141`, `:172`, `:191`, `:309`, `:326` (the last compiles twice) | 4 | 8 | 39 | stub | No | Stage 1.5 events present or absent, `MIST0036` in the result, the listener timeline up to `"start 2"`, one delivery per compile. All of it is fixed in `ResolvePackages` before lexing; the compile then continues through Stage 4 and beyond | undetermined |
| S06 | `T/Driver/CompilerDriverExternalAssemblyTests.cs`, helper `:91`, compile `:99` | 4 | 2 | 39 | real provider over the fixture assembly only, plus the exception shell | No; binds the CLR fixture type `Widgets.Widget` | `Succeeded` (`:54`, `:74`: bound and compiled against the DLL); resolved paths, external assemblies and composed projects of the captured input (`:56-58`, `:76-79`) | required |
| S07 | `T/Driver/CompilerDriverProgressReportingTests.cs`, `Capture` `:69`, compile `:88`; `static Lazy` at `:14` shared by four facts | 4 | 1 | 39 | stub | No | Stage 1 to 3 details (`:28-59`); started stages equal 1 to 6 (`:66`); `Succeeded` inside `Capture` (`:89`). Three of the four facts read Stages 1 to 3 only, but they share the one build that `:66` needs | required |
| S08 | `T/Driver/StdlibParseCacheTests.cs`, Tier 4 fact `:36`, compiles `:40` and `:42` | 4 | 1 | 39 | stub | No | The private parse cache holds the whole stdlib (`:46`); no Parsing diagnostics (`:47`). Both are fixed by Stage 3; the first compile stops at the entry gate and only the second reaches Stage 4. The driver has no stop-after-parse mode | undetermined |
| S09 | `T/Integration/CultureInvariantEmissionTests.cs`, helper `:156`, compile `:179` | 5 | 1 | 39 | real | Yes, heavily, with CLR types | Standard output of the compiled program under `tr_TR` (`:153`) | required |
| S10 | `T/Integration/ClrTupleSignatureRuntimeTests.cs`, helper `:167`, compile `:174` | 5 | 1 | 39 | real | Yes | Three standard-output sections (`:115-155`) | required |
| S11 | `T/Integration/NativeDefaultInterfaceRuntimeTests.cs`, class-fixture constructor `:119`, compile `:129` | 5 | 1 | 39 | real | Yes | Standard-output sections of the compiled program (`:26-30`) | required |
| S12 | `T/Integration/ResolvedPackagesReachV2CompilationTests.cs:58`, compile `:65` | 4 | 1 | 39 | real | Yes, with `Newtonsoft.Json` | Zero errors and `Succeeded` (`:80-83`); the class comment says only compiling the emitted C# proves the seam | required |
| S13 | `T/Integration/GeneratedProjectNullabilityTests.cs:101`, compile `:107` | 5 | 1 | 39 | real | Yes | No errors; `dotnet build` of the generated project exits 0 with no `CS86xx` warning (`:116-123`) | required |
| S14 | `T/Driver/ReferencedManifestDependenciesTests.cs:56`, compile `:103` | 4 | 1 | 40 | stub | Yes: `Console.WriteLine` in the referenced library | Zero errors and `Succeeded` (`:117-120`); project file `FrameworkReference` (`:122-125`). The reference travels from the manifests through options to `ProjectFileEmitter`, which reads options and not the model; the file exists only after Stage 6, and `:120` spans the whole pipeline | undetermined |
| S15 | `T/Driver/StandardPipelineProgressSeamTests.cs`, helper `:104`, compile `:115`; one of three facts reaches Stage 4 | 4 | 1 | 39 | stub | `using Standard;`, empty `Main` | `Succeeded`; the full `start 1` to `complete 6` sequence; the Stage 4 detail `1 top-level constructs`, counted off the model; the artifact path; fields of every stdlib unit (`:52-70`) | required |
| S16 | `T/Backend/TypeInspectorTests.cs`, class-fixture constructor `:80`, `ProjectBesideStandard` `:85`; five facts share it | 3 | 1 | 38 | `StandardInteropAmbient` over a real provider on the test assembly | No user unit; Standard alone | `TypeInspector.Report` text lines such as `method Write(string) -> void` (`:21`) and an exit code (`:62-64`). The production comment says the provider projects only into a model that already holds Standard, and Standard alone is the smallest such model. One fact (`UnresolvableName`, `:57`) fails at `FindClrType` and may not need the projection; it adds no build | required |
| S17a | `Test/Mist.CLI.Tests/RepeatedCliInvocationTests.cs:68`, `mist build` of a four-file temporary project at `:90` | 5 | 1 | 42 | real, child process | Yes | CLI exit code 0, the stage header lines `Stage 0` to `Stage 6`, one `Build` line (`:92-97`) | required |
| S17b | `T/Integration/SamplesCompileAndMatchBaselineTest.cs`, `CSharpReferences_RunsFromACleanTree` `:146`, `mist run` at `:171-172` | 5 | 1 | 40 | real, child process | Yes | Exit 0, standard output contains `bridge:widget-1`, `Lib.dll` exists, no `warning CS`, the native asset is deployed once (`:174-213`) | required |
| S17c | Same test. `samples/CSharpReferences/Bridge/MistProject.targets:8` runs `mist build` on `../Lib` while MSBuild builds the C# project the sample references | 5 | 1 | 39 | real, child process | Yes | Indirect: the target fails without `Lib.dll`, and the output asserted in S17b needs it | required |
| S17d | Same file, `Testing_RunsUnderTheTestCommand` `:75`, `mist test` at `:84` | 5 | 1 | 39 | real, child process | Not established from the lines read | Exit 0, `Passed: 5`, `Failed: 0`, no `warning CS` (`:86-91`) | required |
| S17e | Same file, `EnumReadonlyRestriction_CompilesAndProducesExpectedOutput` `:96`, `mist run` at `:105` | 5 | 1 | 39 | real, child process | Yes | Exit 0 and twenty-one standard-output lines (`:107-135`) | required |
| S17f | Same file, `AllFeaturesV2_CompilesRunsAndMatchesBaseline` `:34`, `mist run` at `:45` | 6 | 1 | 241 | real, child process | Yes | Exit 0, no warnings on standard error, standard output equals the baseline (`:47-63`) | required |

## Counts that the map explains

- `PackageResolutionStageTests` has eleven facts and twelve `Compile` calls but eleven builds: `ResolutionError_IsReportedInStageOrder_AndLeavesTheEntryGateToTheStagesAroundIt` (`:257`) stops at the entry gate.
- `StdlibParseCacheTests` compiles twice and builds once, as described in S08.
- `StandardPipelineProgressSeamTests` has three facts and one build: the parse-failure and load-failure facts stop before Stage 4.
- `CompilerDriverProgressReportingTests` has four facts and one build through its `Lazy`. `TypeInspectorTests` has five facts and one build through its class fixture.

## Totals

Required: 29 builds. Undetermined: 11 builds (S04b 1, S05b 8, S08 1, S14 1). Demonstrably equivalent: none, because nothing smaller was built. Table 17b of `TABLES.md` gives the bytes and inclusive thread time of each group.

## How this was checked

The map was compiled by reading each file at the revision above. These citations were re-read by hand afterwards and agree with it: the entry gate (`StandardPipeline.cs:47-50`), the load return, resolution bag and join (`CompilerDriver.cs:87-97`, `:122`), the unconditional stdlib load (`CompilerDriver.cs:241`, `:294`), `PackageResolutionStageTests.cs:220` and `:293-299`, `StdlibParseCacheTests.cs:36-47`, `LibraryOutputEmissionTests.cs:160-161`, `EntryPointSelection.cs:25-46`, `ReferencedManifestDependenciesTests.cs:117-125`, `CompilerDriverProgressReportingTests.cs:65-66`, and the tier trait of every listed class. The unit counts and providers come from the probe, not from the read. Not established: whether `samples/Testing/Tests.mist` names Standard declarations, and whether `FindClrType` answers on a provider that has projected nothing (S16, fifth fact).
