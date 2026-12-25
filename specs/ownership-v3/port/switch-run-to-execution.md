# Ownership v3 switch run to execution

Measured at `3fb38ccf9` on the switch-samples branch with .NET SDK 10.0.113 on macOS arm64. The solution build succeeded with zero warnings and errors. The scratch configuration registered `OwnershipCheckAnalyzer` in the `TierAnalyzer` slot and removed the registrations for `OwnershipAnalyzer` and `TierAnalyzer`. The analyzer classes stayed in place.

## Fresh returns and the original switch branch

The original `NewtypeClones` source, run from a scratch copy with the new checker, produced three MIST0543 errors. These are all reads of the returned local `copy`, at `Program.mist:103:16` (Tiger), `:280:16` (Lynx) and `:317:20` (Node). Ownership v3 Requirement 6.2 says “An Ordinary_Type's `Clone()` SHALL return a Fresh `T`.” Design item 23 says “A returned local is not Fresh, whatever it was declared from.”

The repaired Tiger and Node returns construct and initialize the result directly. Lynx keeps the working copy and all the operations that demonstrate access through that copy, then constructs the result with its final spots and spare. Its extra construction writes those two fields through the existing constructor and setter. The original and repaired samples print the same 52 lines under the old registration, matching baseline lines 2123–2174 byte for byte.

With the legacy analyzer registrations, all three repair commits produce the same nine AllFeaturesV2 diagnostics and no stdout. The sites below are absent from the new-check aggregate run.

| Mist source under `samples/` | Legacy diagnostic | Ownership v3 cause for the changed judgment |
| --- | --- | --- |
| `DropSemantics/Program.mist:47:16` | MIST0263, `Drop` cannot return the owning field `Value` | Requirements 1.5, 1.8 and 9.2 allow moving an owning field in `Drop`. |
| `DropSemantics/Program.mist:40:22` | MIST0486, storing `value` in `Value` | Requirement 1.5 treats the field as owning. |
| `SubstructuralFieldDiscipline/Program.mist:124:16` | MIST0263, `Drop` cannot return the owning field `Value` | Requirements 1.5, 1.8 and 9.2. |
| `SubstructuralFieldDiscipline/Program.mist:120:52` | MIST0486, storing `value` in `Value` | Requirement 1.5. |
| `SubstructuralFieldDiscipline/Program.mist:133:52` | MIST0486, storing `value` in `Value` | Requirement 1.5. |
| `SubstructuralFieldDiscipline/Program.mist:206:20` | MIST0263, `Resolve` calls a `Drop` that the legacy rule treats as returning unowned | Requirements 5.4 and 9.5 allow the result of the consumed task. |
| `SubstructuralFieldDiscipline/Program.mist:199:76` | MIST0486, storing `task` in `Pending` | Requirement 1.5. |
| `SubstructuralFieldDiscipline/Program.mist:297:57` | MIST0264, cannot pass the fresh task to owned parameter `task` | Requirements 1.3 and 5.4 allow passing the fresh task. |
| `ResourceTransfer/Program.mist:68:16` | MIST0486, storing `kept` in `Kept` | Requirement 1.5. |

## Aggregate with the new checker

`run samples/AllFeaturesV2` exited 1 with zero stdout bytes and one admitted diagnostic, MIST0423. Analysis completed with zero Mist source diagnostics, including zero MIST0543. The first C# emission exception ended the run before Roslyn compilation or execution. The diagnostic bundle contains zero native diagnostics and no generated C# error locations. A stdout diff against the baseline would show the entire baseline missing because execution never started.

```text
error MIST0423: Internal compiler error: System.NullReferenceException, Object reference not set to an instance of an object.
at ClrCatchEmitter.Emit                                   ClrCatchEmitter.cs:40
at BodyEmitter.EmitDirect                                BodyEmitter.cs:1114
at BodyEmitter.EmitUnchecked                             BodyEmitter.ConstantArithmetic.cs:16
at BodyEmitter.EmitUnmarked                              BodyEmitter.cs:1011
at BodyEmitter.EmitMarked                                BodyEmitter.cs:998
at BodyEmitter.EmitExpression                            BodyEmitter.cs:985
at BodyEmitter.EmitSubExpression                         BodyEmitter.cs:3086
at BodyEmitter.EmitTaskDrop                              BodyEmitter.cs:2084
```

## ClrCatch

The aggregate reaches the same failure as standalone `ClrCatch` on the unmodified switch tip. The aggregate's stderr and the original switch tip's standalone stderr are byte-identical. The source trigger is `samples/ClrCatch/Tasks.mist:41` at `Exception.Catch(Boundary.CompleteLater).Inspect()`. `Boundary.CompleteLater` returns a non-generic CLR `Task` at `samples/ClrCatch/Foreign/Boundary.cs:72`, represented in Mist by the `Task = Task<void>` alias in `Source/Standard/Bootstrap/Task.mist:12`.

Commit `b06ecd38c` introduced this emitter regression. Commit `a737836f3` fixed it. The binder at `Source/Mist/ProgramModel/Construction/Binding/Expressions/PostfixBinder.cs:244` calls `ClrCatch.Adapt`. That method opens the task alias when checking the operation's result and constructs `Task<Result<void, Exception>>` (`ClrCatch.cs:38–45,53–58`). The emitter at `Source/Mist/Backends/CSharpTranspiler/Emitter/ClrCatchEmitter.cs:13–15` checks the closed call type but then passes the delegate's aliased return type directly to `TaskResult.Of`. That helper accepts only a constructed task type (`Source/Mist/ProgramModel/TaskResult.cs:15–20`). The emitter sees a null completion, chooses the outer task type as the Result type, and gets a null from `ResultTypes.Of` (`Source/Mist/ProgramModel/Construction/Binding/ResultTypes.cs:17–22`). It dereferences that null at `ClrCatchEmitter.cs:40`.

A build of a scratch copy of `ClrCatch` exited 0 with empty stdout and stderr when the single print around this call was removed from its copied `Tasks.mist`. This isolated the call using the same analyzer and emitter binaries. The canonical probes used the original source. [Exceptions Requirement 5.13](../../exceptions/requirements.md) says “Adapting a task-returning operation for completion SHALL produce `Task<Result<T, System.Exception>>` and protect both invocation and task completion.” This case exercises that contract for a void completion.

## Standalone results with the new checker

All 108 references in `samples/AllFeaturesV2/mist.toml` were invoked with `run`. Of these, 103 compiled and ran with exit 0 and empty stderr. 101 matched their complete baseline sections byte for byte. Two ran with different stdout, detailed below. Five exited 1 before execution and produced empty stdout. Across the 108 runs there were five admitted Mist errors, zero Mist warnings or information diagnostics, and zero native C# errors. The standalone Roslyn bundles include 84 native warnings (70 in AutomaticClone, 7 in CSharpInteropV2, 5 in Attributes, 1 each in Primitives and TopLevelStatements). With the legacy registration restored, the same five runs yielded the same 84 warnings by code, message and generated location. Their stdout and Ownership's stdout also matched their new-check runs byte for byte.

Baseline sections were matched in `RunDemo()` order, with the sample header and neighboring section boundaries checked for each match. The orchestrator's banner at line 1 and its own `UnknownTypeDemo` at lines 834–840 have no standalone project. `NewtypeClones` ran with zero Mist diagnostics and matched lines 2123–2174 byte for byte.

### Standalone compilation failures

| Project | Diagnostic and location | Unavailable baseline lines |
| --- | --- | --- |
| `TypeAliases` | MIST0108 at `samples/TypeAliases/mist.toml` | 475–493 |
| `TypeUnions` | MIST0108 at `samples/TypeUnions/mist.toml` | 522–543 |
| `Tuples` | MIST0108 at `samples/Tuples/mist.toml` | 580–603 |
| `ClrRefReadonly` | MIST0108 at `samples/ClrRefReadonly/mist.toml` | 2302–2305 |
| `ClrCatch` | MIST0423, same `ClrCatchEmitter.cs:40` null reference and byte-identical stderr as the aggregate | 2628–2661 |

Each MIST0108 says “Project '<project>' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library.” Each of those manifests defaults to executable and exposes a `RunDemo()` for the aggregate. `EntryPointAnalyzer.cs:24–25` emits the refusal for the standalone executable. The earlier switch plan also recorded successful builds of independent library copies. The aggregate composes the projects as references, with its own entry point.

### Standalone stdout differences

#### TopLevelStatements

The standalone entry runs the top-level statements in `samples/TopLevelStatements/Program.mist:21–130`. The aggregate instead explicitly calls `TopLevelStatements.Program.RunDemo()` at `samples/AllFeaturesV2/Program.mist:33`, which prints the disambiguation demo from `samples/TopLevelStatements/Disambiguation.mist:34–45` and its call to `Main` at line 43. This accounts for the entire replacement of baseline lines 177–183 by standalone lines 1–37. The manifest sets `entry_point = "top-level"` at line 2. [Top-level statements Requirement 4.1](../../top-level-statements/requirements.md) says “WHEN the Project_Configuration contains an `entry_point` field with a value of `"top-level"`, THE Compiler SHALL use the Top_Level_Statement_File as the program entry point.”

```diff
--- baseline:177-183
+++ standalone:1-37
@@ -1,7 +1,37 @@
-=== Top-Level Statements: Disambiguation Demo ===
-  This class has static void Main(string[] args)
-  But entry_point = "top-level" in mist.toml means TLS is the entry point
-  Calling Main explicitly to prove it is just a normal static method:
-  Main called explicitly (not as entry point)
-  Main args.Length: 2
-  Disambiguation complete - Main is callable but not the entry point
+=== Variable Declarations ===
+  explicit int: 42
+  explicit string: hello from TLS
+  explicit bool: True
+  var int: 100
+  var string: inferred
+  var double: 3.14
+=== Expression Statements ===
+  direct call: Console.WriteLine works at top level
+  interpolation: 42 + 100 = 142
+=== Control Flow: if ===
+  if: 42 > 10 is true
+  if: inferredInt equals 100
+=== Control Flow: for ===
+  for iteration: i=0
+  for iteration: i=1
+  for iteration: i=2
+  for iteration: i=3
+  for iteration: i=4
+  for sum 0..4: 10
+=== Control Flow: while ===
+  while iteration: count=0
+  while iteration: count=1
+  while iteration: count=2
+  while final count: 3
+=== Control Flow: foreach ===
+  foreach item: alpha
+  foreach item: beta
+  foreach item: gamma
+=== Implicit args Variable ===
+  args.Length: 0
+  no arguments provided
+=== Type Declarations After Statements ===
+  class instance: TlsHelper(label=top-level)
+  struct instance: (10, 20)
+=== Return with Exit Code ===
+  returning exit code 0
```

#### Ownership

Baseline line 1966, `[page] Page(2) released`, is missing. `Logger.Turn` in `samples/Ownership/ExchangeDemos.mist:205` discards the old Page returned by `=:`. The generated `samples/Ownership/out/Ownership/ExchangeDemos.cs:251–252` calls `MistExchange.Replace` as a statement and immediately prints the next line. It never drops the returned Page. Ownership v3 Requirement 8.5 says “a result that is not used SHALL end at the end of its statement” and 8.6 applies the drop rules there. The missing lowering is P5 in [inventory B](inventory-B.md). In `aa16b2f07` the old branch's `Emitter/BodyEmitter.Exchange.cs` wraps the replacement in `MistOwnership.Ended` with `DropInsertion.EndChain` when the lifetime plan marks an unused overwrite. The current emitter ends `EmitReplace` at `BodyEmitter.Exchange.cs:28` with the bare replacement.

Baseline line 1978, `[page] Page(8) released`, moves after line 1979, `[pattern] after the branch`. The moving pattern at `samples/Ownership/ExchangeDemos.mist:272–276` should make `held` the branch owner. The generated `ExchangeDemos.cs:356–370` tests into `held` without transferring the cleanup and then drops `other` in the outer `finally`, after printing the line following the branch. Ownership v3 Requirement 10.3 says “THE Compiler SHALL move `x` into `name` on a match.” [Drop semantics Requirement 4.1](../../drop-semantics/requirements.md) requires a drop at the scope exit of the unconsumed linear binding. The missing lowering is also P5. In `aa16b2f07`, `Emitter/BodyEmitter.PatternOwners.cs` uses `LifetimePlan.Bound` and `Taken` in `EnteredOwners` to hand off the lifetime flag and wrap the branch with the new owner's release.

```diff
--- baseline:1877-1980
+++ standalone
@@ -87,7 +87,6 @@
 [exchange] popped 3, 2, 1; empty after=True
 [exchange] swapped left=Engine(Rpm=20, Temp=2) right=Engine(Rpm=10, Temp=1)
 [exchange] replace result used: Page(1) out, Page(2) in
-[page] Page(2) released
 [exchange] after the replace statement
 [exchange] replace result dropped: Page(3) in
 [page] Page(1) released
@@ -99,6 +98,6 @@
 [page] Page(7) released
 [pattern] after the moving pattern
 [pattern] moved Page(8) into the branch
-[page] Page(8) released
 [pattern] after the branch
+[page] Page(8) released
 --- Ownership Done ---
```

## Commands and retained local outputs

From the worktree root, with the applicable analyzer registration:

```sh
/usr/sbin/taskpolicy -a dotnet build Mist.slnx
/usr/sbin/taskpolicy -a env DOTNET_USE_POLLING_FILE_WATCHER=1 \
  dotnet run --project Source/Mist.CLI --no-build -- run "$project" --quiet \
  --diagnostic-file "$absolute_logstem.json" > "$absolute_logstem.out" 2> "$absolute_logstem.err"
```

The run command was used for `samples/AllFeaturesV2`, each manifest reference resolved relative to that manifest, and the scratch copy of the original `NewtypeClones`. The standalone driver used at most five concurrent invocations. The isolated ClrCatch probe used `build` in place of `run`. The older registration trials also ran the contract's plain `diff` against `samples/__baselines__/AllFeaturesV2.out`. Each diff exited 1 because the nine legacy errors left stdout empty.

`TestResults/switch-run-to-execution/` holds `base/`, the per-commit legacy trials, the restored-registration repetitions in `restored/`, and `new-only/` with the build log, scratch registration diff, aggregate and standalone stdout, stderr, exit codes, JSON bundles, baseline comparison table, and unified diffs for the two output differences. `probes/` holds the independent copies. The runner was restored from its byte copy, checked with `cmp`, and `git status --short` returned empty before writing this report.

The filtered tests passed 60/60 under the original registration after the repairs (1 Tier 5 culture test and 59 Tier 1 owned-judgment cases). The same filter on the base passed 57/60. The base failed the culture fixture with MIST0554 and the `optional-engine` and `optional-int` field cases with `OwnedTypes.IsCopyable` null references.

```sh
/usr/sbin/taskpolicy -a env LEDGER_NO_BUILD=1 tools/test-ledger/run.sh \
  Test/Mist.Tests/Mist.Tests.csproj \
  --filter 'FullyQualifiedName~CultureInvariantEmission|FullyQualifiedName~OwnedJudgmentAgreement'
/usr/sbin/taskpolicy -a dotnet format Mist.slnx --verify-no-changes
```

The filtered test runs reused their immediately preceding successful solution builds. Their local ledgers are `TestResults/ledger/20261204-113310/` (base) and `TestResults/ledger/20261204-113715/` (repaired).

## Registered ownership check

The committed registration at `58ec0944c` and the checkpoint with the v2 rules removed both ran
AllFeaturesV2 with exit 0 and empty stderr. The 2,758 stdout lines (79,315 bytes) matched the
committed baseline byte for byte.

Of the 108 standalone references, all 101 that ran at `b44028338` kept byte-identical stdout.
DropSemantics, SubstructuralFieldDiscipline and ResourceTransfer now run as well. TypeAliases,
TypeUnions, Tuples and ClrRefReadonly still report MIST0108 because their standalone manifests
have no entry point. ClrCatch runs successfully with the same stdout on both revisions.

An owned `slot =: name` probe reports MIST0227 at the subsequent read of `name`. The valid
variant drops the displaced value, reads the newly installed value, and drops that value once
at scope exit.
