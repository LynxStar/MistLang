# A check on the lowered form

> This is the MIST-4582 report, kept as written. MIST-4586 merged the check
> into `spike/staged-emitter`, adapted it to the merged steps, fixed the two
> lowering defects and the test input reported below, and put the release
> duties on the request. The current rules are in `STAGES.md` under "The
> check". What changed is in `NOTES.md` under MIST-4586.

**MIST-4582.** Every body the staged emitter lowers is now checked against five
rules before the whole-program passes run. A body that breaks a rule stops the
compile with an internal error that names the body and the rule.

The check accepts all 11 bodies of `HelloMist`, and `--pipeline staged` still
prints the same 459 bytes as `--pipeline standard`. It accepts 24 of the 25
bodies the existing lowering tests produce. The one it rejects is a test input
that reads a local nothing declares. On scratch programs outside the brief it
rejected two bodies the current lowering produced. Both are listed under
[What the check rejected](#what-the-check-rejected), and one of them is a
program that compiled under `--pipeline staged` before this change.

## Where it runs

`CloseDeclarations.Build` now asks `BodyCheck.Lower` for each body instead of
`BodyLowering.Lower`. That is the only edited line in an existing file.
`BodyCheck.Lower` lowers the body, checks it and returns it, so the check sits
between stage 3 and stage 4.

The failure is a `BodyCheckException`. It is not an
`UnsupportedConstructException`, so the driver does not turn it into MIST0736.
It reaches the command-line host, which reports it as MIST0423:

```
error MIST0423: Internal compiler error: Mist.Lowering.BodyCheckException, Lowered body
Probe.Program.InitializerLoan() breaks rule 3 (released exactly once): made is not
released when a step throws, ...
```

All findings of a body are listed in one message. The exception also carries
them as data.

The check is not called from `BodyLowering.Lower` itself. One existing test
would fail there (see below), and the brief forbids editing the lowering.

| File in `Source/Mist/Lowering/` | What it holds |
| --- | --- |
| `BodyCheck.cs` | The entry point, the rule names, the finding and the exception. |
| `BodyShape.cs` | Rules 2, 4 and 5. One walk of the steps, no paths. |
| `BodyPaths.cs`, `BodyPaths.Index.cs`, `BodyPaths.Steps.cs` | Rules 1 and 3. A walk of every path. |
| `ReleaseDuties.cs` | What the request says the body must release. |

None of these files names anything from `Mist.Backends`, declares a
thread-static field or keeps mutable static state. The one static field is an
immutable array of the five ways out.

## How each rule is decided

**Rule 1, defined before use.** The check walks every path through the body
and records for each local whether it is undeclared, declared without a value,
or holding a value. A step that reads a local in either of the first two states
is a finding. A local returns to undeclared when the block that declares it is
left, on every way out.

**Rule 2, settled operands.** Each operand position is a value, a place or a
holder. A value position takes a constant or a local. A member, static or
element place there is a finding, because the step would hide a read. An
element place must have a constant or a local for its array and its index. A
member place may sit on another place only when that holder is a struct. A
property that runs an accessor is not a place.

**Rule 3, released exactly once.** `ReleaseDuties` reads from the request
which values this body owes a release, and whether always or only while the
body still owns the value. Every `Release` step must match one of those
answers through its origin, and must sit under the ownership flag exactly when
the answer is "while owned". The path walk then counts. A release on a path
that does not owe one is a finding, and so is a value still owed where its
scope is left: at the end of the block, on `Return`, `Break` or `Continue`,
and at every step that can throw.

For a flagged value, "owed" follows the flag. Every write to an ownership flag
must be one the request asks for: its start value, a hand-off mark at that
expression, the store after a replaced value, a loan being filled, or a swap.

**Rule 4, no open type.** The type of every local, operand and operation is
tested, along with the holder and type arguments of a call, each argument
slot, the element type of an allocation and the type of a type test. A type
that mentions a type parameter, or is a generic definition with no arguments,
is a finding.

**Rule 5, structured exits.** The walk counts enclosing loops. A `Break` or
`Continue` at depth zero is a finding, and so is any step after a `Return`,
`Break`, `Continue` or `Unreachable` in the same block. I added one case the
brief does not state: a cleanup block starts at depth zero, and a `Return`
inside it is a finding. The path walk has no meaning for a cleanup that leaves
by itself. When rule 5 fails, rules 1 and 3 are not run on that body.

### How the path walk keeps paths apart

Rules 1 and 3 need more than the usual merge at a join. The current lowering
declares a loan with no value, fills it later, and releases it under a flag.
Read without the flag, the release reads a local that may have no value. A
pattern binding is stored under a test and read under the same test.

So a path state also records the value of each temporary truth value and each
ownership flag, when it comes from a constant, a copy or a negation. A branch
on such a local follows only the arm that agrees. A local the program declared
is never followed this way, so both arms of a branch on it are walked. The
value is forgotten once no later step reads the local, which lets paths merge
again.

A step can throw unless it is one of these: a declaration with no value, a
copy of a constant or a local, a storage default, a presence or type test of a
local, a negation, or a store of a constant or a local into a local. A
`Release` that throws counts as having released. This table is the check's
own. The stage contracts do not say which steps can throw.

## What the request had to carry that it did not

1. **Which values the body must release.** The request carries the lifetime
   plan, the closing, the clone derivation and the drop-capability query. The
   answer "this parameter is released, and only while owned" is derived from
   those inside the lowering, in six places. The plan answers one owner at a
   time and cannot list them. I added `ReleaseDuties`, a new file that derives
   the answers from the request alone.

   I did not add a field to `BodyRequest`. The duties are computed from the
   request on demand, so that `AnalysisHandoff.cs` stays untouched for the
   concurrent task and the hand-built requests in existing tests get the same
   answers. Two readings of the plan now exist, one in the lowering and one in
   `ReleaseDuties`. The duties belong on the request, computed once by the
   hand-off and read by both.

2. **Whether a value is a loan.** The temporary-owner queries answer "which
   values under this root expression are fresh or lent". The check has a
   release and needs to know whether its value is one of them. It walks the
   request's body and asks for every statement root. A query by value would
   replace that walk.

3. **Where a hand-off takes effect, in steps.** The plan puts a mark on an
   expression. No step says "the value of this expression is complete here".
   The only trace is the flag store the lowering writes. I did not add this,
   because it needs a change to the lowering. It is the largest gap in rule 3
   and is the first item under [What the check cannot see](#what-the-check-cannot-see).

## What the check rejected

### In what the brief names

| Body | Rule | Finding |
| --- | --- | --- |
| `HelloMist`, 11 bodies | | None. |
| Existing lowering tests, 24 bodies | | None. |
| `Sink.Pick`, from `ReleaseTests.AReturnDisarmsOnlyTheGuardOfTheValueHandedOn` | 1 | `flag is read before it is declared` |

`Sink.Pick` is a wrong input, though not a deliberate one. The test builds
`if (flag) { return a; }` with `LifetimeFragments.If`, which reads the shared
local `flag`. No statement in that body declares it and it is not a parameter.
The lowering is right to lower the read as written. I did not edit the test.
The other bodies in the three test classes that read `flag` declare it first.

To measure this I called `BodyCheck.Findings` at the end of
`BodyLowering.Lower` for one run of `Mist.Tests.Lowering` and logged the
result per body. That probe is not in the delivered code.

### In scratch programs

The brief did not ask for these. I ran six small programs through
`--pipeline staged` to see the check work on plans made by the real analysis.
A `linear class` is not refused by stage 2, so its bodies are lowered with
releases and checked. Stage 7 then refuses `OnExit` with MIST0736.

| Body | Rule | Finding |
| --- | --- | --- |
| `Program.InitializerLoan()` | 3 | `made is not released when a step throws` |
| `Program.Dead(Int32)` | 5 | `Evaluate follows Return in its block` |
| 38 other bodies in four programs | | None. |

**`InitializerLoan`** is `var made = Make(new Handle(1).GetId());` where
`Handle` is linear. I think the lowering is wrong. `Initialize` declares
`made` with no value and stores into it inside the block that holds the loan.
`LowerDeclaration` installs the cleanup for `made` only after that block. The
loan's own release runs between the two. If that release throws, `made` holds
its value and no cleanup releases it. This is the same kind of mistake as the
one that motivated the check. I read the step order from the lowering source
and the finding. I did not print the steps.

**`Dead`** is a `return n;` followed by a statement. The lowering emits a step
for every statement, including one after a `return` in the same block. I think
the lowering should stop a block at the first step that leaves it.
**Before this change that program compiled under `--pipeline staged` and
printed `1`. It now fails with MIST0423.** I confirmed both by building once
with the call switched back. `--pipeline standard` is unaffected.

The 38 passing bodies include a release on a throwing path, a value handed on
under one branch, a `break` out of a loop that holds a value, a replaced
local, a loan, a constructor that delegates with an owned parameter and a
field replaced through its owner. None of them discards an owed result.

## What the check cannot see

1. **A hand-off written at the wrong step, or not written.** The check
   confirms that each flag store is one the plan marks. It cannot tell that a
   marked hand-off has no store, or that the store sits after a step that can
   throw. Clearing the flag after the call instead of before it passes, and
   both the caller and the callee would then release.
2. **Evaluation order against the source.** A step reads its operands when it
   runs. An operand that should have been captured before a later write is
   still a well-formed step.
3. **A temporary that is never released at all.** Held operands, discarded
   results, replaced values and loans are found through their `Release` step.
   One with a release on some ways out is caught. One with no release
   anywhere is not. The receiver, parameters, declared locals and the storage
   of a `Drop` are checked for a missing release.
4. **Two names for one value.** A replaced value is read into a temporary and
   the temporary is released. The check trusts that the temporary holds the
   old value. It does not see a value released once under each of two locals.
5. **A wrong plan.** The plan is taken as true.
6. **What a release does.** Which `Drop` runs, and whether it waits, is not in
   the step.
7. **A step wrongly listed as unable to throw.** The list above is short and
   everything else can throw, but it is the check's own.
8. **Arms a constant excludes.** A branch on a constant or on a followed
   temporary walks one arm. The other arm is still covered by rules 2, 4
   and 5.
9. **Unreachable steps that are not directly after an exit**, such as a step
   after a branch whose two arms both return. A missing `Return` and a loop
   that never ends are also not findings.
10. **Types the steps do not carry.** The declaring type of a called method or
    of a field is not tested. The closed holder on the step is.
11. **Waits.** `Suspend` is a step that can throw. Nothing is checked about
    values that live across it.

Two limits of the walk itself. A struct local filled field by field with no
whole value would be a rule 1 finding. More than 65,536 path states at one
step stop the check with an error, and a body with *n* independent ownership
flags in one scope has 2^*n* states. Neither occurred. I did not measure the
cost of the check.

## What STAGES.md should gain

I did not edit `STAGES.md`. These belong in it.

* A row between stages 3 and 4: input `BodyRequest` and `LoweredBody`, output
  the same body, decision "none; refuses a body that breaks a rule".
* The five rules, and the sentence that the final walk "does not yet prove
  definite assignment or exactly-once release" removed.
* The operand positions of rule 2: value, place and holder.
* Which steps can throw.
* That a local's scope is the block holding its `Declare`, and that an owed
  value must be released by the time that block is left.
* That a cleanup block cannot leave by `Return`, `Break` or `Continue`.
* The origin contract rule 3 relies on. A `Release` carries the declaration,
  parameter, receiver key, member, assignment or expression the plan owes.
  An ownership flag carries its owner. A flag store carries the marked
  expression.
* That a step after an exit in the same block is refused, with the decision
  on who drops unreachable statements.

## When this meets `spike/staged-emitter`

I did not merge anything. I fetched `spike/staged-emitter` at `835908f57`
(MIST-4581) and ran `git merge-tree` against it. I did not build the result.

* One conflict, in `ClosedProgram.cs`, on the line that lowers a body. That
  branch rewrote it as
  `BodyLowering.Lower(analysis.Request(signature.Key.Declaration, signature.Closing))`.
  The call becomes `BodyCheck.Lower(...)` with the same argument.
* `BodyShape` will not compile there. `Call.Holder`, `Call.TypeArguments` and
  `GetProperty.Holder` are gone, replaced by a `MethodKey`. Rule 4 has to read
  the closed owner and arguments from the key.
* `PayloadPlace` is a new operand. The check stops with "no row for the
  operand" until it has one, which is the intended behaviour for an unknown
  kind. That place is valid only where a test proved the optional holds a
  value, which the path walk could check the way it checks a flagged release.
* Field initializers and getter bodies are lowered as bodies there. I did not
  check whether they all pass through the one call.

## Lines added

| | Files | Lines |
| --- | ---: | ---: |
| Source, new | 6 | 1,672 |
| Source, edited | 1 | 1 added, 1 removed |
| Tests, new | 1 | 325 |

Counts are `git diff --numstat` against `9f0e7e152`.

## Verification

Code revision `bd7ab25c8`, macOS arm64, SDK `10.0.113` selected by a
`global.json` local to the worktree and not committed. Builds, tests and
program runs used `taskpolicy -a`. Program runs also had
`DOTNET_ROLL_FORWARD=Major` set, and the ledger had
`DOTNET_USE_POLLING_FILE_WATCHER=1`.

* `mist run samples/HelloMist --pipeline staged --quiet` and its `standard`
  counterpart both exited 0 with empty stderr. `cmp` matched all 31 lines and
  459 bytes. Both had SHA-256
  `a9696ae44617171967672c7f77d99b7b5d08dbbfaae46bc1400037e5e479bcb7`, the
  value `NOTES.md` records.
* `dotnet build Mist.slnx --no-incremental` reported zero warnings and zero
  errors. `dotnet format Mist.slnx --verify-no-changes` exited 0 with no
  output.
* `LEDGER_NO_BUILD=1 tools/test-ledger/run.sh Mist.slnx` ran `dotnet test` on
  the built solution. All 39,361 cases passed in the four assemblies: 25 more
  than `NOTES.md` records, which are the new ones. The run is
  `TestResults/ledger/20261226-141525-2-AyTkoI/`.
* `BodyCheckTests` holds the 25 new Tier 1 cases in 19 methods. Every body is
  built by hand from steps, and every request from a hand-made plan. None
  lowers or compiles anything.

| Rule | Wrong body | Right body |
| --- | --- | --- |
| 1 | `ALocalGivenAValueOnOneArmOnlyIsReadWithoutOne`, `ALocalReadAfterTheBlockThatDeclaresItIsUndeclared` | `ALocalGivenAValueOnBothArmsIsDefined`, `AReadGuardedByTheTestThatGuardedTheStoreIsDefined` |
| 2 | `AnOperationReadsAFieldOnlyThroughAReadStep(settled: false)` | the same, `settled: true` |
| 3 | `AReleaseOnlyAtTheEndAndBeforeAReturnIsSkippedWhenACallThrows` | `CleanupOnEveryWayOutReleasesOnceOnEachOfThem` |
| 4 | `ALocalTypedByATypeParameterIsOpen(closed: false)` | the same, `closed: true` |
| 5 | `ABreakOutsideEveryLoopIsRejected`, `AStepAfterAReturnInItsBlockIsRejected` | `ABreakInsideALoopAndAReturnLastInItsBlockAreStructured` |

The rule 3 wrong body is the form the brief describes: a release at the end
of the block and before a `return`, a call in between, no cleanup. Its one
finding is `a is not released when a step throws`. Rule 3 has seven more
tests: each of the five ways out with and without cleanup, a flagged release
that is accepted, an unflagged release of a value handed on, a flag cleared
where the plan marks nothing, a second release, a value never released and a
release the plan does not owe. One more case checks that the exception names
the body and each rule.

The scratch programs are not in the repository. Each was run once with
`mist run <dir> --pipeline staged --quiet`, and once with `standard` to
confirm it is a valid program.

## Not done

* The two lowering defects above are reported, not fixed.
* `Sink.Pick` still reads an undeclared local in its test.
* The duties are not a field of `BodyRequest`, and the lowering does not read
  them.
* No step marks where a hand-off takes effect.
* No test compiles a program with the check. The pipeline call is shown by the
  `HelloMist` run and by the two MIST0423 failures above.
* The check is not adapted to `spike/staged-emitter` at `835908f57`.
