# Owned values and releases in the body stage

MIST-4578, exploration branch `spike/backend-stage-releases`. The compiler changes take **107 more distinct bodies** of
`samples/AllFeaturesV2` through lowering, with no losses. The output is byte-for-byte unchanged. Of the 108 bodies
whose initial reasons were confined to owned values, release, replace or swap, 106 now lower. The other two
need an await.

## Measurement

The starting revision is `96745476f`. The final measurement uses `da2228c71`, including the style fixes.
I used the .NET 10.0.113 SDK on macOS arm64, with background priority and
`DOTNET_USE_POLLING_FILE_WATCHER=1`. The switches remain off by default. To repeat the measurement on a clean build,
use an unused report path because the writer appends.

```sh
taskpolicy -a dotnet build Mist.slnx
report=$(mktemp)
MIST_SPIKE_SPECIALIZE_ALL=1 MIST_SPIKE_LOWERED_BODIES=1 MIST_SPIKE_LOWERED_REPORT="$report" \
  taskpolicy -a dotnet Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll run samples/AllFeaturesV2 --quiet
python3 spikes/backend/lowered-copies/measure.py "$report" 300
```

A body is the triple of declaring type, member and source offset. It counts only when **every** emission lowers,
except where stated. Statement counts exclude blocks. The 20-statement cutoff uses the same statement count
in column 5. In this run each large body has one emission.

| Measure | Before | After |
|---|---:|---:|
| Emissions | 1,355 / 3,401 (39.8%) | 1,468 / 3,401 (43.2%) |
| Copy emissions | 463 / 1,403 (33.0%) | 479 / 1,403 (34.1%) |
| Distinct bodies | 1,092 / 2,602 (42.0%) | 1,199 / 2,602 (46.1%) |
| Distinct bodies with any emission lowered | 1,131 / 2,602 | 1,238 / 2,602 |
| Statements by emission | 2,087 / 13,452 (15.5%) | 2,441 / 13,452 (18.1%) |
| Statements in distinct bodies | 1,703 / 11,541 (14.8%) | 2,051 / 11,541 (17.8%) |
| Bodies of at least 20 statements | 6 / 110 (5.5%) | 8 / 110 (7.3%) |
| Static releases in lowered emissions | 6 in 6 emissions | 62 in 44 emissions |

The two large gains are `AutomaticClone.Program.RunDemo` and `QualifiedArrayStorage.Program.RetainPageInList`.
The extra body beyond the 106 is `SourceList.Program.Leases`. It had only a printer refusal for passing by location.
A borrowed reference value going into a location parameter gets a private temporary holding the reference. The call
passes that place. This also takes five `QualifiedArrayStorage.Program` bodies through a refusal that had been hidden
behind the ownership checks.

For the 108, I combined each body's starting reasons across all copies and kept bodies whose nonempty set used only
the three owned type refusals, release refusals, member releases, `ReplaceExpression` and `SwapExpression`.
The two remaining bodies are `SubstructuralFieldDiscipline.RelevantTaskHolder<int>.Drop` (4 statements, `Task<int>`)
and `SubstructuralFieldDiscipline.LinearValueTaskHolder<int>.Drop` (1 statement, optional `ValueTask<int>`).
Both stay wholly on the existing path with `release: requires awaiting`.

## What the steps say

- **OnExit(during, cleanup)** runs the cleanup block whenever control leaves the protected block, including a return,
  break or failure. It generalizes `Held`, whose only cleanup was an unconditional local release.
- **Release(place)** ends what the indicated location owns at the instant the step runs. A field or automatic
  property's storage can be the place, so a swap before exit changes what ends.
- **StorageDefault(type)** produces the value installed in a location vacated by a take.

An ownership flag is a mutable truth local. Its declaration, every change and the branch testing it use existing
steps. A declaration starts protection after initialization. The plan's `MarksAfter` can give the value away,
restore ownership after a store, or wait for a later argument to finish evaluating. A call that needs a receiver
to be present guards the handoff with a test of the settled receiver. The call still runs and can fail.
A held operand stays protected through a later argument that can throw. A temporary lent for a read can end at
the end of the initializer. A relevant receiver kept by the enclosing scope starts with an unarmed release and
arms it only after successful evaluation.

Nested cleanups end locals and then parameters in reverse order, followed by the owned receiver. A `Drop` wraps
its storage in the opposite order so cleanup runs in declaration order, even when an earlier slot's release fails.
An affine local can be forgotten. A droppable affine field can still be owed by its container.

The order for `=:` follows ownership-v3 requirement 8.5. Capture the replacement, find and read the slot, install
the replacement and yield the saved value. Discarding the result ends it at the statement when the plan says so.
A swap reads both before either write and snapshots any conditional ownership bits before changing either bit.
An ordinary overwriting assignment that owes the old value uses `OnExit` to install the incoming value even when
the old release throws. The printer only spells these operations, including the existing return-step name for
a release that also ends a returned value. The gate still validates the entire body before committing any output.

## What Stage 5 should hand over

The plan is keyed by the generic body's objects. `ReleaseOf` alone gives an upper bound in one direction and omits
some obligations in the other. Stage 5 was left unchanged. To remove the remaining inference, its answer should include

1. A closed decision or an explicit condition on the substitution for every owner, including parameters, the
   receiver, fields and temporary results. Give the exact release kind, actual release capability and whether the end
   suspends. Distinguish scope exit from an installed slot's end. A written occurrence of a type parameter currently
   triggers narrowing of a local or parameter by the closed discipline and drop capability.
2. The complete ordered member obligations, the entry holding for each one and the storage actually owned by this
   member. Include the relevant parameter approximation now read through `Follows` and `Narrowed`, uncovered affine
   storage, and the receiver key now supplied separately by `OwnedReceivers.Of`.
3. Each temporary's acquisition, home and exit, including the boundary between a loan kept by the initialized local
   and a receiver used only to compute its initializer. These answers come separately from `LentValues` and
   `FreshReceivers`. Include lease copies and whether a slot has been constructed.
4. The exact transfer point after conversion and argument evaluation, the condition for entry into the call and the
   source of each swapped holding. Keep the existing identity links for marks, replacements, discarded results and
   held operands. State the closed choice for path-dependent handoffs and any construction state carried into the body.

## Comparison with DropInsertion

The report's twelfth column records raw differences for bodies that reach the release check. Column 8 includes any
refusal of the resulting lowered steps. The gate compares local declarations, released parameters and storage with
the existing emitter. It also checks for awaited releases. These are all the observed raw differences, each
`None` from `LifetimePlan.ReleaseOf` and `AtExit` from `DropInsertion`.

| Body | Owner | Result |
|---|---|---|
| `DropSemantics.Program.IsIntact` | relevant parameter `seal` | Construction tracking keeps this body out |
| `DropSemantics.Program.Inspect<Permit>` | relevant parameter `value` | Construction tracking keeps this body out |
| `SubstructuralFieldDiscipline.LinearHoldsAffine.Drop` | field `Inner` | Lowered |
| `SubstructuralFieldDiscipline.AffineHoldsAffine.Drop` | field `Inner` | Lowered |
| `SubstructuralFieldDiscipline.RelevantBox.RelevantBox` | relevant parameter `value` | Lowered |
| `Exchange.Program.Read` in the probe | relevant parameter `receipt` | Lowered |

The relevant parameters get an initial obligation subject to the plan's narrowing. The affine fields lack automatic
coverage and have a drop. After accounting for those facts and closed types, **zero** checked bodies had an effective
release disagreement. There were no local lease revisions in these comparisons. This check does not compare bodies
already refused by lowering or prove equality on arbitrary paths.

The generic upper bound narrowed away for `Exchange.Program.Forward<Ticket>` and
`CopyProbe.Booth.Forget<Ticket>` and `Forget<Plain>`. The corresponding closed checks agreed. In the sample,
`QualifiedArrayStorage.UserList<AffinePage>` recorded narrowing in `Add`, `StoreAt`, `Insert` and `ReplaceAt`.
These bodies had other blockers and never reached the gate comparison.

## Code and old paths

Counts from `git diff --numstat 96745476f da2228c71`, including blank lines. Probes add 198 lines separately.

| Area | Added | Removed |
|---|---:|---:|
| `Source/Mist/Lowering/` | 526 | 106 |
| `LoweredBodyPrinter*` | 30 | 16 |
| `LoweredBodyPath*` | 129 | 97 |
| `Test/Mist.Tests/Lowering/` | 295 | 0 |

Under `Source/Mist/Backends/CSharpTranspiler/`, a successful `Emitter/BodyEmitter.cs` call to
`EmitMethodBody` returns at the gate. It skips the following work.

| File | Routines bypassed for the body |
|---|---|
| `Emitter/BodyEmitter.cs` | `Held`, `HeldParameters`, `EmitWrapped`, `EmitBlock`, `EmitStatements`, `EmitEach` |
| `Emitter/BodyEmitter.ReturnedLoans.cs` | `EmitDiscardedExpression` |
| `Emitter/BodyEmitter.Exchange.cs` | `EmitReplace`, `EmitSwap`, `EmitReplacingAssignment`, `ReplacementStore` |
| `Lowering/ExchangeLowering.cs` | `Replace`, `Swap`, `Assign` |
| `Lowering/LifetimeLowering.cs` | `Enter`, `Lend`, `Declare`, `Flag`, `EnterFlag`, `MarksAfter`, `ArgumentHandoffsAfter`, `EmitSwappedFlags` |
| `Lowering/LifetimeLowering.FreshReceivers.cs` | `LendToScope`, `LendToRound` |
| `Lowering/DropInsertion.cs` | `EndChain`, `ScopeExitChain`, `DropChain` for body releases |
| `Lowering/DropInsertion.Synthesized.cs` | `StorageDrop`, `FieldDrop`, `SlotDrop` |

The gate still calls `StorageOwner`, `ReleasedParameters`, `ReleasedStorage`, `ReleaseOf`, `Releases`,
`AwaitsDrop` and `ExitAction` for eligibility and comparison. The printer uses `HasReturnStep` and `ExitAction` to
spell the release entry point for a closed type. Generated helpers outside this body still use the existing backend.
No Stage 5 or old emitter source or tests changed. No new thread-static fields or backend references in lowering.

## Validation

With both switches on, the starting run and the runs after member cleanup, exchange and temporary lifetimes all
printed 3,863 lines with SHA-256 `cc116d67f1686ce567fc459a853cd1621799eb0ea5ff3ffa026d5ef0f7d6e66a`.
Distinct coverage rose to 1,190 after member cleanup and 1,199 after exchange. With both switches off, all 3,863 lines
matched `samples/__baselines__/AllFeaturesV2.out` (SHA-256
`2a07f1aea9bc67700f4085ec700e683ebd557c65060a595d0ef22d790739cb52`). The pre-existing four differences between
settings are the specialized type names printed by `GenericExtensionMethods` on lines 2307–2310.

The probe directories contain the source and expected output. I ran each with the switches both on and both off and
compared the bytes against its expected file. The reports confirm which bodies supplied the output.

| Program | Lines | What the order demonstrates |
|---|---:|---|
| [exits](probes/exits/Program.mist) | 22 | `Pair.Drop` ends 1 then 2 normally. On early return it ends 2 explicitly, then 1. In `Fail`, conversion throws before entry to `Send`. The fresh argument 5 ends before locals 4 and 3. `Choose` ends only the unreturned value. `Finish` ends parameter 10 before receiver 9. `Send` ends 12 then 11. `Temporary` ends 13 before printing the copied read. |
| [exchange](probes/exchange/Program.mist) | 16 | `Rotate` swaps without a release. Discarded 1 ends before the next print, held 2 ends at method exit, then the pair ends 3 and 4. The relevant argument and local each end receipt 5. `Forward<Ticket>` forgets 6 and `Forward<Page>` ends 7. |
| [copies](../../lowered-copies/probes/copies/Program.mist) | 31 | `Forget<Ticket>` and `Forget<Plain>` have zero release steps. `Keep<Seal>` and `Keep<Bond>` have two each, with the nested release first on early return. |

Every member of the new probes lowered except `Exits.Program.Main`, whose exception-catching harness uses a union
and catch machinery. The throwing method itself lowered. The temporary read initially released 13 too late in this
spike. Distinguishing `InitializerReceivers` from loans held by the declared local corrected the order. I found no
new old-emitter defect in these runs.

The 15 cases in [ReleaseTests](../../../../Test/Mist.Tests/Lowering/ReleaseTests.cs) are Tier 1. They supply bound
nodes and lifetime plans by hand, call `BodyLowering.Lower` and examine the steps. There are no program compilations
in these tests. The focused run passed all 15 at `TestResults/ledger/20261226-124048-3-dffmtX/`.

At `da2228c71`, the full run in `TestResults/ledger/20261226-124301-4-TcmcOy/` built `Mist.slnx` with
zero warnings and zero errors. The ledger ran `dotnet test Mist.slnx --no-build` on that build. All 39,280 tests
passed (37,968 compiler, 331 CLI, 935 generator and 46 consumer integration). The failures file was empty.
`dotnet format Mist.slnx --verify-no-changes` exited successfully with no diagnostics.

## Remaining blockers

1,403 distinct bodies still have at least one existing-path emission, down from 1,510. The ranking counts a body
once per distinct reason. The leading barriers are optional types, built-in operators on non-primitives, refinements
and arrays or spans. Newly visible reasons include the types of the slots used in exchanges. Indexed exchange still
needs element locations (35 bodies each for replace and swap). `RuntimeDependentValues.ClosingComposition.TupleEntries`
has an unsupported member location. Every such body has other blockers. Owned pattern binding, construction state,
borrow markers, deferred selection of an argument owner and awaitable releases remain outside this implementation.
The gate still refuses the entire body in an unsupported case.

The table gives both rankings from `measure.py`. Each triple is **distinct bodies / statements in those bodies /
bodies blocked only by this construct**. Rows are sorted by the final count. The initial rank is included so the
starting order can be recovered. An empty rank means no occurrence. Tied counts have the same significance.

| Final rank | Initial rank | Construct | Before | After |
|---:|---:|---|---:|---:|
| 1 | 1 | `type: optional` | 266 / 2525 / 34 | 297 / 2726 / 34 |
| 2 | 2 | `operator: built-in operator over a non-primitive` | 204 / 1905 / 9 | 204 / 1905 / 9 |
| 3 | 3 | `type: refined` | 200 / 1929 / 17 | 200 / 1929 / 17 |
| 4 | 4 | `type: array or span` | 183 / 2812 / 6 | 185 / 2818 / 7 |
| 5 | 5 | `conversion: constructed generic to constructed generic` | 144 / 2690 / 0 | 144 / 2690 / 0 |
| 6 | 6 | `type: constructed generic the target supplies` | 133 / 1859 / 11 | 133 / 1859 / 26 |
| 7 | 7 | `expression: IndexExpression` | 127 / 2387 / 3 | 129 / 2407 / 5 |
| 8 | 8 | `pattern: type test through a union, a refinement or dependent captures` | 124 / 1829 / 0 | 124 / 1829 / 0 |
| 9 | 9 | `type: function` | 112 / 1564 / 1 | 112 / 1564 / 1 |
| 10 | 10 | `type: union` | 97 / 1037 / 2 | 99 / 1048 / 2 |
| 11 | 11 | `access: TypeResult` | 97 / 867 / 0 | 97 / 867 / 0 |
| 12 | 12 | `type: constructed generic that stays shared` | 94 / 1078 / 9 | 94 / 1078 / 9 |
| 13 | 13 | `member: declared in a generic type that stays shared` | 91 / 173 / 7 | 91 / 173 / 7 |
| 14 | 14 | `backend: member emitted async` | 89 / 1329 / 17 | 89 / 1329 / 17 |
| 15 | 15 | `call: closing, spread or catch machinery` | 88 / 1229 / 1 | 88 / 1229 / 4 |
| 16 | 16 | `call: parameters of a generic without the types they were bound against` | 88 / 1652 / 5 | 88 / 1652 / 5 |
| 17 | 19 | `expression: ResultConstructionExpression` | 71 / 404 / 40 | 71 / 404 / 42 |
| 18 | 41 | `expression: VoidLiteralExpression` | 42 / 888 / 3 | 67 / 991 / 3 |
| 19 | 20 | `call: function value` | 65 / 1062 / 0 | 65 / 1062 / 0 |
| 20 | 22 | `type: tuple` | 61 / 884 / 0 | 61 / 884 / 0 |
| 21 | 23 | `backend: construction parameter, respelled parameters, captured context or constructor exit` | 60 / 106 / 0 | 60 / 106 / 0 |
| 22 | 24 | `expression: ArrayLiteralExpression` | 60 / 1266 / 0 | 60 / 1266 / 0 |
| 23 | 25 | `call: local function` | 58 / 682 / 0 | 58 / 682 / 0 |
| 24 | 26 | `member: local function` | 58 / 104 / 0 | 58 / 104 / 0 |
| 25 | 27 | `assignment: target IndexExpression` | 57 / 1347 / 1 | 57 / 1347 / 1 |
| 26 | 28 | `expression: LambdaExpression` | 57 / 1263 / 0 | 57 / 1263 / 0 |
| 27 | 29 | `type: constructed generic with an open argument` | 57 / 148 / 0 | 57 / 148 / 0 |
| 28 | 30 | `type: enum` | 56 / 891 / 8 | 56 / 891 / 8 |
| 29 | 31 | `type: unknown` | 53 / 938 / 1 | 53 / 938 / 1 |
| 30 | 32 | `expression: ArrayCreationExpression` | 53 / 1266 / 0 | 53 / 1266 / 0 |
| 31 | 33 | `call: member of an abstract` | 53 / 1102 / 8 | 53 / 1102 / 8 |
| 32 | 34 | `member: generic method that stays shared` | 53 / 96 / 1 | 53 / 96 / 1 |
| 33 | 35 | `conversion: primitive to refined` | 52 / 1137 / 7 | 52 / 1137 / 7 |
| 34 | 37 | `call: task or await` | 49 / 867 / 0 | 49 / 867 / 0 |
| 35 | 38 | `call: extension member` | 44 / 541 / 0 | 44 / 541 / 0 |
| 36 | 39 | `conversion: refined to primitive` | 44 / 177 / 0 | 44 / 177 / 0 |
| 37 | 40 | `construction: closing, spread or context machinery` | 43 / 557 / 0 | 43 / 557 / 0 |
| 38 | 42 | `call: spread, variadic or defaulted arguments` | 42 / 491 / 1 | 42 / 491 / 1 |
| 39 | 44 | `expression: TypeReferenceExpression` | 41 / 68 / 0 | 41 / 68 / 0 |
| 40 | 45 | `type: unit value` | 40 / 372 / 15 | 40 / 372 / 15 |
| 41 | 46 | `member: async` | 40 / 175 / 0 | 40 / 175 / 0 |
| 42 | 47 | `local: receiver or context binding` | 38 / 44 / 0 | 38 / 44 / 0 |
| 43 | 49 | `statement: ForEachStatement` | 37 / 742 / 9 | 37 / 742 / 9 |
| 44 | 50 | `access: field outside the supported places` | 36 / 820 / 0 | 36 / 820 / 0 |
| 45 | 51 | `member: context clause` | 36 / 40 / 2 | 36 / 40 / 2 |
| 46 | 52 | `backend: body absorbed into another type` | 35 / 46 / 5 | 35 / 46 / 5 |
| 47 |  | `swap: locations IndexExpression and IndexExpression` | — | 35 / 231 / 0 |
| 48 |  | `replace: location IndexExpression` | — | 35 / 136 / 0 |
| 49 | 53 | `member: extension block member` | 34 / 48 / 0 | 34 / 48 / 0 |
| 50 | 54 | `parameter: variadic` | 33 / 53 / 0 | 33 / 53 / 0 |
| 51 | 55 | `access: enum member` | 31 / 777 / 0 | 31 / 777 / 0 |
| 52 | 56 | `construction: initializer block` | 28 / 590 / 5 | 28 / 590 / 5 |
| 53 | 57 | `call: argument by reference` | 27 / 617 / 6 | 27 / 617 / 8 |
| 54 | 71 | `conversion: class to optional` | 20 / 428 / 0 | 26 / 448 / 0 |
| 55 | 58 | `expression: FunctionReferenceExpression` | 26 / 573 / 0 | 26 / 573 / 0 |
| 56 | 59 | `parameter: by reference` | 26 / 53 / 6 | 26 / 53 / 12 |
| 57 | 60 | `expression: TupleLiteralExpression` | 26 / 752 / 0 | 26 / 752 / 0 |
| 58 | 61 | `construction: of a type parameter, whose constructor was chosen for the constraint and not for the closed type` | 25 / 29 / 7 | 25 / 29 / 7 |
| 59 | 63 | `expression: CastExpression` | 24 / 946 / 3 | 24 / 946 / 3 |
| 60 | 64 | `expression: CoalesceExpression` | 24 / 544 / 1 | 24 / 544 / 1 |
| 61 | 65 | `pattern: type test from optional to primitive` | 24 / 143 / 0 | 24 / 143 / 0 |
| 62 | 66 | `statement: WithBlockStatement` | 24 / 534 / 10 | 24 / 534 / 13 |
| 63 | 67 | `pattern: type test from optional to class` | 23 / 290 / 0 | 23 / 290 / 0 |
| 64 | 68 | `member: declared on an abstract` | 23 / 31 / 4 | 23 / 31 / 4 |
| 65 | 69 | `type: constructed generic closed with unknown` | 21 / 122 / 6 | 21 / 122 / 6 |
| 66 | 70 | `printer: write to a static field` | 21 / 40 / 21 | 21 / 40 / 21 |
| 67 | 72 | `type: a type parameter closed with the unit type, which is a value there and nothing elsewhere` | 20 / 27 / 4 | 20 / 27 / 4 |
| 68 | 73 | `conversion: primitive to union` | 19 / 466 / 2 | 19 / 466 / 2 |
| 69 | 83 | `conversion: primitive to optional` | 15 / 296 / 1 | 19 / 320 / 1 |
| 70 | 74 | `call: returns a reference or a loan` | 19 / 188 / 0 | 19 / 188 / 3 |
| 71 | 75 | `backend: the emitter closes a type parameter differently from the copy's own type arguments` | 19 / 27 / 0 | 19 / 27 / 0 |
| 72 | 76 | `type: type parameter` | 18 / 39 / 0 | 18 / 39 / 0 |
| 73 | 77 | `backend: member of a derived struct` | 17 / 17 / 11 | 17 / 17 / 11 |
| 74 | 78 | `expression: DefaultExpression` | 17 / 247 / 4 | 17 / 247 / 4 |
| 75 | 79 | `conversion: constructed generic to unknown` | 17 / 446 / 0 | 17 / 446 / 0 |
| 76 | 80 | `operator: declared operator` | 16 / 288 / 6 | 16 / 288 / 6 |
| 77 | 81 | `pattern: type test from unknown to constructed generic` | 16 / 208 / 0 | 16 / 208 / 0 |
| 78 | 82 | `expression: ResultPropagationExpression` | 16 / 66 / 1 | 16 / 66 / 1 |
| 79 | 84 | `expression: StackallocExpression` | 15 / 305 / 0 | 15 / 305 / 0 |
| 80 | 85 | `conversion: primitive to primitive` | 14 / 657 / 5 | 14 / 657 / 5 |
| 81 | 86 | `access: property with accessor bodies or on an abstract` | 14 / 403 / 1 | 14 / 403 / 1 |
| 82 | 87 | `call: conditional access` | 14 / 253 / 0 | 14 / 253 / 0 |
| 83 | 88 | `assignment: target MemberAccessExpression` | 13 / 430 / 3 | 13 / 430 / 3 |
| 84 | 89 | `conversion: UnknownValueType to primitive` | 13 / 17 / 0 | 13 / 17 / 0 |
| 85 | 90 | `type: UnknownValueType` | 13 / 17 / 0 | 13 / 17 / 0 |
| 86 | 91 | `conversion: constructed generic to union` | 11 / 250 / 0 | 11 / 250 / 0 |
| 87 | 92 | `call: member of a constraint through a type parameter, not resolved for the closed type` | 11 / 13 / 5 | 11 / 13 / 5 |
| 88 | 93 | `call: instance member without a receiver` | 11 / 125 / 0 | 11 / 125 / 0 |
| 89 | 95 | `statement: LocalFunctionStatement` | 10 / 147 / 0 | 10 / 147 / 0 |
| 90 | 98 | `access: dependent captures` | 9 / 126 / 0 | 10 / 153 / 0 |
| 91 | 96 | `assignment: coalescing` | 9 / 227 / 0 | 9 / 227 / 0 |
| 92 | 97 | `backend: body printed inside the copy of another type` | 9 / 10 / 0 | 9 / 10 / 0 |
| 93 | 107 | `conversion: constructed generic to optional` | 7 / 191 / 0 | 9 / 203 / 0 |
| 94 | 99 | `pattern: type test from optional to constructed generic` | 9 / 217 / 0 | 9 / 217 / 0 |
| 95 | 100 | `conversion: struct to union` | 8 / 44 / 0 | 8 / 44 / 0 |
| 96 | 101 | `pattern: comparison of enum with enum` | 8 / 370 / 0 | 8 / 370 / 0 |
| 97 | 112 | `conversion: union to union` | 6 / 45 / 0 | 7 / 47 / 0 |
| 98 | 102 | `expression: TypeLiteralExpression` | 7 / 58 / 3 | 7 / 58 / 3 |
| 99 | 103 | `pattern: tuple over a tuple value` | 7 / 141 / 0 | 7 / 141 / 0 |
| 100 | 104 | `statement: TupleDeconstructionStatement` | 7 / 228 / 1 | 7 / 228 / 1 |
| 101 | 105 | `call: generic method` | 7 / 135 / 0 | 7 / 135 / 0 |
| 102 | 108 | `pattern: type test from optional to closed class` | 7 / 179 / 0 | 7 / 179 / 0 |
| 103 | 133 | `conversion: closed class to optional` | 5 / 175 / 0 | 7 / 179 / 0 |
| 104 | 109 | `pattern: type test from constructed generic to constructed generic` | 7 / 77 / 0 | 7 / 77 / 0 |
| 105 | 110 | `conversion: closed class to constructed generic` | 6 / 108 / 0 | 6 / 108 / 0 |
| 106 | 111 | `conversion: class to union` | 6 / 37 / 0 | 6 / 37 / 0 |
| 107 | 113 | `conversion: closed class to closed abstract` | 6 / 247 / 0 | 6 / 247 / 0 |
| 108 | 114 | `local: narrowed read` | 6 / 140 / 0 | 6 / 140 / 0 |
| 109 | 115 | `expression: AsExpression` | 6 / 144 / 0 | 6 / 144 / 0 |
| 110 | 117 | `member: returns a reference` | 6 / 10 / 0 | 6 / 10 / 0 |
| 111 | 116 | `return: by reference` | 6 / 10 / 0 | 6 / 10 / 0 |
| 112 | 118 | `assignment: target SpreadExpression` | 6 / 6 / 0 | 6 / 6 / 0 |
| 113 | 119 | `expression: AsyncExpression` | 6 / 63 / 0 | 6 / 63 / 0 |
| 114 | 120 | `expression: CloneExpression` | 6 / 20 / 1 | 6 / 20 / 4 |
| 115 | 121 | `call: generic method with an open type argument` | 6 / 65 / 0 | 6 / 65 / 0 |
| 116 | 122 | `conversion: class to constructed generic` | 6 / 62 / 0 | 6 / 62 / 0 |
| 117 | 123 | `declaration: dependent captures` | 6 / 104 / 0 | 6 / 104 / 0 |
| 118 | 124 | `compound assignment: BitwiseAnd over enum` | 6 / 103 / 0 | 6 / 103 / 0 |
| 119 | 125 | `pattern: type test from constructed generic to closed class` | 5 / 87 / 0 | 5 / 87 / 0 |
| 120 | 126 | `pattern: type test from unknown to primitive` | 5 / 228 / 0 | 5 / 228 / 0 |
| 121 | 127 | `pattern: ListPattern` | 5 / 215 / 0 | 5 / 215 / 0 |
| 122 | 128 | `local: reference local` | 5 / 79 / 2 | 5 / 79 / 2 |
| 123 | 129 | `expression: PropertyReferenceExpression` | 5 / 6 / 2 | 5 / 6 / 2 |
| 124 | 130 | `conversion: constructed generic to class` | 5 / 83 / 0 | 5 / 83 / 0 |
| 125 | 131 | `conversion: function to constructed generic` | 5 / 92 / 0 | 5 / 92 / 0 |
| 126 | 132 | `conversion: class to closed abstract` | 5 / 140 / 0 | 5 / 140 / 0 |
| 127 | 134 | `conversion: primitive to class` | 5 / 74 / 0 | 5 / 74 / 0 |
| 128 | 135 | `access: static member of a generic type no closing is known for` | 5 / 8 / 0 | 5 / 8 / 0 |
| 129 | 136 | `operator: bitwise` | 5 / 49 / 1 | 5 / 49 / 1 |
| 130 | 137 | `expression: ResultIdentityExpression` | 4 / 6 / 3 | 4 / 6 / 3 |
| 131 | 138 | `expression: ImplicitConversionExpression` | 4 / 266 / 0 | 4 / 266 / 0 |
| 132 | 139 | `pattern: type test from unknown to class` | 4 / 247 / 0 | 4 / 247 / 0 |
| 133 | 141 | `conversion: enum to class` | 4 / 205 / 0 | 4 / 205 / 0 |
| 134 | 140 | `conversion: enum to primitive` | 4 / 239 / 0 | 4 / 239 / 0 |
| 135 | 142 | `pattern: member outside the supported places` | 4 / 152 / 0 | 4 / 152 / 0 |
| 136 | 143 | `expression: FieldReferenceExpression` | 4 / 8 / 0 | 4 / 8 / 0 |
| 137 | 144 | `conversion: closed class to closed class` | 4 / 189 / 0 | 4 / 189 / 0 |
| 138 | 145 | `pattern: type test from optional to struct` | 4 / 188 / 0 | 4 / 188 / 0 |
| 139 | 146 | `compound assignment: BitwiseOr over enum` | 4 / 76 / 0 | 4 / 76 / 0 |
| 140 | 147 | `conversion: tuple to tuple` | 3 / 135 / 0 | 3 / 135 / 0 |
| 141 | 149 | `conversion: tuple to unknown` | 3 / 67 / 0 | 3 / 67 / 0 |
| 142 | 148 | `pattern: type test from unknown to tuple` | 3 / 48 / 0 | 3 / 48 / 0 |
| 143 | 150 | `conversion: struct to struct` | 3 / 194 / 1 | 3 / 194 / 1 |
| 144 | 151 | `conversion: refined to refined` | 3 / 156 / 0 | 3 / 156 / 0 |
| 145 | 152 | `pattern: RegexPattern` | 3 / 134 / 0 | 3 / 134 / 0 |
| 146 | 153 | `call: context clause` | 3 / 3 / 0 | 3 / 3 / 0 |
| 147 | 154 | `access: conditional` | 3 / 53 / 0 | 3 / 53 / 0 |
| 148 | 155 | `conversion: closed struct to closed struct` | 3 / 149 / 0 | 3 / 149 / 0 |
| 149 | 156 | `conversion: class to closed class` | 3 / 253 / 0 | 3 / 253 / 0 |
| 150 | 157 | `type: LiftedType` | 3 / 10 / 0 | 3 / 10 / 0 |
| 151 | 158 | `call: static member of a generic type no closing is known for` | 3 / 32 / 0 | 3 / 32 / 0 |
| 152 | 159 | `call: instance member named through a type` | 3 / 3 / 0 | 3 / 3 / 0 |
| 153 | 160 | `member: static constructor` | 3 / 4 / 0 | 3 / 4 / 0 |
| 154 | 161 | `expression: ExtensionPropertyAccessExpression` | 3 / 51 / 0 | 3 / 51 / 0 |
| 155 | 162 | `conversion: tuple to union` | 3 / 38 / 0 | 3 / 38 / 0 |
| 156 | 163 | `conversion: enum to optional` | 3 / 35 / 0 | 3 / 35 / 0 |
| 157 | 164 | `conversion: struct to optional` | 2 / 30 / 0 | 2 / 30 / 0 |
| 158 | 165 | `printer: intrinsic call the backend respells` | 2 / 4 / 2 | 2 / 4 / 2 |
| 159 | 166 | `printer: field of a packed or derived struct` | 2 / 2 / 2 | 2 / 2 / 2 |
| 160 | 167 | `conversion: enum to struct` | 2 / 186 / 0 | 2 / 186 / 0 |
| 161 | 168 | `pattern: type test from unknown to closed class` | 2 / 249 / 0 | 2 / 249 / 0 |
| 162 | 169 | `expression: RegexLiteralExpression` | 2 / 165 / 0 | 2 / 165 / 0 |
| 163 | 170 | `backend: construction-tracking member` | 2 / 2 / 0 | 2 / 2 / 0 |
| 164 |  | `release: requires awaiting` | — | 2 / 5 / 2 |
| 165 | 171 | `expression: AsyncBlockExpression` | 2 / 37 / 0 | 2 / 37 / 0 |
| 166 | 172 | `conversion: class to class` | 2 / 169 / 0 | 2 / 169 / 0 |
| 167 | 173 | `pattern: type test from LiftedType to constructed generic` | 2 / 9 / 0 | 2 / 9 / 0 |
| 168 | 174 | `conversion: optional to unknown` | 2 / 46 / 0 | 2 / 46 / 0 |
| 169 | 203 | `pattern: binding of an owned value` | 1 / 42 / 0 | 2 / 46 / 0 |
| 170 | 234 | `type: ownership-qualified` | 1 / 2 / 0 | 2 / 6 / 0 |
| 171 | 175 | `type: nested in a generic` | 2 / 2 / 0 | 2 / 2 / 0 |
| 172 | 176 | `backend: carried or respelled receiver` | 2 / 2 / 1 | 2 / 2 / 1 |
| 173 | 177 | `conversion: function to union` | 2 / 17 / 0 | 2 / 17 / 0 |
| 174 | 178 | `operator: unary BitwiseNot` | 2 / 84 / 0 | 2 / 84 / 0 |
| 175 | 179 | `type: constructed generic` | 2 / 10 / 0 | 2 / 10 / 0 |
| 176 | 180 | `conversion: optional to union` | 1 / 2 / 0 | 1 / 2 / 0 |
| 177 | 181 | `conversion: closed class to union` | 1 / 2 / 0 | 1 / 2 / 0 |
| 178 | 182 | `printer: extension carrier or derived struct call` | 1 / 13 / 1 | 1 / 13 / 1 |
| 179 | 183 | `expression: RangeExpression` | 1 / 25 / 0 | 1 / 25 / 0 |
| 180 | 184 | `pattern: type test from optional to enum` | 1 / 116 / 0 | 1 / 116 / 0 |
| 181 | 185 | `pattern: type test from tuple to tuple` | 1 / 5 / 0 | 1 / 5 / 0 |
| 182 | 186 | `printer: property the backend makes async or respells` | 1 / 1 / 1 | 1 / 1 / 1 |
| 183 | 189 | `expression: AnonymousObjectExpression` | 1 / 34 / 0 | 1 / 34 / 0 |
| 184 | 188 | `conversion: AnonymousType to unknown` | 1 / 34 / 0 | 1 / 34 / 0 |
| 185 | 187 | `type: AnonymousType` | 1 / 34 / 0 | 1 / 34 / 0 |
| 186 | 191 | `conversion: function to class` | 1 / 27 / 0 | 1 / 27 / 0 |
| 187 | 190 | `conversion: constructed generic to function` | 1 / 27 / 0 | 1 / 27 / 0 |
| 188 | 193 | `conversion: closed abstract to closed abstract` | 1 / 30 / 0 | 1 / 30 / 0 |
| 189 | 192 | `conversion: abstract to closed abstract` | 1 / 30 / 0 | 1 / 30 / 0 |
| 190 | 198 | `conversion: struct to primitive` | 1 / 141 / 0 | 1 / 141 / 0 |
| 191 | 196 | `conversion: optional to optional` | 1 / 141 / 0 | 1 / 141 / 0 |
| 192 | 197 | `conversion: struct to unknown` | 1 / 141 / 0 | 1 / 141 / 0 |
| 193 | 194 | `conversion: struct to closed struct` | 1 / 141 / 0 | 1 / 141 / 0 |
| 194 | 195 | `pattern: type test from unknown to struct` | 1 / 141 / 0 | 1 / 141 / 0 |
| 195 | 199 | `conversion: function to function` | 1 / 14 / 0 | 1 / 14 / 0 |
| 196 | 200 | `conversion: LiftedType to primitive` | 1 / 1 / 0 | 1 / 1 / 0 |
| 197 | 201 | `conversion: unknown to constructed generic` | 1 / 3 / 0 | 1 / 3 / 0 |
| 198 | 202 | `conversion: tuple to class` | 1 / 28 / 0 | 1 / 28 / 0 |
| 199 | 205 | `compound assignment: Modulo over primitive` | 1 / 77 / 0 | 1 / 77 / 0 |
| 200 | 204 | `compound assignment: Divide over primitive` | 1 / 77 / 0 | 1 / 77 / 0 |
| 201 |  | `conversion: class to ownership-qualified` | — | 1 / 4 / 0 |
| 202 |  | `conversion: function to optional` | — | 1 / 2 / 0 |
| 203 | 208 | `conversion: closed struct to constructed generic` | 1 / 12 / 0 | 1 / 12 / 0 |
| 204 | 207 | `pattern: type test from unknown to abstract` | 1 / 12 / 0 | 1 / 12 / 0 |
| 205 |  | `replace: location MemberAccessExpression` | — | 1 / 11 / 0 |
| 206 | 209 | `conversion: struct to refined` | 1 / 8 / 0 | 1 / 8 / 0 |
| 207 | 210 | `conversion: primitive to type parameter` | 1 / 7 / 0 | 1 / 7 / 0 |
| 208 | 211 | `assignment: target PropertyReferenceExpression` | 1 / 2 / 0 | 1 / 2 / 0 |
| 209 | 213 | `conversion: constructed generic to abstract` | 1 / 12 / 0 | 1 / 12 / 0 |
| 210 | 212 | `conversion: struct to constructed generic` | 1 / 12 / 0 | 1 / 12 / 0 |
| 211 | 214 | `pattern: type test from unknown to type parameter` | 1 / 1 / 0 | 1 / 1 / 0 |
| 212 | 215 | `pattern: type test from class to type parameter` | 1 / 1 / 0 | 1 / 1 / 0 |
| 213 | 216 | `conversion: constructed generic to closed abstract` | 1 / 30 / 0 | 1 / 30 / 0 |
| 214 | 217 | `compound assignment: Add over primitive` | 1 / 2 / 0 | 1 / 2 / 0 |
| 215 | 218 | `conversion: closed struct to union` | 1 / 3 / 0 | 1 / 3 / 0 |
| 216 | 219 | `conversion: closed abstract to union` | 1 / 17 / 0 | 1 / 17 / 0 |
| 217 | 220 | `pattern: type test from optional to closed abstract` | 1 / 3 / 0 | 1 / 3 / 0 |
| 218 | 221 | `conversion: enum to union` | 1 / 18 / 0 | 1 / 18 / 0 |
| 219 | 222 | `pattern: type test from unknown to enum` | 1 / 13 / 0 | 1 / 13 / 0 |
| 220 | 223 | `compound assignment: LeftShift over primitive` | 1 / 43 / 0 | 1 / 43 / 0 |
| 221 | 226 | `compound assignment: RightShift over primitive` | 1 / 43 / 0 | 1 / 43 / 0 |
| 222 | 224 | `compound assignment: BitwiseOr over primitive` | 1 / 43 / 0 | 1 / 43 / 0 |
| 223 | 227 | `compound assignment: BitwiseAnd over primitive` | 1 / 43 / 0 | 1 / 43 / 0 |
| 224 | 225 | `compound assignment: ExclusiveOr over primitive` | 1 / 43 / 0 | 1 / 43 / 0 |
| 225 | 228 | `pattern: comparison of optional with enum` | 1 / 13 / 0 | 1 / 13 / 0 |
| 226 | 229 | `conversion: optional to class` | 1 / 4 / 0 | 1 / 4 / 0 |
| 227 | 230 | `pattern: comparison of class with enum` | 1 / 7 / 0 | 1 / 7 / 0 |
| 228 | 232 | `conversion: enum to enum` | 1 / 41 / 0 | 1 / 41 / 0 |
| 229 | 231 | `compound assignment: ExclusiveOr over enum` | 1 / 41 / 0 | 1 / 41 / 0 |
| 230 | 233 | `pattern: comparison of refined with primitive` | 1 / 155 / 0 | 1 / 155 / 0 |
| 231 | 236 | `pattern: type test from class to constructed generic` | 1 / 14 / 0 | 1 / 14 / 0 |
|  | 17 | `type: linear or relevant value` | 86 / 502 / 15 | — |
|  | 18 | `release: an owned value that is neither a local, an initializer nor a result` | 80 / 769 / 14 | — |
|  | 21 | `type: relevant value` | 64 / 349 / 27 | — |
|  | 36 | `expression: ReplaceExpression` | 50 / 247 / 1 | — |
|  | 43 | `type: owned value` | 41 / 128 / 8 | — |
|  | 48 | `expression: SwapExpression` | 38 / 282 / 0 | — |
|  | 62 | `release: guarded, the local gives its value away on some paths only` | 25 / 339 / 5 | — |
|  | 94 | `release: a value nobody keeps` | 10 / 45 / 0 | — |
|  | 106 | `backend: storage released by the member` | 7 / 9 / 7 | — |
|  | 206 | `pattern: type test from class to class` | 1 / 4 / 0 | — |
|  | 235 | `printer: argument passed by location or with a borrow marker` | 1 / 6 / 1 | — |
