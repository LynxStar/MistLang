# First staged program

**MIST-4579.** On `spike/staged-emitter`, both pipelines printed the same
459 bytes for `HelloMist`. The staged path wrote 254 lines of C# across
three files. The standard path wrote 2,223 across sixteen. The program runs
through all nine [stages](STAGES.md). This measurement covers one program.

## Where the code comes from

The destination started at `4cccd11ff`. I copied the 15 compiler files and
the release tests from `origin/spike/backend-stage` at `2df3916b5`. I omitted
the prototype gate and printer, removed the milestone switches, deferred
parameter checks and refusal summaries, and kept the closed-type walk,
operand ordering, patterns and lifetime steps. The walk now supplies the
references that drive reachability. The new lowering handles array creation,
element places, array iteration and constructor delegation.

The CLI shares the frontend and analysis gate. `CSharpOutput` owns the common
compile and deploy call after source generation. The project file writer
serves both paths. The ambient provider needs `ClrConstruction`, `ClrSpelling`
and `NativeEnum`, so these helpers and the type-unwrapping logic they use now
live outside the two old folders. The standard path keeps its emission policy.

| Stage | Lines present | Unchanged from prototype | New or rewritten |
| --- | ---: | ---: | ---: |
| 1. Analysis hand-off | 68 | 0 | 68 |
| 2. Closed declarations | 178 | 0 | 178 |
| 3. Body steps | 3,095 | 2,794 | 301 |
| 4. Wait propagation | 50 | 0 | 50 |
| 5. Representation | 69 | 0 | 69 |
| 6. Wait safety | 18 | 0 | 18 |
| 7. Tree, builder and walk | 300 | 0 | 300 |
| 8. Tree cleanup | 93 | 0 | 93 |
| 9. Names and printing | 269 | 0 | 269 |
| **Nine stages** | **4,140** | **2,794** | **1,346** |

Counts include blanks and the final line without a newline. For each copied
file I subtracted the additions reported by `git diff --no-index --numstat`
against the prototype from its final length. The original 15 files have
3,481 physical lines. The unchanged count is textual reuse. An edited line
can still embody a prototype decision. Outside the table, the selector,
driver, shared code and diagnostics account for 154 additions and 50 deletions
under `Source` with rename detection. The four new test files have 603 lines,
291 unchanged from the prototype.

## What reached emission

A temporary inspection of `ClosedProgram` after stage 4 listed these identities.
The inspection was removed before delivery.

| What was counted | Observed |
| --- | --- |
| Project declarations | `Program`, `Point`, `Color`. Five fields, three constructors and eight ordinary methods, including unused getters. |
| Direct Standard types | Seven. `Int32`, `Void`, `String`, `Boolean`, `Double`, `Char`, `Console`. |
| Synthetic array types | Three uses of one additional Standard definition, `Array<,>`. The shapes were string with unknown length and int with unknown length or length 5. |
| Standard call targets | One distinct member, `Console.WriteLine(String)`. Built-in operators and array operations are steps. |
| Standard declarations emitted | Zero types, zero members, zero copies of `Result`. No support files. |
| Generated C# | `Color` 27 lines, `Point` 35, `Program` 192. Total 254, down 1,969 lines (88.6%). |

The frontend still loads Standard. A mention of `Void` as the result of a
method requires no traversal of its properties. An implicit clone conformance
is recorded separately by the model and is outside the declared roots.
Neither observation requires a special case for a project or sample name.

## Did a stopping result occur?

1. **Expression position, side channel or target constraint in lowering — no.**
   An indexed store can lose both its array and index when the incoming value
   writes both. The Tier 1 test `StorePreservesBothPartsOfTheElementWhenTheValueOverwritesBoth`
   verifies two captures before the writes. The place carries both operands.
   The constructor chain is a step and only stage 8 knows where C# can host it.
   The compiler folder contains no backend references or C# wording.
2. **Printer decides order or a release resists a step — no for the cases
   examined.** The loop test, early break and short-circuit arms are explicit
   before tree building. `ReleaseTests` supplies lifetime plans by hand and
   observes guarded releases, nested exits and installation after a throwing
   release. `HelloMist` owes no such release. There is no end-to-end evidence
   for cleanup or for a release that suspends.
3. **Most of Standard comes along — no.** Only the supplied call above is
   needed. The three files are all user declarations. The old 2,223-line
   output was remeasured in the same checkout.

## Before another sample

* **Closed program.** Give types and members structural keys that include
  enclosing and method arguments. Queue closed uses, substitute field and
  method signatures before lowering and use the same keys in the call graph.
  An open definition alone cannot identify two copies.
* **Steps.** Keep places and explicit temporaries. Complete the present,
  absent, test and unwrap operations and express coalescing with a branch
  that runs its right side only on absence. Give each release a resolved
  action, result ownership and suspension behavior. Add a verifier for
  definition before use and exactly-once release on each exit.
* **Tree.** Add constructed type references, typed absence, presence tests
  and extraction, then cleanup regions and waits. Keep support dependencies
  visible as nodes. Expand folding only with evidence that reads, exceptions
  and effects stay ordered. The current pass deliberately leaves many locals.

### Reading the next two programs

I read both `Program.mist` files without compiling or running either sample.

**GenericOptionals** uses `ValueHolder<int>` and `RefHolder<string>`. Both
need closed fields, methods, constructors and pattern bindings. Fresh fields
start absent. The integer field must distinguish zero from absence, while the
reference field can carry absence as null. The program passes present values
and `void`, reads through a field and a getter, interpolates an optional and
uses `??`. Representation, conversions and pattern tests must agree across
each of those uses.

**AsyncDropChaining** needs lambdas and calls through function values,
implicit waits for results, and explicit `async` capturing work for scope
exit. The wait graph must include closure calls and cleanup edges through
otherwise synchronous methods, including `Main`. Representation must carry
task results and stage 6 must check live values across suspension. Cleanup
must follow an uncaptured `Drop` result from box to handle, stop at a string,
transfer responsibility when the result is captured, and repeat a
`Countdown` release until absence. The last case runs twelve times and
cannot use a fixed expansion depth.

## Verification

Code revision `279ede9c7`, macOS arm64, SDK `10.0.113`. Builds, tests and
program runs used `taskpolicy -a`. The explicit full sample and the ledger
used `DOTNET_USE_POLLING_FILE_WATCHER=1`. The SDK selection was local to the
verification worktree.

* Before the change, `--pipeline staged` returned `MIST0427`. On this revision
  `mist run samples/HelloMist --pipeline staged --quiet` and its explicit
  `standard` counterpart both exited 0. `cmp` matched all 31 lines, from
  `Point(3, 4)` to `Done!`. Both files had SHA-256
  `a9696ae44617171967672c7f77d99b7b5d08dbbfaae46bc1400037e5e479bcb7`.
* A fresh CLI process per pipeline with `DOTNET_JitDisasmSummary=1` showed
  all nine stage entry points and the shared compilation call on the staged
  path. Of 37,583 staged JIT lines, zero mentioned either old namespace.
  The standard control had 5,211 matching lines, including
  `CSharpEmitterV2.Transpile`. This is corroboration for this run. The branch
  in the driver and the absence of old dependencies are the structural check.
* Searching both new folders found no imports of either old namespace and no
  `[ThreadStatic]`. The only static fields there are two immutable sets of
  primitive names. No reference to `Mist.Backends` occurs in compiler lowering.
* A scratch project with `public int Value = 3;` exited 1 with one
  `MIST0736` naming `field initializer Value`, empty stdout and no emitted
  source or assembly.
* `mist run samples/AllFeaturesV2 --pipeline standard --quiet` matched
  `samples/__baselines__/AllFeaturesV2.out` byte for byte, 3,863 lines,
  112,314 bytes, empty stderr. The existing Tier 6 test also passed on the
  default selector.
* `dotnet build Mist.slnx` reported zero warnings and zero errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0 with no output.
  `LEDGER_NO_BUILD=1 tools/test-ledger/run.sh Mist.slnx` ran the built
  solution with `dotnet test`. All 39,336 cases passed in the four assemblies.
  The run is `TestResults/ledger/20261226-132821-3-mibdeU/`.
* The full TRX includes 33 Tier 1 cases in the four new files. Eleven cover
  body steps, fifteen cover lifetime decisions, three cover the hand-off,
  closure and wait propagation, and four cover the tree pass. Inputs are
  built directly. No new test compiles a program.
* The second selector changed `CliPipelineArgumentTests.StandardIsNamed`
  (now `RecognizedPipelineIsNormalized`) and
  `ARetiredPipelineName_IsRefused`. `TextFreezeTests` uses the regenerated
  `TextFreezeTable` rows for the selector and the new diagnostic.
  Six existing backend test files only changed imports for shared helpers.

## MIST-4581 — Closed generics and optionals

At `9f0e7e152`, the staged run stopped at `MIST0736` on the generic
`ValueHolder<>` declaration. With code revision `da1646a0e`, both pipelines
print the same 11 lines (209 bytes) for `GenericOptionals`. The integer holder
starts absent, holds 7, becomes absent again, then gives 3 through both the
field and `Get()`. Coalescing gives 3 and 99. Interpolating absence prints
`Void`. The string holder goes from absent to `hi` to absent.

### Size and reach

The table counts physical lines including blanks and an unterminated final
line. Additions and deletions come from `git diff --numstat 9f0e7e152` for
the two stage directories. Copied lines count as additions. Stage 2 includes
`MethodKey` and `MemberBody`, stage 3 includes the step vocabulary, and
stage 5 includes `OptionalStorage`. Tests and this report are separate.

| Stage | Lines now | Added | Deleted |
| --- | ---: | ---: | ---: |
| 1. Analysis hand-off | 68 | 0 | 0 |
| 2. Closed declarations | 312 | 185 | 51 |
| 3. Body steps | 3,530 | 574 | 139 |
| 4. Wait propagation | 49 | 6 | 7 |
| 5. Representation | 171 | 114 | 12 |
| 6. Wait safety | 18 | 1 | 1 |
| 7. Tree, builder and walk | 322 | 36 | 14 |
| 8. Tree cleanup | 98 | 6 | 1 |
| 9. Names and printing | 284 | 17 | 2 |
| **Total** | **4,852** | **939** | **227** |

For `GenericOptionals` the staged path wrote **160 lines** of C# across
three files, against **2,232 lines** across fifteen for standard. The files
were `Program` (101), `ValueHolder__1` (33) and `RefHolder__2` (26).
The closed queue contained nine project members including two constructors,
plus one supplied method, `Standard.Console.WriteLine(String)`. A temporary
trace of the queue's sets at exhaustion, removed before committing, also
showed five direct Standard types (`Void`, `String`, `Int32`, `Console`,
`Boolean`), one `Array<String, unknown>` and the two optional unions.
No Standard declarations or support files were emitted. The frontend still
analyzes Standard.

### Why the contracts changed

* **Stages 2 and 4.** A declaration alone conflates different receivers and
  method arguments. `MethodKey` compares the declaring member by identity
  and the closed owner and arguments structurally, including enclosing
  constructions. The same key deduplicates body requests, indexes signatures
  and carries waits back to callers. Fields and method signatures close
  before lowering. Only concrete uses request generic copies.
* **Stages 2 and 3.** A getter and an initializer can contain calls and
  branches. Giving each an ordinary body lets the queue see those edges.
  A field initializer uses a private static helper. A standalone getter
  keeps the property as its identity. The sample actually has implicit
  field defaults and an ordinary `Get()` method, so a separate scratch
  probe exercised both explicit declaration forms.
* **Stage 3.** I copied the optional and union steps, pattern and place
  changes and Tier 1 fixtures from `origin/spike/backend-stage` at
  `33b5e7b32`, adapting the dispatch and refusal paths to this branch.
  The prototype gate and printer stayed behind. A branch keeps fallback
  effects on the absent path. Interpolation needs the same control flow
  because an absent value has its own text. A discarded, proven unwrap
  has no effect. Its guard and any stores remain explicit.
* **Stages 5 and 6.** A zero integer must survive an optional round trip.
  The closed payload determines storage and its operations once. Stage 6
  reads the waiting key's declaration to name a refusal. Its policy of
  refusing waits is unchanged.
* **Stages 7 to 9.** The tree carries constructed types, typed defaults,
  null tests, getter blocks and initializer calls. Stage 8 joins adjacent
  guards on the same temporary when the first has no else. This lets C#
  see the pattern binding assigned before its use. The printer spells the
  resulting tree in order. Stage 1's existing substitution input sufficed.

### Four stopping results

1. **Position, side channel or target constraint in lowering — none observed.**
   Call targets carry closed keys. The `??` test places the fallback call
   inside the absent arm. A scratch program printed `zero=0`, then
   `fallback` once, then `absent=5`. Its two `Box` copies had three
   `Echo` copies across four calls, printing `calls=2 s 3 4`. The compiler
   folder contains no backend references or C# wording.
2. **Printer orders work or release cannot be a step — none observed.**
   The branches, payload reads, text conversion and stores precede
   printing. The sample owes no release. Existing lifetime step tests
   cover releases, with no end-to-end claim for suspending cleanup.
3. **Reach pulls in most of Standard — no.** The trace above found only one
   supplied call target and no Standard bodies.
4. **Storage must be decided again — no.** Fields, parameters, results,
   locals and temporaries share the selected type. Stage 5 supplies the
   presence and payload operations for `Nullable<int>` and the bare string
   reference. The tree builder uses those answers for patterns,
   coalescing and interpolation.

### Limits and AsyncDropChaining

The lowering can express wider unions and a writable optional payload.
The staged backend still refuses wider union storage and `PayloadPlace`.
The getter subset excludes setters and backing storage. Initializers
requiring an instance receiver, nested declarations, inherited dispatch
and supplied generic methods remain outside this slice.

I read `samples/AsyncDropChaining/Program.mist` without running it through
the staged pipeline. It needs lambdas, function values, automatic waits
for lambda results, and explicit `async` that keeps a task for scope exit.
Wait propagation must include those calls and cleanup edges through
`RunDemo` and `Main`. Task storage, liveness across waits and cleanup
regions still need implementation. An uncaptured release result can
continue from box to handle and end at a string. A captured handle
transfers responsibility. An owned `Countdown?` result requires repeating
the release until absence, twelve calls here, with no fixed expansion depth.

### Verification for MIST-4581

The final checks used SDK `10.0.113` on macOS arm64 with `taskpolicy -a`
and `DOTNET_USE_POLLING_FILE_WATCHER=1`. The SDK pin was local to this
worktree. The two explicit pipeline runs used `mist run` with `--quiet`.

* Both pipelines exited 0 with empty stderr for `GenericOptionals` and
  `HelloMist`. Each pair matched byte for byte. `HelloMist` still prints
  31 lines (459 bytes) with 254 staged C# lines against 2,223 standard.
* The two scratch programs also matched. The initializer and getter probe
  printed `start=3` and `zero=0`. An unsupported function local exited 1
  with one `MIST0736` naming `type: function (local)`, empty stdout and no
  output directory.
* `mist run samples/AllFeaturesV2 --pipeline standard --quiet` matched
  `samples/__baselines__/AllFeaturesV2.out` byte for byte, 3,863 lines and
  112,314 bytes, exit 0 and empty stderr.
* Searches of both stage directories found neither old namespace nor
  `[ThreadStatic]`. The only static fields are two immutable name sets.
  No standard emitter, driver, sample or baseline source changed.
* `dotnet build Mist.slnx` reported zero warnings and zero errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0 with empty output
  after converting the expression dispatcher to a switch expression.
* The 22 new Tier 1 cases use hand-built inputs. Fifteen cover optional
  and union steps, three cover keys, closure and waits, two cover storage,
  and two cover joining guards. No new test runs the compiler.
* `LEDGER_NO_BUILD=1 tools/test-ledger/run.sh Mist.slnx` ran `dotnet test`
  on that build. All 39,358 cases passed across four assemblies in 126 s.
  The final ledger is `TestResults/ledger/20261226-134737-5-eF0KDR/`.
  Its TRX includes all 55 lowering and staged backend cases and the Tier 6
  baseline test. The failure log is empty.
