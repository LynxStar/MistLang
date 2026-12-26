# Nested statement walk

MIST-4569 pairs two cases where scope exit emits an `await` but async promotion misses the binding. The before run used `dd1abf332fdb7839b70b27d76a55891f3f16167d`. The implementation and final test fixture are in `bcd3ccdbbf535e24eaf292bd272feccae09064a1` and `5d9b0f543ab7593b36d070367f8c8a0e8d2d88f8`.

## Probe output

The probes ran through `dotnet run --no-build --project Source/Mist.CLI -- run spikes/backend/probes/<case> --quiet` with SDK 10.0.113 at background priority on macOS.

**`L14/a`**, before and after, exit 0.

```text
  plain else
  else if
end
```

**`L14/b`**, before, empty stdout and exit 1. After, exit 0.

```text
  work done
end
```

**`L15/a`**, before and after, exit 0.

```text
  while body 0
  while body 1
  for body 0
  for body 1
end
```

**`L15/b`**, before, empty stdout and exit 1. After, exit 0.

```text
  work 0 done
  work 1 done
end
```

Before the change, each failing probe reported two `MIST0003` diagnostics from C#. The compiler treated `await` as an unresolved type or namespace and reported a conflicting declaration of `t`. After the change, all four exited 0 with empty stderr. The two controls matched their before stdout byte for byte. The failing probes now emit an async method and await the task in the branch or loop body that owns it.

## Shared walk

[`BodyWalker.NestedStatements`](../../../../Source/Mist/ProgramAnalysis/BodyWalker.cs#L26) projects immediate statement children from the existing child table. Each statement kind has one row. The table determines child order, includes the `else if` node and the counted loop initializer and body, and exposes a local function's body to callers that need to visit it. A missing row throws in production and fails the Tier 1 table coverage test. The release collector keeps block siblings together for the lifetime decision and stops at local function boundaries.

Backend audit locations below refer to the before revision. `Emitter/` and `Lowering/` are relative to `Source/Mist/Backends/CSharpTranspiler/`.

| Routine at the before revision | Result |
| --- | --- |
| `Lowering/DropInsertion.cs:472` `Collect`, `:490` `Nested` | Deleted `Nested` and its statement-kind switch. `Collect` delegates to `CollectNested`, which uses the shared children. The block's statement list still supplies the later siblings used by the release test. |
| `Emitter/LocalNames.cs:414,422` `Walk` | The statement overload gets children from the shared walker. The ordered mixed walk for `if`, `while`, and `for` uses the same table so that the loop initializer still comes before its expressions. Scope and binder registration stay with the name allocator. The block overload iterates the block's own list. |
| `Emitter/BodyEmitter.Leases.cs:520` `ReadsResumed` | Reads the shared branch children after the condition. Each arm starts with the same suspension state and the results are joined afterward. |
| `Lowering/LifetimeLowering.cs:151` `Lend` | Uses the shared branch children for exit releases. The alternative link identifies the next `else if` guard. The typed loop body identifies where repeated loans are renewed. |
| `Lowering/LocalReceiverLambdas.cs:37` `Enter` | Takes local declarations directly from the existing scope walk, which uses `BodyWalker.ChildrenOf`. Removed the block and loop initializer lists. |

The remaining role-specific routines inspected in the audit:

| Routine at the before revision | Reason to keep its traversal |
| --- | --- |
| `Lowering/UnknownBodyCloser.cs:127` `Closed(Statement)` | Rebuilds supported statement kinds from typed slots, with explicit acceptance and reconstruction rules for each kind. |
| `Emitter/BodyEmitter.cs:317,582,845,874,918` `EmitStatements`, `EmitStatement`, `EmitWhile`, `EmitIf`, `EmitLoop` | Uses sibling order for cleanup, dispatches target-specific emitters, and spells named conditions, branches, and loop clauses in C# positions. |
| `Emitter/GuardChain.cs:65` `EmitIf`, `Emitter/BodyEmitter.PatternOwners.cs:17,124` `EmitIfOrOwning`, `EmitWhileOrOwning` | Places the success and alternate bodies at distinct points in the lowered guard and releases pattern owners on the appropriate paths. |
| `Emitter/BodyEmitter.Leases.cs:19` `EmitFor`, `Emitter/ForLowering.cs:39` `Emit`, `Emitter/BodyEmitter.ForEach.cs:13` `EmitForEach`, `Emitter/BodyEmitter.Contexts.cs:55` `EmitWithScope`, `Emitter/LocalFunctionEmitter.cs:16` `Emit` | These typed emitters place the header, body, or function at a particular point in generated C# with the matching lifetime or callable boundary. |
| `Emitter/BodyEmitter.RegionsApart.cs:111` `ConditionsApart` | Follows the alternative link to find guards of a single `else if` chain for condition-lifetime analysis. |
| `Emitter/BodyEmitter.Leases.cs:74,596` `AwaitFollows`, `ContainsAwait`, `Emitter/BodyEmitter.OwedReleases.cs:158,187` `Evaluating`, `Evaluated`, `Emitter/BodyEmitter.RefLocals.cs:322` `DeferredAwaits` | The loop queries need post-initializer regions. The deferred-await queries need block siblings and a loop initializer's own exit scope. `ContainsAwait` and `Evaluated` already use shared child traversal where their policies allow it. |
| `Lowering/CloneDemand.cs:109,139,143` lease-copy discovery, `Emitter/AsyncLentLocations.cs:149` `In` | Both start from shared body traversal and query block siblings. Clone demand separately checks a counted-loop header lease against the repeated clauses. |

## Change size and validation

- Source code added 78 lines and removed 100. Tests added 84 lines and removed 0. Zero existing test expectations changed. The existing row-coverage test received its Tier 1 trait.
- Three new Tier 1 cases construct statements directly and check immediate children and order. One new Tier 2 case walks a hand-built body through the release collector and lifetime plan. It checks the `else if` body, counted loop initializer and body, and a separate local function boundary. All four new cases use in-memory fixtures.
- The first full run, `TestResults/ledger/20261226-102622-1-QDzGYd`, failed only the new Tier 2 case. The fixture assumed a plain relevant task in the initializer was automatically released. The corrected case uses a tracked linear initializer and keeps both task checks in the reported block locations.
- The final ledger at `TestResults/ledger/20261226-102917-2-lTDD9S` records `dotnet build Mist.slnx` with 0 warnings and 0 errors and `dotnet test Mist.slnx` with 39,305 passed and 0 failed. Its TRX confirms the new Tier 1 and Tier 2 cases, the row coverage test, and the existing Tier 6 baseline test. The run used `DOTNET_USE_POLLING_FILE_WATCHER=1` as documented for the macOS sample runner.
- `dotnet format Mist.slnx --verify-no-changes` exited 0 with empty output.
- Direct `AllFeaturesV2` runs before and after matched all 3,863 lines of `samples/__baselines__/AllFeaturesV2.out`. The comparison included all 248 emitted C# files under `samples/AllFeaturesV2/out`. Zero lines were added or removed.
- The probes, sample comparison, and suite showed no regression after the fixture correction. The investigation covered L14, L15, and the sample suite on macOS with .NET 10. Runtime performance and the other backend probes were outside the measurement.
