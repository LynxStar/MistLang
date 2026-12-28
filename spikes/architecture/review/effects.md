# Effects and rules after the overnight changes

Compared `b07769329` with main at `b40582335`. Of 14 paired runs, four changed acceptance in line with the context corrections. One changed diagnostic order without a corresponding note. The same internal error in both builds also has different CLI stack line numbers. The most serious failures reproduce on **both** revisions.

Locations refer to main at the reviewed revision, relative to `Source/Mist/ProgramAnalysis/` unless otherwise indicated. [Run records](#run-records) include the programs and both output streams.

## A list of shapes

**A method name can cancel linear cleanup.** Confirmed by run and reading, pre-existing. `Flow/StepHandoffs.cs:195–202` treats an explicit receiver call named `Drop` as a release, including `Drop(int)`. The handoff clears ownership (`Flow/LocalLifetimes.Changes.cs:49–54,109–113`), so the scope exit and its purity check disappear (`Flow/ScopeReleases.cs:72–80`, `PurityJudge.cs:145`).

- `Overload` prints just `2`. Renaming the overload to `Show` in `Ordinary` prints `2` then `1` from the actual parameterless cleanup.
- With an empty pure overload, `PureOverload` passes silently. The same rename in `PureOrdinary` produces MIST0139. The linear obligation requires exactly one parameterless drop (`specs/drop-semantics/requirements.md:55,60,104`).

The [ownership review](ownership.md#1-calling-an-overload-can-cancel-cleanup) independently reproduced the runtime loss. The pure pair shows its effect on admission.

Use the existing instance and arity check in `OwnedTypes.IsDrop` (`OwnedTypes.cs:264–266`) here and in `Flow/OwnedReceivers.cs:22,35`, `Flow/RelevantHandoffs.cs:85–87` and `Flow/LocalLifetimes.Changes.cs:124`. Apply ordinary receiver rules to other overloads.

**Write discovery still needs several lists.** By reading. The new `Content/SourceUse.cs:29–31` repeats the swap and replace cases of `Content/SourceWrite.cs:80–86` before `Flow/FlowWrites.cs:209–210` asks for the exchanges anyway. `Rules/ContextAnalyzer.cs:113–114` independently names four forms before asking for direct writes. Derive rearrangement from the exchange description and let `SourceWrite.Direct` supply the empty case for the context check.

**The context precheck can miss a call the walker sees.** By reading, a coverage gap in the model. `Rules/ContextAnalyzer.cs:34–36` relies on `ContextCalls.cs:76–94` to decide whether to check availability at all. Its list omits the slice, list-pattern and operator keys that `Content/SourceUse.Calls.cs:61–87` supplies to `ContextCalls.Sites.cs:64–66`. Use the same key-bearing calls for the precheck or drop it after the declaration check. I did not establish a source program in which one of these is the only trigger.

## Layers

**A complete struct assignment fails during emission.** Confirmed by run and reading, pre-existing. In `MixedJoin`, one path assigns the whole point and the other assigns both fields. Stage 5 accepts the return, then both CLIs exit 1 with MIST0423 from the lowered-body checker, saying `p` lacks a value.

`Rules/DefiniteAssignmentAnalyzer.cs:120–122,149–161,223–225` joins assigned slots and distinguishes storage navigation from reading a value. In `Source/Mist/Backends/CSharpTranspiler/Emitter/Check/BodyPaths.Steps.cs:161–173,331–358`, only a direct local store names a written local, and reading a field target can require its holder to be set already. Preserve the storage distinction through lowering and give the checker the completed-field evidence for the local. Keep the check for actual reads. The exception identifies the local, without identifying the first failing instruction.

## A changed decision

**Grouped releases reorder purity diagnostics.** Confirmed by run and reading, new and unreported in `exit-calls`. In `GuardedDrops` both compilers refuse with six MIST0139 diagnostics. Each binding is followed by its matched temporary, but the binding order changes from `first, inner, last` to `first, last, inner`.

The former `PurityJudge.Exits.cs:246` followed handoff order. `Flow/LifetimePlan.Patterns.cs:79–88` groups moves by holder, then `Flow/ScopeReleases.Temporaries.cs:76–79` flattens those groups for readers including `PurityJudge.cs:145`. Keep holder lookup for lifetime decisions and enumerate alternatives in handoff order for diagnostics. The impure control `GuardedRun` reaches MIST0736 on both revisions, so these runs establish no change to runtime drop order.

**Closing a key also turns an acceptance into a refusal.** Confirmed by run and reading. In `Collision`, `Read<T>` declares its own `T` and calls `Get<int>()`. The old purity check accepted the matching spelling, while `PurityJudge.Calls.cs:106–108,153,234–236` now compares the bound `int` with the caller's key via `ContextKeys.cs:14–26` and reports MIST0138. Keep that verdict. The principle is explicit in `effects-keys`, though its examples omit this direction of change. Add this counterexample alongside the successful closing in that note.

## A lost proof

**The mixed assignment join starts fully assigned.** By reading. The cases at `Test/Mist.Tests/ProgramAnalysis/FlowDecisionTests.cs:115,126` on the base started with unassigned storage and read the whole point after the join. In the replacement `Test/Mist.Tests/ProgramAnalysis/StructAssignmentAdmissionTests.cs:60–68`, the test writes both leaves and consumes the point before reaching `path`, so it could pass with both arms empty. Give the direct and nested cases a fresh unassigned local, then read the entire subtree immediately after the join in the Tier 2 fixture. The single-field branch case at line 88 covers a different decision.

**Static operator selection lost its diagnostic assertion.** By reading. In `Test/Mist.Tests/ProgramAnalysis/ConformanceStaticFillTests.cs:97–125,262–274` the operator and conversion cases check dispatch and selected member. The earlier `ContextAnalyzerNativeFillDecisionTests.cs:199–227` also supplied a reading signature and required one owned-context finding at the operator's declaration with both names. The plain method case at `ContextAnalyzerNativeFillDecisionTests.cs:24–44` checks that rule for `Run`. Extend its Tier 1 inputs with the two operator fills and assert the site and names for each.

## A back door

**The first lookup decides whether a nested graph has parameter introductions.** By reading, pre-existing. At `Flow/FlowGraphs.cs:136–173`, requesting a lambda or local-function body directly first caches it with no introduced parameters, while walking its parent first supplies them. The cache keys only on the body, so later lookups reuse whichever entry steps `Flow/FlowGraphBuilder.cs:43–50` built first. Register the introducer and parameters before caching a nested body, or require them for a first nested lookup. The normal runner registers enclosing roots at `ProgramAnalysisRunner.cs:101–104`. This is an ordering hazard in the API.

**Constructor promises depend on construction time.** By reading, pre-existing. `Flow/FlowGraphs.cs:237,245–250` serves an empty result until publication, and `PurityInference.cs:85` and `ReadonlyInference.cs:29` can retain that snapshot. `ProgramAnalysisRunner.cs:106,116` orders these correctly. Return the published signatures and pass them to inference explicitly, reserving the empty set for bootstrap work.

## Two homes

**Refinement contracts rebuild slot answers.** By reading. `Rules/RefinementContracts.cs:47–62,84,204–213` gathers fillers, walks reached contracts and selects methods and properties again, using the same matching helpers as the shared result. Read `FillsOf` as in `Rules/ConformanceAnalyzer.cs:37–46` and use `ConformanceFills.cs:59–61,143–146,173–176` for each closing. Retain the refinement rule's duplicate-root filter, declaration sites and source substitutions for qualified members.

**A failed selection loses the reason for failure.** By reading. `ConformanceAnswers.cs:70–101` already enumerates admitted constraint overloads, but returns the same empty selection for zero and multiple winners. For a slot with a default body, `Rules/ConformanceAnalyzer.cs:181` asks `ConformanceAnswers.cs:105–111` to search again for ambiguity. Keep an ambiguity flag on the ordinary choice alongside the selected and first possible answers.

## What checked out

- `effects-keys`, `slot-fills` and `context-contract-closed` account for the successful calls in `ClosedInput` and `ImplicitBase` and the disappearance of both MIST0144 and MIST0133 in `Qualified`. The later contract correction closes the inherited filler left open in the earlier notes.
- For `effects-access`, `rules-uses`, `pattern-paths`, `rules-writes` and `declared-names`, I traced receiver access, implicit counted reads, pattern projections, write ordering and the different declared-name filters. `NestedRead`, `Compound` and `Take` retain their readonly, private setter and unassigned source refusals respectively.
- For `flow-provisional` and `exit-calls`, declared and checked readers keep their ownership choice across deferred reads. The exit cache separates those readings for the same member. I found no mutable static or thread-selected ownership answer in the reviewed paths.
- Neither `Source/Mist/ProgramModel` nor `Source/Mist/ProgramAnalysis` names `Mist.Backends` on main. I found no analysis call into the emitter.
- I checked the hand-built inputs and helpers in the source-use, pattern, flow-write, conformance, graph-reading and exit-drop tests and the direct structured-context decisions. I found no tier mismatch in those fixtures.

## Run records

Built `Source/Mist.CLI` with `taskpolicy -a dotnet build Source/Mist.CLI` in separate source snapshots using SDK 10.0.113 and the pinned Storm generator. Both builds finished with zero warnings and errors. Ran each built executable with `taskpolicy -a <mist> run <program-directory> --quiet` on macOS arm64. Each cell gives **exit / stdout / stderr**. Strings use JSON escapes. A dash means an empty stream.

| Program | Base `b07769329` | Main `b40582335` |
| --- | --- | --- |
| [ClosedInput](programs/effects/ClosedInput/) | 1 / – / E1 | 0 / `"7\n"` / – |
| [Collision](programs/effects/Collision/) | 0 / – / – | 1 / – / E2 |
| [Compound](programs/effects/Compound/) | 1 / – / E3 | 1 / – / E3 |
| [GuardedDrops](programs/effects/GuardedDrops/) | 1 / – / E4 | 1 / – / E5 |
| [GuardedRun](programs/effects/GuardedRun/) | 1 / – / E6 | 1 / – / E6 |
| [ImplicitBase](programs/effects/ImplicitBase/) | 1 / – / E7 | 0 / – / – |
| [MixedJoin](programs/effects/MixedJoin/) | 1 / – / Trace | 1 / – / Trace |
| [NestedRead](programs/effects/NestedRead/) | 1 / – / E8 | 1 / – / E8 |
| [Ordinary](programs/effects/Ordinary/) | 0 / `"2\n1\n"` / – | 0 / `"2\n1\n"` / – |
| [Overload](programs/effects/Overload/) | 0 / `"2\n"` / – | 0 / `"2\n"` / – |
| [PureOrdinary](programs/effects/PureOrdinary/) | 1 / – / E9 | 1 / – / E9 |
| [PureOverload](programs/effects/PureOverload/) | 0 / – / – | 0 / – / – |
| [Qualified](programs/effects/Qualified/) | 1 / – / E10 | 0 / – / – |
| [Take](programs/effects/Take/) | 1 / – / E11 | 1 / – / E11 |

### Stderr

Program paths are relative to each program directory. Stack paths are relative to the corresponding source snapshot. All nonempty stderr streams end with a newline.

**E1**

```text
Program.mist(4,55): error MIST0138: Cannot read the ambient 'T' through 'Get' from pure method 'Read': it is an input the scope does not declare, so it can differ between calls; 'with T' on the scope would make it one.
```

**E2**

```text
Program.mist(4,56): error MIST0138: Cannot read the ambient 'int' through 'Get' from pure method 'Read': it is an input the scope does not declare, so it can differ between calls; 'with int' on the scope would make it one.
```

**E3**

```text
Program.mist(7,40): error MIST0216: The 'set' accessor of 'C.Value' is inaccessible here: private accessors are accessible only within the declaring type.
```

**E4**

```text
Program.mist(11,13): error MIST0139: Cannot drop 'first' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
Program.mist(11,13): error MIST0139: Cannot drop 'matched temporary' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
Program.mist(11,54): error MIST0139: Cannot drop 'inner' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
Program.mist(11,54): error MIST0139: Cannot drop 'matched temporary' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
Program.mist(12,13): error MIST0139: Cannot drop 'last' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
Program.mist(12,13): error MIST0139: Cannot drop 'matched temporary' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
```

**E5**

```text
Program.mist(11,13): error MIST0139: Cannot drop 'first' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
Program.mist(11,13): error MIST0139: Cannot drop 'matched temporary' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
Program.mist(12,13): error MIST0139: Cannot drop 'last' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
Program.mist(12,13): error MIST0139: Cannot drop 'matched temporary' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
Program.mist(11,54): error MIST0139: Cannot drop 'inner' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
Program.mist(11,54): error MIST0139: Cannot drop 'matched temporary' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
```

**E6**

```text
error MIST0736: The C# emitter does not support pattern: resuming a temporary after a failed guard.
```

**E7**

```text
Program.mist(7,5): error MIST0138: Cannot read the ambient 'T' through the constructor of 'Base<>' from pure constructor of 'C': it is an input the scope does not declare, so it can differ between calls; 'with T' on the scope would make it one.
```

**E8**

```text
Program.mist(6,68): error MIST0253: Cannot call 'Bump' on 'x.Next().Next()', reached through readonly parameter 'x': it is not readonly.
```

**E9**

```text
Program.mist(8,46): error MIST0139: Cannot drop 't' at scope exit from pure method 'Read': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
```

**E10**

```text
Program.mist(4,5): error MIST0144: Member 'Read' in type 'Base' must be pure to satisfy the pure contract on 'Read' of abstract 'Reader': it is readonly.
Program.mist(4,5): error MIST0144: Member 'Read' in type 'C' must be pure to satisfy the pure contract on 'Read' of abstract 'Reader': it is readonly.
Program.mist(4,5): error MIST0133: Method 'Read' on type 'C' must declare the same `with` clauses as the slot it fills on abstract 'Reader': `with int` is missing; `with U` is not declared by the slot.
```

**E11**

```text
Program.mist(6,18): error MIST0220: Local variable 'x' is read before being definitely assigned.
```

<details>
<summary>Trace for MixedJoin on both revisions</summary>

Only CLI line numbers differ after path normalization. Brackets give the base and main numbers in that order, separated by a vertical bar.

```text
error MIST0423: Internal compiler error: Mist.Backends.CSharpTranspiler.Emitter.Data.BodyCheckException, Lowered body Effects.C.Make(Boolean) breaks rule 1 (defined before use): p is read on a path that gives it no value,    at Mist.Backends.CSharpTranspiler.Emitter.Check.BodyCheck.Require(BodyRequest request, LoweredBody body) in Source/Mist/Backends/CSharpTranspiler/Emitter/Check/BodyCheck.cs:line 26
   at Mist.Backends.CSharpTranspiler.Emitter.Check.BodyCheck.Lower(BodyRequest request) in Source/Mist/Backends/CSharpTranspiler/Emitter/Check/BodyCheck.cs:line 17
   at Mist.Backends.CSharpTranspiler.Emitter.ProgramClosure.<>c__DisplayClass0_0.<Build>b__1(ClosedSignature signature) in Source/Mist/Backends/CSharpTranspiler/Emitter/ProgramClosure.cs:line 27
   at Mist.Backends.CSharpTranspiler.Emitter.Declarations.CloseDeclarations.DiscoverAll(Method entry, IEnumerable`1 roots) in Source/Mist/Backends/CSharpTranspiler/Emitter/Declarations/CloseDeclarations.cs:line 106
   at Mist.Backends.CSharpTranspiler.Emitter.Declarations.CloseDeclarations.From(Method entry, IEnumerable`1 roots) in Source/Mist/Backends/CSharpTranspiler/Emitter/Declarations/CloseDeclarations.cs:line 34
   at Mist.Backends.CSharpTranspiler.Emitter.ProgramClosure.Build(MistAssembly project, AnalysisHandoff analysis, EmitterCensus census, IEnumerable`1 assemblies) in Source/Mist/Backends/CSharpTranspiler/Emitter/ProgramClosure.cs:line 29
   at Mist.Driver.CSharpEmission.Emit(FlowGraphs flowGraphs, ProgramModel model, PipelineInput input, String censusPath, SlotRefinements refinements) in Source/Mist/Driver/CSharpEmission.cs:line 33
   at Mist.Driver.StandardPipeline.Emit(IProgramModel programModel, AnalysisPass analysis, PipelineInput input) in Source/Mist/Driver/StandardPipeline.cs:line 140
   at Mist.Driver.StandardPipeline.Execute(PipelineInput input) in Source/Mist/Driver/StandardPipeline.cs:line 85
   at Mist.Driver.CompilerDriver.Compile(CompilerOptions options) in Source/Mist/Driver/CompilerDriver.cs:line 121
   at Program.CompileProject(IReadOnlyList`1 sourceFiles, CliArguments cliArgs, DiagnosticOutput output, ICompilationProgressReporter progressReporter, IResolutionDiagnosticListener resolutionListener, ProjectConfiguration configuration) in Source/Mist.CLI/Program.cs:line [259|256]
   at Program.<>c__DisplayClass[6|7]_0.<CompileThen>b__0(IResolutionDiagnosticListener listener) in Source/Mist.CLI/Program.cs:line [211|208]
   at Mist.CLI.Output.CompileFeedback.Run(Func`2 compile, Stopwatch total, Func`2 afterSuccess, Func`2 beforeCompletion) in Source/Mist.CLI/Output/CompileFeedback.cs:line 20
   at Program.CompileThen(IReadOnlyList`1 sourceFiles, CliArguments cliArgs, DiagnosticOutput output, ICompilationProgressReporter reporter, Stopwatch totalStopwatch, Func`2 afterSuccess, ProjectConfiguration configuration, Func`2 beforeCompletion) in Source/Mist.CLI/Program.cs:line [210|207]
   at Program.RunRunCommand(CliArguments cliArgs, DiagnosticOutput output) in Source/Mist.CLI/Program.cs:line [290|287]
   at Program.Dispatch(CliArguments cliArgs, DiagnosticOutput output) in Source/Mist.CLI/Program.cs:line [40|37]
   at Mist.CLI.CliHost.Run(String[] args, Func`3 dispatch, TextWriter stderr, Func`2 parse, Action initialize) in Source/Mist.CLI/CliHost.cs:line [58|60]. This is a compiler bug; please report it with the program that caused it.
```

</details>
