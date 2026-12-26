# Switch property reads

**Both L19 failures close with one shared read routine in the current emitter.** A fresh linear subject now drops after one read. A rejected propagating guard leaves the first read available to the next arm. Neither case needs a change to ownership, guard propagation or the language.

This is the MIST-4571 experiment on `spike/backend-answer-switch-reads`. Measurements compare the actual branch base `dd1abf332` with implementation `a8ede17c0`. The contract is [switch expressions, requirement 8.5–6](../../../../specs/switch-expressions/requirements.md#requirement-8-when-guard-type-checking). Arm order, first demand and reuse after a miss or a false guard all matter.

## Probe output

Each block is stdout from `taskpolicy -a dotnet run --project Source/Mist.CLI -- run spikes/backend/probes/L19/<case> --quiet` on macOS with SDK 10.0.113.

### [L19/a](../../probes/L19/a/Program.mist)

Before

```text
  read 1
  read 2
  dropped after 2
fresh subject: other
```

After

```text
  read 1
  dropped after 1
fresh subject: one
```

### [L19/b](../../probes/L19/b/Program.mist)

Before

```text
  read 1
no guard:         one
  read 1
  read 2
  read 3
propagating guard: other
```

After

```text
  read 1
no guard:         one
  read 1
propagating guard: one
```

The unguarded call uses a different instance. It read once before and after. As a check on struct copies, [L12](../../probes/L12/Program.mist) printed `direct: one, field after: 0` and `nested: one, field after: 0` after the change.

## Where the read lives

All file references below are relative to [the emitter](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/). Line numbers refer to `a8ede17c0` unless marked as base. `BE.` abbreviates `BodyEmitter.`.

At the base, L19/a held the result of `Open()` for cleanup. L19/b needed statements to return on propagation failure. Both took the separate-arm route. In `BE.PatternOwners.cs:532–540` on the base, a handoff excluded observation planning, and a guard without ownership bindings could also miss the plan. C# saw separate pattern matches, each free to call `Next`. The affected arms had no shared observation. The subject was already evaluated once.

- `BE.ObservedArms.cs:24–90` plans over reached arms, excluding bindings already supplied by a location. A plan has to account for every arm. `BE.SwitchObservations.cs:221–286` identifies a read by receiver path, resolved member, declaring type, base constructions and result type. A second encounter marks the path repeated. Two different parent paths can use the same member without sharing its value.
- `BE.SwitchObservations.cs:17–24` holds `ReadOnce`. An in-place test short-circuits on the flag and tests the stored value. An expression that needs a value selects the saved value or evaluates the access and saves it. Both forms emit the access only on the unseen branch. `RenderDemand` at line 351 and the specialized cells at `BE.SharedReads.cs:470–478` call that routine. Declaring cells does not run getters.
- The initializer belongs to one switch evaluation. For example, L19/b's generated `Program.cs:40–45,63,71` uses one flag `__e4` and one value `__e5` in three tests. The repeated text `__e3.Next` is behind the same flag each time. `Allowed()` still runs inside the first matching arm. L19/a keeps both cells inside the existing cleanup scope.
- Removed the separate `ObserveSequentialArms` loop, its ownership-based admission test and the sequential printer's private observed-case branch. Removed the string-path walk in `RepeatsRead` and `MemberReads`. Folded `ObserveRepeatedReads` and the location printer's `ObserveArmTests` into `PlanSwitchReads`. Kept binding, storage, cleanup and suspension decisions in their existing emitters.

## Dispatch inventory

“Shared” below means the named form uses the common first-demand routine for planned reads. The last section describes which patterns still fall back. The inventory covers switches over Mist arms. Compiler-generated C# switches that only unpack a value have no Mist property tests.

| Form and source | Selection and previous behavior | Result |
|---|---|---|
| Value expression, `BodyEmitter.cs:2513`, also `BE.Construction.cs:259` | No statement lowering. Usually C# shared native pattern reads. Live locations and ordered conditions could already use cells. | Shared through `BE.PatternLeases.cs:321,364` and `BE.OrderedReads.cs:41`. A planned expression saves the input and initializes cells in the subject, then tests in `when`. |
| Statement entry, `UnitHoisting.cs:407–416`, `ConditionalLowering.cs:369`, `BE.SwitchArms.cs:76` | Ownership, a discarded root, conditional release or sequenced operands require statements. Allocates a result or location and chooses among the next four forms. | No property access of its own. |
| Resumable `if` chain, `BE.ObservedSwitchArms.cs:24,141`, `BE.SwitchObservationFlow.cs:73` | A ref struct subject, a suspending guard, no handoff or later owned binding and a proof that resume needs no inaccessible stack input. | Already used `SwitchObservations`. Now shares `ReadOnce`. Keeps the proof, resume labels and carried bindings. |
| One statement per arm, `BE.PatternOwners.cs:486,532,564` | Handoff, a guard owning bindings, or a guard that helpers cannot handle. Also used by the capture entry below. Unplanned cases read again in each C# switch. | Shared. Declares once before the first arm and passes the plan through `EmitArmTest`, including recursive continuations. This fixes both L19 cases. |
| Deferred tail, `BE.SwitchArms.cs:98–116`, `BE.DeferredSwitchTail.cs:33,210,257` | A guarded ref struct binding and a suspending guard require a scope boundary. Two switches exchange saved state. | Kept the five continuation forms below. Existing explicit cells use `ReadOnce`. |
| Single statement, `BE.SwitchArms.cs:140,195` | Remaining lowered switches, including guard helpers and pending cleanup. Previously used native patterns or the live and ordered plans. | Shared through the same subject and arm functions as value expressions. Guard helpers at `BE.SwitchGuardMethod.cs:44,231` do not retest properties. |
| Capture entry, `ConditionalLowering.cs:408`, `BE.SuspendedSelections.cs:93–113`, `BE.InitializerPaths.cs:116` | A location must survive an await or an initializer acquires a receiver. Uses a single switch unless ownership or a split guard needs separate arms. | Both routes share reads. The saved tag selects the later location without a new test. |
| Nested conditional or ref conditional, `BE.SwitchLocations.cs:67,103–144` | Selects a location, loan, cell or tag when arm numbering cannot carry the bindings or tests must stay on a location. Had its own arm planner and a direct `is` fallback. | Shared through `PlanSwitchReads`. The first condition declares the cells. Later conditions use the same ones. |
| Arm number then conditionals, `BE.SwitchLocations.cs:79–99,160,200` | Multiple member-testing arms, a single dispatch and bindings that can be carried. C# used to share ordinary reads in the numbering switch. | Shared through the value-switch subject and arm functions. `BE.SelectedPatternStorage.cs:73,101` uses the same location selection for tags and owner cells. |
| Nested guard value, `BE.SwitchGuardValue.cs:27,125` | A switch in a guard needs in-place handling of owned results and can carry its bindings. Emits a switch expression with release helpers. | Shared through the same subject and arm functions. Release helpers remain separate. |

### What remains specialized

A ref struct cannot remain live across a suspension. The deferred dispatcher must establish which values or matches can cross that boundary. Substituting a later demand on the original receiver would violate that constraint. The following forms keep their existing capture rules.

| Deferred choice | How it avoids a later receiver read |
|---|---|
| Single member, `BE.DeferredSwitchTail.cs:50,83,222,265` | When remaining tests project to one storable member, the first switch captures it and the second tests that value. |
| Recorded matches, `BE.DeferredMemberSwitch.cs:17,98,126` | When the tests can be recorded, native cases save hits and bindings while the receiver is live. The continuation tests hit flags. |
| Matched projection, `BE.MatchedMemberProjection.cs:21,141` | When the match has already read everything later arms need, it saves those values individually or as a tuple. |
| Last discriminating arm, `BE.DeferredSwitchTail.cs:70–77` | If that arm can carry its bindings, a boolean records its match. The continuation evaluates the guard. |
| Always-matching tail, `BE.DeferredSwitchTail.cs:79–80` | A jump reaches remaining unconditional patterns and guards. They need no further subject property. |

`BE.SharedReads.cs:68–113,174–218` still maps keyed, constrained, relayed and forwarded accesses to cells. These can require an indexer, interface cast, displaced struct copy or access before a stack receiver expires. They share the read operation while retaining that mapping. Separate arms can now share this plan on a saved subject when its cells require no ref struct storage.

Native single-use patterns, ordinary arms without repeated paths or ordering needs, and patterns the planner cannot represent still use existing C# patterns or located tests (`BE.PatternLeases.cs:364–419`, `BE.LocatedPatterns.cs:88`). Examples include ref bindings, unnameable storage, boxed receiver copies, and getters that would write a different struct if redirected. A failed whole-switch plan can still leave independent tests. These fallbacks have no general read-once proof from this experiment.

## Cost and coverage

| `git diff --numstat dd1abf332 a8ede17c0` | Files | Added | Removed |
|---|---:|---:|---:|
| `Source/` | 8 | 126 | 154 |
| `Test/` | 6 | 135 | 25 |

The report is excluded. Six cases were added. Two Tier 1 rows check the in-place and value forms of `ReadOnce`. Three Tier 2 rows build switch bodies by hand for ordinary, held and propagating cases. A fourth Tier 2 row exercises the constrained getter in separate statements. The prior native row retains its expectation. No new test compiles a program.

**Ten existing cases in seven methods changed expectations.** Seven cases in `StructLeaseEmissionTests.SwitchObservations.cs` check shared cells, carried values, guards and the selected references instead of exact native property patterns. One in `StructLeaseEmissionTests.ObservedArms.cs` now expects the same saved auto-property even without a guard. Two in `OrderedReadEmissionTests.cs` account for allocating the subject temporary after planning. One checks getter order and reuse independently of temporary numbers. The other loses an unused temporary. No sample or baseline changed.

### Emitted lines and trade-offs

I saved the complete `samples/AllFeaturesV2/out` tree immediately after each CLI run. Both trees contain the same 248 C# files and one project file. All file line counts match. Comparing corresponding lines gave **1,093 changed lines in 44 files**. `git diff --no-index --shortstat` counts these as 1,093 deletions and 1,093 insertions.

Replacing only `__e[0-9]+` with `__e` for a second comparison leaves four differences. The other 1,089 are temporary renumbering. This normalization measures textual churn only. The four changed expressions are longer, and generated output grew by 2,196 bytes overall.

| Generated file and line | Test | Bytes before | Bytes after |
|---|---|---:|---:|
| `SwitchExpressions/Program.cs:56` | String length | 131 | 518 |
| `SwitchExpressions/Program.cs:83` | Tuple position | 159 | 700 |
| `SwitchExpressions/Program.cs:88` | Second tuple position | 161 | 702 |
| `SliceableTypes/Program.cs:344` | List count, element and slice | 140 | 840 |

The native cases give up compact C# patterns and add flag checks, including for simple tuple fields. The experiment did not measure JIT output, runtime cost or compile throughput. It establishes the two L19 fixes and the checks below. It does not prove every combination of aliasing, nested patterns, exceptions and suspension, or revisit unrelated backend probes.

## Verification

Builds, tests and program runs used `taskpolicy -a`, SDK 10.0.113 and `DOTNET_USE_POLLING_FILE_WATCHER=1`. The SDK pin was local to the experiment.

- Both `dotnet build Mist.slnx` runs completed with zero warnings and zero errors. `dotnet format Mist.slnx --verify-no-changes` exited 0 without diagnostics.
- The before and after CLI runs of `samples/AllFeaturesV2` matched `samples/__baselines__/AllFeaturesV2.out` byte for byte. The two captures and the baseline have 3,863 lines and SHA-256 `2a07f1aea9bc67700f4085ec700e683ebd557c65060a595d0ef22d790739cb52`.
- The backend filter passed 11,752 of 11,752 cases in `TestResults/ledger/20261226-103826-4-dDPo47/`. Earlier iterations exposed twelve emission expectation failures and then one remaining parenthesis expectation. Both were inspected and addressed before the green runs.
- After the solution build, `LEDGER_NO_BUILD=1 taskpolicy -a tools/test-ledger/run.sh Mist.slnx` ran `dotnet test Mist.slnx --no-build` with TRX logging. All 39,307 tests passed in `TestResults/ledger/20261226-103944-5-Eh8yrj/`, including the Tier 6 baseline. The four assemblies passed 46, 331, 935 and 37,995 cases respectively. The failure file is empty.
- The ledger captured HEAD `051e844bb` plus the pending second change. Those exact source and test files were committed as `a8ede17c0` while the suite ran. The only subsequent tracked change is this report.
