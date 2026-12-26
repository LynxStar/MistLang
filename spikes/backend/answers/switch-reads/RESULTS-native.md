# Native switch patterns

**Both L19 cases print `one` after one read. All 249 files emitted for AllFeaturesV2 match the base byte for byte.** Nine of the ten existing expectations changed by [MIST-4571](RESULTS.md) have their base text back. The tenth checks that a rejected plan leaves the first temporary available.

This is MIST-4576 on `spike/backend-answer-switch-reads`. I compared the base `dd1abf332`, the starting branch `dbd606b18` and the implementation `f5858e568` in the same isolated worktree. The base run used the base emitter with `git diff --exit-code dd1abf332 -- Source` clean. All three runs used the same probes and samples.

## What ran

The starting branch and this change produced identical stdout for all three probes. These are the final captures.

### [L19/a](../../probes/L19/a/Program.mist)

```text
  read 1
  dropped after 1
fresh subject: one
```

The base printed two reads, `dropped after 2` and `fresh subject: other`. The two separate C# switches still share the flag and value inside the cleanup scope.

### [L19/b](../../probes/L19/b/Program.mist)

```text
  read 1
no guard:         one
  read 1
propagating guard: one
```

Each call gets a fresh probe. On the base the unguarded call gave the same answer, while the propagating guard printed reads 1, 2 and 3 and selected `other`. The generated `L19b/Program.cs` now shows both strategies side by side. Lines 41–71 share `__e4` and `__e5` across three separate tests, including the one after the false guard. Line 92 reads

```csharp
return probe switch { { Next: 2 } => "two", { Next: 1 } => "one", var _ => "other" };
```

### [L12](../../probes/L12/Program.mist)

All three revisions printed

```text
direct: one, field after: 0
nested: one, field after: 0
```

## Where the shared plan applies

[Switch expressions, requirement 8.5–7](../../../../specs/switch-expressions/requirements.md#requirement-8-when-guard-type-checking) requires first-demand reads, reuse across arms and preservation of borrowed locations. In the [emitter](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/), `EmitObservedSubject` checks the native case before calling the single `PlanSwitchReads`. The check builds no cells or decisions.

| Site | When it uses the plan |
|---|---|
| Ordinary native subject | Only when a reached pattern needs a getter after a separate test (`ReadsAfterTest`), with no write to a tested copy. The existing receiver and optional-copy exclusions still apply. Repetition by itself leaves the patterns in C#. |
| Native switch testing a live location | Separate tests can read the location again. The base `RepeatsRead` checks paths from earlier arms. A repeated property qualifies when `RunsGetter` holds or a guard has preceded the repeat. The base list-size check and `RepeatsNarrowedWrite` also apply. |
| One C# switch per arm | `DeclareSwitchReads` tries planning with even one member-testing arm, including handoff and propagation. Declarations precede the first arm and recursive continuations reuse the same plan. |
| Conditional and ref conditional selection | `EmitLocationSelection` tries planning for multiple member-testing arms or a repeated narrowed write. The first condition declares cells that later conditions reuse. |

The native rows apply wherever `EmitSwitchSubject` is used, including a value, a single statement, a capture, a switch numbering the selected location and a switch in a guard. The native and conditional sites ordinarily need two member-testing arms. A repeated narrowed write can qualify with one. All three sites need at least one stored read, safe storage and a decision for every reached arm. The copy, binding and suspension checks remain in force.

Split accesses such as qualified getters can still use `SharedReads` first. Sequential dispatch accepts that route for a saved subject when the cells need no ref struct storage. Resumable guards retain their own flow proof and deferred tails retain their projection and match capture rules. Both observation cells and split reads use the same `ReadOnce` renderer. The [earlier inventory](RESULTS.md#dispatch-inventory) describes the dispatch routes.

## Output and cost

I saved each complete `samples/AllFeaturesV2/out` tree immediately after the CLI run. The starting branch differed from the base on 1,093 lines in 44 files and added 2,196 bytes. Recursive diff and a separate comparison of relative paths and raw file contents found **zero differences** between the final and base trees. Each holds 248 C# files and one project file totaling 2,806,561 bytes. No temporary numbers were normalized.

| Expression | Base bytes | Starting branch bytes | Final bytes |
|---|---:|---:|---:|
| `SwitchExpressions/Program.cs:56` | 131 | 518 | 131 |
| `SwitchExpressions/Program.cs:83` | 159 | 700 | 159 |
| `SwitchExpressions/Program.cs:88` | 161 | 702 | 161 |
| `SliceableTypes/Program.cs:344` | 140 | 840 | 140 |

| Diff against `dd1abf332` through `f5858e568` | Files | Added | Removed |
|---|---:|---:|---:|
| `Source/` | 10 | 174 | 156 |
| `Test/` | 5 | 127 | 5 |

The reports are excluded. **One existing expectation differs from the base.** In `OrderedReadEmissionTests.AnArmThatAloneReadsMembersTestsTheGetterInItsGuard`, the base reserved `__e1` for a subject before discovering that only one arm tested members. The unchanged pattern and guard now use `__e1` and `__e2` in place of `__e2` and `__e3`. Restoring that gap would consume a name for a discarded plan. The entire `StructLeaseEmissionTests.SwitchObservations.cs` file, including all three rows of `ASwitchThatLendsALocationTestsItsPropertiesInOneNativeSwitch`, matches the base. The qualified receiver theory retains its original native assertion and the added sequential row.

The cost is more emitter code and a separate path walk for live subjects. The walk uses the base spelling and position rules for admission. The planner still identifies actual observations by resolved member and receiver. Copies share a cell object for identity so comparing receivers consumes no names. Access text can now require a delegate, allowing list indexes and slices to refer to a size cell only when rendered. Split reads take names on entry or declaration after selection. I did not benchmark allocations, compiler throughput or generated code performance.

## Verification and limits

I used macOS, `taskpolicy -a`, .NET SDK 10.0.113 and `DOTNET_USE_POLLING_FILE_WATCHER=1`. Programs ran with `dotnet run --project Source/Mist.CLI -- run <directory> --quiet`. The SDK pin was local.

- All three AllFeaturesV2 captures matched `samples/__baselines__/AllFeaturesV2.out` with `cmp` (3,863 lines, SHA-256 `2a07f1aea9bc67700f4085ec700e683ebd557c65060a595d0ef22d790739cb52`). All final CLI captures had empty stderr.
- Tier 2 tests use hand-built inputs. The ordinary three-arm control now checks native patterns. The held and propagating cases still check shared reads. Two additional cases check a guard before a repeated live auto-property and a later ref property that prevents planning after two reads were considered. The two Tier 1 renderer cases remain. No new test compiles a program.
- With the starting emitter, seven of 14 focused cases failed in `TestResults/ledger/20261226-104824-1-QIKW4u/`. The rejected plan left the first pattern at `__e5`. The regression assertion isolates the first name from unrelated pattern formatting. All 11,754 backend cases passed in `TestResults/ledger/20261226-104917-2-3aCFTX/` before the final split-read naming change.
- `dotnet build Mist.slnx` finished with zero warnings and zero errors. `dotnet format Mist.slnx --verify-no-changes` exited 0 without diagnostics.
- At `f5858e568`, `LEDGER_NO_BUILD=1 taskpolicy -a tools/test-ledger/run.sh Mist.slnx` ran `dotnet test Mist.slnx --no-build` with TRX logging against that build. All 39,309 cases passed in `TestResults/ledger/20261226-105256-3-PVryY7/` (46, 331, 935 and 37,997 across four assemblies). The failure file was empty. The TRX results confirm the Tier 6 baseline, all three restored location rows and both L19 per-arm rows passed.

### Boundaries of the result

The byte comparison covers this sample composition and SDK. The probes exercise a held subject, propagation and struct copies. They leave other combinations of aliasing, exceptions, nested patterns and suspension unproven.

The hand-built rejected-plan case also illustrates an existing limitation. With a ref property in a later arm, planning fails and the native fallback keeps `First: 5` beside the captured `Ratio` inside the pattern. The promoted comparison runs in the guard. A getter with effects could therefore run before that comparison. The test checks numbering only. I did not establish whether that model can arise from valid Mist source or change fallback ordering.

Separately, `QualifiedBoundedReceiverTests.AQualifiedPropertySharesItsHiddenNameWithNoQualifiedMethodOfItsName` already carries method Tier 1 under class Tier 2 at `dd1abf332`. That unrelated metadata is unchanged. The switch cases in that class carry only Tier 2.
