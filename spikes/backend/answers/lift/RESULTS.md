# The lifted call

**MIST-4570 · exploration on `spike/backend-answer-lift`**

All three programs reproduce on `dd1abf332` and print their expected output with
the changes in `065aab69f` and `38c647d32`. The emitter can treat the operand as
a zero-parameter expression lambda. It still has to choose a scheduler and the
shape of the task result. The other necessary change is at the enclosing struct
default, where C# needs a receiver the lambda can capture.

## What ran

I used the .NET 10.0.113 SDK on macOS, with a temporary SDK pin in this
worktree and Storm at `b71f6054`. Builds, runs, formatting and ledger runs
used `taskpolicy -a`. For example, from the repo root I ran
`taskpolicy -a dotnet run --project Source/Mist.CLI -- run spikes/backend/probes/L16/a --quiet`.
The observations below are from this branch. They include the direct control
and headings printed by L16/b.

### L16/a

Before, exit 0

```text
  read
result 5
```

After, exit 0

```text
  read
  source dropped
result 5
```

### L16/b

Before, exit 0

```text
direct:
  read
  source dropped
  result 5
lifted, with a Drop that is not async:
  read
  result 5
```

After, exit 0

```text
direct:
  read
  source dropped
  result 5
lifted, with a Drop that is not async:
  read
  source dropped
  result 5
```

### L17

Before, exit 1 with empty stdout. The two `MIST0003` diagnostics on
`out/L17/Program.cs` reported that a lambda in a struct cannot access instance
members of `this` and that `await` requires an async lambda. The struct copy
contained `Task.Run(() => await Compute())`.

After, exit 0

```text
  side work done
result 7
```

Two scratch variations of L17 also exited 0. Removing the held task from
`Compute` printed `result 7`. Replacing the constant return in that control
with an increment and return of a struct field, and reading the field from
the caller after `Run`, printed `result 1 count 1`.

## Which decisions are shared

Paths below start at `Source/Mist/Backends/CSharpTranspiler/`. The two
“before” columns refer to `dd1abf332`, the last column to `38c647d32`.

| Decision | Ordinary body before | Lift before | Shared path now |
| --- | --- | --- | --- |
| Hold a temporary and release it on exit | `Emitter/BodyEmitter.cs:362-372` for statements and `Emitter/BodyEmitter.Lambdas.cs:214-259` for expressions use `LifetimeLowering`. Its expression overloads at `Lowering/LifetimeLowering.cs:206-229` include loans, held operands and fresh receivers. | `Emitter/BodyEmitter.FreshReceivers.cs:42-58` only entered the scoped path for `FreshReceivers.Within`. The linear receiver in L16 is a held temporary. The gate missed it and `Emitter/BodyEmitter.cs:1280-1283` wrote the call directly. | Deleted `EmitScopedLift`. `Emitter/BodyEmitter.Lambdas.cs:230-284` uses the same `Lends`, `Lend`, `Released` and `EmitWrapped` for both. The task body evaluates `Open()` once and guards the release in a `finally` around the read. |
| Decide which calls need an await | `Emitter/BodyEmitter.cs:1171-1205` asks `CompletesPromoted`, including `Lowering/QualifiedCall.cs:192-210` for the actual implementation. `Emitter/StackSuspensions.cs:180-184` walks the current body with `OwnNodes` and `EvaluatedAwait`. | `Emitter/BodyEmitter.cs:1264-1273` asked `Lowering/AsyncLifts.cs:8-36`. Its private walk checked the bound method, so it saw the sync abstract slot while call emission saw the promoted struct implementation. | Deleted `AsyncLifts`. `Emitter/BodyEmitter.RefLocals.cs:312-325` factors out `EvaluatedAwaits` for the suspension check, initializer check and generated lambda. It follows the same evaluated children and stops at the same nested bodies as `Lowering/AsyncCallGraph.cs:238-268`. The lambda header and invocation now agree, including on L17's struct copy. |
| Reach a struct receiver | `Lowering/ReceiverDefaults.cs:46-84` surveyed lambdas and async blocks with `ThisReach`. Direct local lambdas used `Lowering/LocalReceiverLambdas.cs:37-81` and `Emitter/BodyEmitter.Lambdas.cs:67-77`. `Emitter/TypeEmitter.AbstractMethods.cs:121-173` carried a cell or saved a receiver for forwarded defaults. | The survey at `Lowering/ReceiverDefaults.cs:79` missed lifts. The ordinary public copy at `Lowering/DefaultMemberDuplication.cs:316-320` could still be required. The lambda at `Emitter/BodyEmitter.cs:1271-1283` had no legal receiver for its implicit call. | The survey at `Lowering/ReceiverDefaults.cs:41-46,74-86` shares `AsyncCallGraph.IsClosure`. `Emitter/TypeEmitter.AbstractMethods.cs:121-136,171-196` shares `EmitWithReceiver` with forwarded defaults and qualifies members via `ReceiverSpelling.Enter`. Existing cells stay in use. A local carries the struct for closures, with write-back in `finally` when `AsyncReceiverWrites.Of` finds writes. `LocalReceiverLambdas.DirectBindings` at lines 56-74 keeps directly called local lambdas on their existing by-reference path. |
| Set up and restore body state | `Emitter/BodyEmitter.Lambdas.cs:128-167,238-259` establishes lifetimes, construction context, result spelling, blocking mode, cleanup awaits and pending releases. Methods do this at `Emitter/BodyEmitter.cs:111-172`. | `Emitter/BodyEmitter.cs:1274-1289` and `Emitter/BodyEmitter.Construction.cs:440-453` each reset blocking and entered the operand. Neither set up the lambda's cleanup context. | Both copies are gone. `EmitLambda` at `Emitter/BodyEmitter.Lambdas.cs:131-184` scopes those choices. `WithCleanupAwaits` and `EmitOwing` isolate the nested body's releases. |
| Decide when to emit statements and how to deliver the result | `Emitter/BodyEmitter.Lambdas.cs:214-264` handles discard, unit, pattern owners, kept locals, hoisting, sequencing and conversion into the result slot. | Outside the fresh-receiver gate the two routes used `EmitExpression` or `EmitConstructionValue` directly at `Emitter/BodyEmitter.cs:1282` and `Emitter/BodyEmitter.Construction.cs:447`. | Deleted `TryEmitConstructionLift` and the inline lambda writer. `EmitLambdaBody` at `Emitter/BodyEmitter.Lambdas.cs:212-292` chooses the short form or the block, including `EmitWithPatternOwners`, `EmitApart` and `EmitSequenced`. The existing construction-value representation is available in both forms. |

## What remains specific to scheduling

`Emitter/BodyEmitter.Lambdas.cs:117-129` builds a temporary lambda view over the
original operand. It chooses `Task.Run` with `TaskProjection.RunArgument` where
needed to keep a nested task, or `Schedule` / `ScheduleAsync` for a result
carrying construction state. These helpers take a value and its construction
state together, so the lambda returns that pair directly and skips the normal
delegate registration. A suppression at `Emitter/BodyEmitter.cs:1260-1262`
already has a task and still evaluates its operand in place.

The interface default and the public struct copy both remain. In an experiment,
omitting the public copy left `worker.Run()` with no callable member. The copy
now schedules `async () => await __mistReceiverλ.Compute()`. The default itself
keeps its synchronous contract and existing completion path. The interface
version calls the synchronous slot. No new scheduler, diagnostic, language rule
or compiler stage was needed.

## Change size and coverage

Measured with `git diff --shortstat dd1abf332 38c647d32` per directory,
excluding this report.

| Directory | Files | Added | Removed |
| --- | ---: | ---: | ---: |
| `Source/` | 12 | 107 | 151 |
| `Test/` | 4 | 186 | 8 |

**Zero existing expectations changed.** Six existing test methods (eight
cases) now check for an empty or nonempty sequence of awaits instead of the
old boolean. The seven cases in `AsyncLiftDecisionTests` moved to Tier 2
because the decision walks the body and resolves the effective callee. The
counted-slice case was already Tier 2.

- Tier 1 adds two cases in `AsyncCallGraphDecisionTests` for the boundary
  between lifting a call and suppressing an implicit await.
- Tier 2 adds ten cases in `LiftedBodyTests`. They cover one guarded release,
  synchronous and asynchronous drops, a promoted read, both construction
  schedulers, synchronous and promoted implementations of a slot, a directly
  invoked local lambda, and write-back for both a lift and a braced async block.
  They inspect hand-built bodies and emitted fragments. None compiles a program.
- The focused ledger `TestResults/ledger/20261226-103855-3-lD7EyD/` passed
  124 of 124 cases. An earlier fixture build found an ambiguous `Class`
  helper. Qualifying the helper resolved it before any tests ran.

## Verification

Both runs of `samples/AllFeaturesV2` exited 0. Their stdout matched
`samples/__baselines__/AllFeaturesV2.out` byte for byte (3,863 lines,
112,314 bytes). **Zero emitted lines changed.** I saved the 248 C# files
before editing. To include the project file in the comparison I reran
the archived `dd1abf332` compiler on the same sample and verified that it
reproduced those C# files. Comparing the complete output directories with
`diff -qr` and `git diff --no-index --numstat` found all 249 files identical
at `38c647d32`, including `AllFeaturesV2.csproj`.

The full ledger at `TestResults/ledger/20261226-104001-4-YtxSq4/` ran
`dotnet build Mist.slnx` (zero warnings and errors) and
`dotnet test Mist.slnx --no-build` (39,313 passed, zero failures).
That includes 38,001 Mist tests, 331 CLI tests, 935 Storm source generator
tests and 46 Storm consumer integration tests. The base build also had zero
warnings and errors. `dotnet format Mist.slnx --verify-no-changes` exited 0
with no diagnostics.

## Costs and limits

- L16/a's read has no immediate await. Its synchronous lambda completes the
  async drop with `.GetAwaiter().GetResult()` in the guarded `finally`, as
  other synchronous lambdas do. That occupies a worker until cleanup finishes.
  A promoted read instead gets an async lambda and awaits cleanup there. The
  synchronous contract in L17 still waits for its task in place.
- The lift allocates a lambda and function type in the compiler. A captured
  struct default without a supplied cell needs a local copy in C#. The mutable
  control checks a write that finishes before the default returns. It cannot
  establish behavior under concurrent writes through another alias, reentrant
  callbacks or work that escapes the default. No timing or allocation benchmark
  was run.
- The receiver change covers restated defaults on non-ref structs. It leaves
  existing cell and ref-struct rules in place. The tests inspect the placement
  of the exception guard and the construction-state return path. The three
  programs do not throw or exercise every generic or construction-state case.
  No other probe families were investigated.
