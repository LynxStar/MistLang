# Emitter names after the backend merge

MIST-4652 gives the sole C# emitter its permanent name. The internal stage
folders keep their names, and the pipeline selector remains `standard`.

## Renames

| Old | New | Role |
| --- | --- | --- |
| `Source/Mist/Backends/CSharpTranspiler/Staged/` and `Mist.Backends.CSharpTranspiler.Staged` | `Source/Mist/Backends/CSharpTranspiler/Emitter/` and `Mist.Backends.CSharpTranspiler.Emitter` | Emitter source and namespaces, including each stage |
| `Test/Mist.Tests/Backend/Staged/` and `Mist.Tests.Backend.Staged` | `Test/Mist.Tests/Backend/Emitter/` and `Mist.Tests.Backend.Emitter` | Emitter tests and their namespaces |
| `StagedEmission` | `CSharpEmission` | Driver entry point for C# emission |
| `StagedProgram` | `ProgramClosure` | Builds the closed program |
| `StagedLocale` | `LocaleSource` | Supplies the generated locale startup file |
| `StagedCensus` | `EmitterCensus` | Collects emitter coverage and refusals |
| `StagedCensusReport` | `EmitterCensusReport` | Writes the emitter census |
| `StagedCensusTests` | `EmitterCensusTests` | Census tests |
| `MIST_STAGED_CENSUS` | `MIST_EMITTER_CENSUS` | Sets the emitter census output path |
| `BackendDiagnostics.UnsupportedStagedConstruct` | `BackendDiagnostics.UnsupportedConstruct` | Descriptor field for MIST0736 |
| `StandardStageDetails` | `StandardStageDetails` (restored in MIST-4661) | Formats the pipeline's stage completion details |
| `StandardStageDetailsTests` | `StandardStageSummaryTests` | Stage summary tests |
| `staged` | `temporaryPath` | Temporary file in the SDK reference-path cache |
| `staged` | `pending_link` | Temporary symlink in the test ledger |

Renamed types with dedicated source files have matching filenames. The census
variable takes the same report path and writes the same TSV format.

## Instruction, spec, book and tool lines

Line numbers refer to the files after the rename.

| File | Lines | Change |
| --- | --- | --- |
| `AGENTS.md` | 10 | `CSharpTranspiler/Staged/` → `CSharpTranspiler/Emitter/` |
| `.claude/skills/testing-philosophy/SKILL.md` | 21 | `StagedEmission` → `CSharpEmission` |
| `.claude/skills/testing-philosophy/SKILL.md` | 137 | Staged C# emitter → C# emitter |
| `specs/compiler-progress-output/requirements.md` | 107, 121 | `StandardStageDetails` → `StandardStageSummary` |
| `specs/diagnostics/crosswalk.md` | 478 | `UnsupportedStagedConstruct` → `UnsupportedConstruct` |
| `specs/global-usings/requirements.md` | 21 | `StagedEmission` → `CSharpEmission` |
| `specs/inferred-namespaces/requirements.md` | 11 | `StagedEmission` → `CSharpEmission` |
| `specs/local-functions/design.md` | 43–45 | `Staged/` → `Emitter/` in the four source paths |
| `specs/native-runtime-assets/design.md` | 66 | `StagedEmission` → `CSharpEmission` |
| `specs/purity/design.md` | 61 | `Staged/Tree/TreeBuilder.Text.cs` → `Emitter/Tree/TreeBuilder.Text.cs` |
| `specs/runtime-dependent-values/design.md` | 5 | `ProgramFacts.cs` link points into `Emitter/` |
| `specs/structured-context/design.md` | 34 | `StagedEmission` → `CSharpEmission` |
| `specs/structured-context/requirements.md` | 20 | `StagedEmission` → `CSharpEmission` |
| `specs/target-platform/design.md` | 43, 44 | `Driver/StagedLocale.cs` → `Driver/LocaleSource.cs`, `StagedEmission.Emit` → `CSharpEmission.Emit`, `StagedLocale.Add` → `LocaleSource.Add` |
| `specs/variadics/design.md` | 680 | `StagedEmission` → `CSharpEmission` |
| `specs/variadics/requirements.md` | 26 | `StagedEmission` → `CSharpEmission`, `CSharpTranspiler/Staged/` → `CSharpTranspiler/Emitter/` |
| `tools/test-ledger/profile-probe/Program.cs` | 26 | `Driver/StagedEmission.cs` → `Driver/CSharpEmission.cs` |
| `tools/test-ledger/run.sh` | 70, 80, 82, 83 | `staged` → `pending_link` |

The scoped instructions and the book contain no references to renamed paths
or symbols. The book's “hand-staged copy” refers to native asset deployment.

## Historical links and remaining search matches

The spike archive keeps its paths and prose. Its source links point to the
renamed files, including two previously broken links in `NOTES.md` that now
point to `Emitter/Cleanup/TemporaryFolding.cs` and `Emitter/Facts/LoweredReads.cs`.

| Case-insensitive match in `Source`, `Test` or `tools` | Reason |
| --- | --- |
| `Source/Mist/Backends/CSharpTranspiler/Runtime/PosixLocale.cs` line 6 | The resource is embedded verbatim in emitted Windows C#. Keeping its text preserves those bytes. |
| `Test/Mist.CLI.Tests/Args/CliPipelineArgumentTests.cs` lines 29 and 30 | The literal inputs `staged` and `Staged` exercise rejection of the retired pipeline spelling. |
| `tools/test-ledger/results/2f66b1d1-cea02fd4/REPORT.md` line 71 | “unstaged” describes historical profiling coverage. |
| `tools/test-ledger/results/2f66b1d1-cea02fd4/REPORT.md` line 77 | `StandardStageDetailsTests` identifies the test class in that historical run. |
