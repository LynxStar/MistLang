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

## MIST-4583 — Functions, waits and cleanup

At `835908f57`, the staged run of `samples/AsyncDropChaining` stopped at
`MIST0736` naming `member: async`. With code revision `538d17efc`, both
pipelines print the same 43 lines (1,479 bytes). `HelloMist` and
`GenericOptionals` still match. Five hand-written programs under
`spikes/backend/staged/programs/` hold the cases the sample does not reach.

### Size and reach

The table counts as before. Additions and deletions come from
`git diff --numstat 835908f57` for the two stage directories. Stage 3
includes `Functions.cs`, `StepWalk.cs` and `Operands.Chosen.cs`. Stage 5
includes `DeferredStorage.cs`. Tests add 527 lines and are separate.

| Stage | Lines now | Added | Deleted |
| --- | ---: | ---: | ---: |
| 1. Analysis hand-off | 70 | 4 | 2 |
| 2. Closed declarations | 341 | 29 | 0 |
| 3. Body steps | 4,191 | 700 | 39 |
| 4. Wait propagation | 185 | 153 | 17 |
| 5. Representation | 268 | 102 | 5 |
| 6. Wait safety | 193 | 180 | 5 |
| 7. Tree, builder and walk | 361 | 41 | 2 |
| 8. Tree cleanup | 120 | 25 | 3 |
| 9. Names and printing | 309 | 30 | 5 |
| **Total** | **6,038** | **1,264** | **78** |

Lines of C# written per program, with what each pipeline printed:

| Program | Standard | Staged | Output |
| --- | ---: | ---: | --- |
| `samples/AsyncDropChaining` | 2,254 in 14 files | **217** in 5 files | Same 43 lines |
| `samples/HelloMist` | 2,223 in 16 | 252 in 3 | Same 31 lines |
| `samples/GenericOptionals` | 2,232 in 15 | 160 in 3 | Same 11 lines |
| `programs/ChosenPlaceAcrossWait` | 2,136 in 14 | 64 in 3 | Same 4 lines |
| `programs/PlacesAcrossWaits` | 2,111 in 14 | 53 in 3 | Same 4 lines |
| `programs/CleanupThatWaits` | 2,118 in 14 | 82 in 2 | Same 11 lines |
| `programs/StructMemberThatWaits` | 2,466 in 16 | refused | Differ, see stage 6 |
| `programs/WaitInGetter` | 2,074 in 14 | refused | Differ, see stage 6 |
| `programs/WaitingFunctionToSuppliedCode` | 2,065 in 14 | refused | Differ, see limits |

The five `AsyncDropChaining` files are `Program` (127), `Countdown` (36),
`Helpers` (19), `DropChainBox` (18) and `ResourceHandle` (17).

### Why the contracts changed

* **Stage 1.** The request carries the model's unit type. The extra release
  member of stage 3 needs a result type and stage 3 may not invent one.
* **Stage 2.** A function type reaches its parameter and result types, and
  a task reaches its result. `MemberBody.Routine` is one more member
  identity beside getters and initializers, keyed by its declaring type.
* **Stage 3, functions.** A lambda is a nested body with its own block.
  Captures name the enclosing local itself, so a write in either body is
  seen by the other. This made one existing rule wider. A read of a
  captured local taken before a call or a wait is now settled, because
  the call may run a function that writes it. `CleanupThatWaits` and a
  scratch probe show it: `total = total + bump(x)`, where `bump` adds 10
  to `total` and then waits, prints `total=6` on both pipelines.
* **Stage 3, waits.** `Suspend` held an operand. It now holds the operation
  it waits for, because stage 4 turns calls into waits and a call is an
  operation. Stage 3 itself only emits a wait where a held task is waited
  for. It no longer refuses `async` members.
* **Stage 3, releases.** A release used to be a bare step that a later
  stage had to resolve. It now carries its steps. The chain rule and the
  presence test sit there, so stage 4 can see waits in cleanup and stage 7
  needs no rule. The twelve releases of `Countdown` cannot be written
  out. They are one member that ends the receiver and calls itself on
  the value that comes back. In C# this is `ReleaseChain__1`, nine lines.
* **Stage 3, chosen places.** The receiver of a writing member can be a
  `switch` over places. The place must be nameable again after a wait
  without running the `switch` twice. `ChosenPlace` holds the index and the
  evaluated parts of every candidate.
* **Stage 4.** The waiting set held members only. It now holds members,
  nested functions and function types, because a call through a value
  knows only the type. One function type has one answer for all its
  values. Stage 4 also rewrites, so that stages 5 to 7 find each wait as
  a step and never ask "does this call wait" again.
* **Stage 5.** Task and function storage are chosen once per closed type.
  `Holds` is the only fact about C# storage that stage 6 reads.
* **Stage 6.** It was a gate that refused every wait. It now decides
  survival per wait from steps, `Holds` and the `Async` answer.
* **Stages 7 to 9.** Four nodes were added: `CsTry`, `CsAwait`, `CsLambda`
  and `CsChoose`. Each step still maps to one node.

### Four stopping results

1. **Position, side table or target limit in the compiler side — none.**
   A lambda, a wait and a started body are each recognised by their own
   node. A `switch` becomes a `ChosenPlace` when its consumer asks for a
   place, by the same route a field or an element already took. Whether
   a call waits is decided over the closed program in stage 4, not at the
   call. Two points came close and are worth a second look. First, the
   slots of the arms not taken hold the storage default. That makes every
   candidate nameable on every path and is stated in terms of steps, but
   a target with definite assignment is what makes it necessary. Second,
   "one function type has one answer" is a rule about the lowered form.
   A target that could call both shapes through one type would not need
   it. `Source/Mist/Lowering` still names nothing from `Mist.Backends` and
   has no C# wording.
2. **Printer orders work, or a release cannot be a step — none.**
   Every release is a `Release` step carrying its steps. The chain of
   twelve is a member that calls itself, built from ordinary steps.
   Waits in cleanup are `Suspend` steps inside the action. The printer
   added only spellings. The sample's 43 lines match, including the
   order of `Drop` calls and of the work they wait for.
3. **Survival across a wait not decidable from steps and the stage 5
   table — none.** `WaitSafety` is constructed from two functions, how a
   type is held and whether a key waits. The seven Tier 1 cases build it
   from hand-made steps and two lambdas. It reads no bound node.
4. **Rules about waiting or releasing in the tree builder — none.**
   `OnExit` maps to `CsTry`, `Release` to the block of its action,
   `Suspend` to the wait that `TaskStorage` gives, `Start` to the start
   that `TaskStorage` gives. The builder has no test of what waits.
   A lambda is `async` because stage 4 set `Waits` on its body.

### Where stage 6 copies, refuses or spells a place again

Every choice below is **provisional**. `AsyncDropChaining` reaches none of
the refusals, so each choice keeps its output.

* **Copy: never.** Stage 6 inserts no copy. The copies near a wait are
  stage 3's settled reads, the same as near any call.
* **Kept, a struct in a local.** `PlacesAcrossWaits`: `mine.Add(Slow(3))`
  then `mine.Add(Slow(4))`. The local outlives the wait and both writes
  land. Both pipelines print `mine=7`. A copy would print `mine=0`.
* **Spelled again, a field place.** `PlacesAcrossWaits`:
  `ledger.Left.Add(Slow(5))`. The holder `ledger` is kept and the field is
  named again after the wait. Both print `left=5`. A copy would print
  `left=0`.
* **Spelled again, a chosen place.** `ChosenPlaceAcrossWait`:
  `(side switch { 0 => ledger.Left, _ => ledger.Right }).Add(Slow(amount))`.
  The index and the holders are kept. After the wait the place is
  `((t1 == 0) ? ref t4.Left : ref t5.Right)`. Both pipelines print
  `left=35 right=7`. Copying the struct before the wait would print
  `left=0 right=0`. Refusing would print nothing. Running the `switch`
  again after the wait would print the same here, and would differ for a
  subject with effects.
* **Refused, a struct member that itself waits.** `StructMemberThatWaits`:
  `AddSlow` waits and then writes `Count`. It is called on a field, on a
  `switch` over two fields and on a local. Standard prints
  `left=5 right=0 mine=3`. Staged refuses with `a struct's own storage used
  by its member that waits (AddSlow)`. The other choices are: copy the
  receiver at entry, which prints `left=0 right=0 mine=0`, or carry the
  place into the member or copy back at return, which prints
  `left=5 right=7 mine=3`. The last is what a member without a wait
  prints. Standard agrees with it for two receivers out of three, so its
  answer is not a rule to copy. This is the question to settle first.
* **Refused, a place lent to a member that waits.** An argument passed by
  reference to a waiting member. No program reaches it yet, because
  stage 3 still refuses by-reference parameters. The Tier 1 case builds
  it by hand. The choices are copy in and copy back, or refuse.
* **Refused, a stack-only value alive across a wait.** No such type is in
  the emitted subset yet. The Tier 1 case builds it by hand. There is no
  other choice for a value that may not leave the stack.
* **Refused, a wait where no member can host it.** `WaitInGetter`: a getter
  whose body waits. Standard prints `current=4`. Staged refuses with
  `wait in a getter (Current)`. Constructors and field initializers are
  refused the same way. The other choice is to block on the work there.

### Defects seen in the old emitter

* A struct member that waits loses its write when the receiver is chosen
  by a `switch` (`StructMemberThatWaits` prints `right=0`, not `right=7`).
* A lambda that calls a member that waits blocks its thread on the task.

### What a constructor with construction tracking still needs

From reading `samples/DropSemantics/Program.mist` and the lowering only.
Nothing here was run.

* The sample's `Session` stores two linear handles in its constructor and
  declares no release member. Stage 3 already plans a flag per replaced
  field and guards the release of the old value by it. It does not
  synthesize the release of `Session` itself. `EndSteps` refuses with
  `release: cleanup synthesized from storage`. The extra-member route of
  `MemberBody.Routine` fits: one member that ends each owned field in
  declaration order.
* An assignment to a location that tracks construction has an analysis
  answer, `ConstructionBefore`: empty, constructed or path dependent.
  The plan in the hand-off has it and stage 3 does not read it. A struct
  that owes a release has no absence to test, so this answer or a flag
  is the only way to know whether an old value exists.
* For a static field or an array element the answer must live beside
  the location. Stage 5 has no storage for such a companion.
* Reading a field of the receiver before the first store is defined for
  a class. For a struct constructor stage 8 would have to make the
  receiver whole first, or stage 3 would have to skip the read where the
  flag is known false.
* A constructor that leaves early after storing some fields must end
  those fields. The flags exist. The exit path that reads them does not.
* `release: parameter ownership carried from a constructor chain` is
  still refused, as are initializer blocks (`new PermitSlot() { Kept = ... }`),
  setters and the backing storage of automatic properties.
* A constructor cannot wait. Stage 6 refuses it.

### Limits and what was not reached

* A lambda declared `async`, a lambda with a by-reference parameter and a
  lambda over a wider union are refused.
* A function type that waits changes shape for all its values. Handing
  such a value to supplied code is refused
  (`WaitingFunctionToSuppliedCode`, standard prints five lines). The check
  sees the type itself and through arrays and optionals, no deeper.
* A task local that is read, watched or handed on elsewhere is refused.
  An optional task is refused. The lifetime plan inside a block lambda
  was exercised by one probe only.
* Started work is given to the default scheduler. Nothing here decides
  where it runs.
* The `Unreachable` step, `PayloadPlace` and by-reference passing are
  still unmapped in the tree builder.
* Stage 6 lists survivors and refuses. Stage 7 does not read the list,
  because neither answer needs a node. A third answer would.
* The final walk still does not prove definite assignment or exactly-once
  release. The parallel task on the check branch owns that.

### Verification for MIST-4583

The final checks used SDK `10.0.113` on macOS arm64 with `taskpolicy -a`.
The SDK pin was local to this worktree and is not committed.
All runs below are at `538d17efc`, after a full rebuild.

* `mist run --quiet` on both pipelines exited 0 with empty stderr for
  `AsyncDropChaining` (43 lines, 1,479 bytes), `HelloMist` (31 lines,
  459 bytes) and `GenericOptionals` (11 lines, 209 bytes). Each pair
  matched byte for byte.
* `ChosenPlaceAcrossWait`, `PlacesAcrossWaits` and `CleanupThatWaits`
  matched the same way. The three refused programs exited 1 on staged
  with one `MIST0736` each, empty stdout and no C# written. Standard ran
  each of them and printed what the sections above quote.
* `mist run samples/AllFeaturesV2 --pipeline standard --quiet` matched
  `samples/__baselines__/AllFeaturesV2.out` byte for byte, 3,863 lines and
  112,314 bytes, exit 0 and empty stderr.
* Searches of both stage directories found neither old namespace nor
  `[ThreadStatic]`. The static fields are two immutable name sets and one
  immutable type name. `Source/Mist/Lowering` has no match for
  `Mist.Backends`, `C#` or `CSharp`. No standard emitter, driver, sample or
  baseline source changed.
* `dotnet build Mist.slnx --no-incremental` reported zero warnings and
  zero errors. `dotnet format Mist.slnx --verify-no-changes` exited 0 with
  empty output.
* The 19 new Tier 1 cases use hand-built inputs. Five cover wait
  propagation and the rewrite, three cover release actions and the chain
  member, seven cover what stage 6 decides and four cover the tree for
  cleanup, waits and chosen places. No new test runs the compiler. Two
  existing propagation cases were adapted to the wider node type.
* `LEDGER_NO_BUILD=1 tools/test-ledger/run.sh Mist.slnx` ran `dotnet test`
  on that build. All 39,377 cases passed across four assemblies in 131 s.
  The final ledger is `TestResults/ledger/20261226-144056-3-YO82Xw/`. The
  failure log is empty.

## MIST-4584 — Struct inheritance and default members

The [ordinary struct probe](programs/InheritedDefault/Program.mist) prints
the same two lines on both pipelines. It is L22/b from
`origin/spike/backend-shared-answers` with only `ref` removed from `Leaf`.

```text
Go on the base:    101
Go on the derived: 101
```

At `835908f57` staged stopped with one `MIST0736` each on inheritance on
`Point3D`, the declaration of `IHold` and the declaration of `IDescribable`.
`HelloMist` and `GenericOptionals` already matched. All five now match.
The implementation is at `4ad14e61e` on `spike/staged-emitter-structs`.

### Size and reach

Physical lines include blanks and an unterminated final line. Additions
and deletions use `git diff --numstat 835908f57` for the two stage folders.
`MemberTable` belongs to stage 2, `TypeLayout` to stage 5 and
`TreeBuilder.Declarations` to stage 7. The test helper, tests, probe and
documentation are separate.

| Stage | Lines now | Added | Deleted |
| --- | ---: | ---: | ---: |
| 1. Analysis hand-off | 70 | 3 | 1 |
| 2. Closed declarations | 547 | 272 | 37 |
| 3. Body steps | 3,573 | 73 | 30 |
| 4. Wait propagation | 49 | 0 | 0 |
| 5. Representation | 226 | 60 | 5 |
| 6. Wait safety | 18 | 0 | 0 |
| 7. Tree, builder and walk | 370 | 54 | 6 |
| 8. Tree cleanup | 98 | 0 | 0 |
| 9. Names and printing | 300 | 20 | 4 |
| **Total** | **5,251** | **482** | **83** |

The C# columns count all emitted source files for a fresh output directory.
A temporary trace at the end of stage 2 counted project declarations,
all reached types including supplied and composite types, and members
with and without bodies. Fields are separate. Every run also reached
one supplied method, `Console.WriteLine(String)`. No Standard bodies were
emitted. The trace was removed before delivery.

| Program | Mist lines | Standard C# | Staged C# | Closed declarations / all types | Bodies + signatures only | Fields |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| HelloMist | 179 | 2,223 | 254 | 3 / 13 | 11 + 0 | 5 |
| GenericOptionals | 112 | 2,232 | 160 | 3 / 11 | 9 + 0 | 2 |
| StructInheritance | 242 | 2,694 | 391 | 8 / 13 | 21 + 0 | 15 |
| AbstractTypes | 209 | 2,246 | 219 | 11 / 16 | 16 + 9 | 3 |
| InheritedDefault | 39 | 2,152 | 83 | 4 / 9 | 8 + 2 | 0 |

### Why the hand-offs changed

* **Stages 1 and 2.** A writer and a receiver can differ. The original
  declaration still identifies the analysis plan. A request also carries
  the receiver and the table where the body was written or the default
  was first taken. This lets `ExtendedContainer<int>` close the inherited
  body with `Container<int>`'s substitution while using its own storage.
  A plain generic base still requires only its reached bodies. Here its
  constructor is needed on the base and `DescribeContainer` on the derived
  type. Abstract slots have signatures even when no body runs on the
  abstract itself. A get-only auto-property can need an initializer body.
* **Stages 2 and 3.** The model selects a declaration. The table binds
  slots to concrete copies once for each writer. The same operation
  resolves calls and getters. An extra probe exposed a duplicate slot
  when an abstract receiver inherited `Read`. Keeping its declaring
  abstract as the owner makes both pipelines print
  `inherited 41, own -1, through child 41`. A base chain needs a single
  construction followed by explicit reads and stores. A selected base
  operator needs the same argument conversions as an ordinary call.
* **Stage 5.** Flat structs need a conversion to every ancestor because
  a value can skip a level. Each conversion copies only that ancestor's
  fields. Abstracts use interfaces. Explicit implementations carry the
  bound target even for renamed `with` mappings. Distinct names preserve
  methods sharing a source name on a flat struct.
* **Stages 7 and 9.** Tree nodes carry declaration kinds, interface lists,
  signatures without bodies, explicit implementations and conversion
  operators. A typed storage default avoids calling a constructor again
  during a field copy. The printer only spells those choices. Stages 4,
  6 and 8 are unchanged.

### Four stopping results

1. **Position, side channel or target limit in lowering — none observed.**
   Both `Label()` and `this.Label()` use the same receiver identity and
   writer. The receiver becomes an explicit operand when passed to
   `Taking`. The chain stores, argument conversions and temporary reads
   precede tree construction. Temporary folding stays in stage 8.
2. **Indistinguishable calls — none observed.** The trace showed
   `Leaf`'s copy of `Root.Go` calling `Leaf`'s copy of `IHold.Label`,
   which calls its copy of `IHold.Taking`. Both bodies use `Root`'s table.
   The separate `Leaf.Label` returning -1 uses `Leaf`'s table. The default
   on `Person` calls `Person.Name`. A call on an abstract value names
   the declared slot and the concrete type already has its binding.
3. **Later member selection — none observed.** Stage 5 assigns signatures
   to keys and pairs the two ends of each binding. The tree builder uses
   those signatures for direct calls and forwarders, including
   `ITaggable.DisplayTag` to `TaggedWidget.GetWidgetDisplay`. No backend
   pass searches for a filler.
4. **Disproportionate growth — none observed on these programs.** The
   242-line sample has four inherited method copies among 21 bodies,
   with 2, 3 and 4 fields along the point chain. The 39-line probe has
   one body on `Program`, three on `Root`, four on `Leaf` and two slot
   signatures. The 209-line abstract sample has one default copy and
   11 bindings. These short chains give no bound for deep hierarchies.

### Limits and ClosingRoutedCalls

The subset excludes class inheritance, ref structs, generic abstracts,
static or generic slots, setters, inherited field initializers and base
conversions involving private, readonly or automatic property storage.
No standard emitter, sample or baseline source changed.

I read `samples/RuntimeDependentValues/ClosingRoutedCalls.mist` without
running it separately. The array carries a length known only at run time.
`Write`, `Change`, `ReadLocation`, `Refer` and `Load` need a hidden value
parameter for `N` and a corresponding argument taken from the evaluated
carrier. The closed signature, call and forwarding steps must agree on
that value. A new closed type per possible length cannot supply it.

`Select` and `Earlier` run before `Later` changes the index across an
await. Save the array and selected index, preserve earlier values and
reconstruct the same receiver or ref location after resumption. The
unit-producing `Mark` still runs in order. `ForwardResult` must preserve
the returned location through a later write. Method groups capture the
chosen reader before `SwitchReader`. The dependent default captures the
size before `Touch`. Contextually typed arguments, stack spans, loop
headers and lambda bodies also need these ordered operands. This task
does not implement runtime routing, functions or waits.

### Verification for MIST-4584

Checks used macOS arm64, SDK `10.0.113`, `taskpolicy -a` and a
worktree-local SDK pin. The explicit sample comparisons and full ledger
used `DOTNET_USE_POLLING_FILE_WATCHER=1`.

* Both explicit selectors exited 0 with empty stderr under `mist run`
  with `--quiet`. Byte comparisons against each other and the starting
  standard outputs passed for `StructInheritance` (40 lines, 1,086 bytes),
  `AbstractTypes` (23, 634), `InheritedDefault` (2, 46), `HelloMist`
  (31, 459) and `GenericOptionals` (11, 209). The staged C# matched the
  traced files in all five runs.
* `StructInheritance` printed `Point(4, 5)` on the two-level inherited
  call, `Container(42)` from the closed base and `sum.Value = 7` via
  the base operator. `AbstractTypes` printed `Hello, I am Alice` both
  directly and through the abstract. The mapped default printed `<Widget>`.
* Standard `AllFeaturesV2` exited 0 with empty stderr and matched
  `samples/__baselines__/AllFeaturesV2.out` byte for byte, 3,863 lines
  and 112,314 bytes. This sample was checked only on standard.
* The original ref-struct version of L22/b exited 1 under staged with one
  `MIST0736` naming `ref struct on Leaf`, empty stdout and no output
  directory. Both stage folders were free of the old namespaces and
  `ThreadStatic`. Lowering contained no backend references or C# wording.
  The only static fields were the two existing immutable name sets.
* `dotnet build Mist.slnx` reported zero warnings and zero errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0 with no output.
* `LEDGER_NO_BUILD=1 tools/test-ledger/run.sh Mist.slnx` ran the full
  solution with `dotnet test` against that build. All 39,367 cases passed
  across four assemblies in 133 seconds. The failure log in
  `TestResults/ledger/20261226-140929-2-bppcPH/` is empty. The TRX
  confirms all nine new Tier 1 cases in `InheritedMemberTests` and the
  existing Tier 6 baseline test. The new cases use hand-built inputs for
  fields, signatures, the member table, writer selection and call targets.
  None compiles a program.

## MIST-4586 — The four branches together, with the check on

`spike/staged-emitter` now holds the work of MIST-4583 (functions, waits and
cleanup), MIST-4584 (struct inheritance), MIST-4585 (census) and MIST-4582
(the check). The check runs on every body the staged pipeline lowers. With
code revision `a6b0a6c58`, nine programs print the same output on both
pipelines and three are still refused with the same construct named. The
check accepted every body of all twelve. `STAGES.md` is one file again and
`CENSUS.md` holds the new measurement.

### Conflicts and how each was resolved

Merging the census branch, which contains the struct work, into the
destination:

* `Representation.cs`: the record keeps both `Functions` and `Layouts`. A
  signature gets a unique name if either branch asked for one, and keeps the
  destination's wait and task answers.
* `SourcePrinter.cs`: the struct branch's qualifier, access, conversion and
  bodyless printing, plus `async` from the destination only on a member that
  has a body.
* `AnalysisHandoff.cs`: `BodyRequest` keeps `Unit`, `Receiver` and `Writer`.
* `BodyLowering.Calls.cs`: dropped the census refusal `call: task or await`,
  which the destination now lowers. Kept `Disturb()` before the call and the
  target from `MemberTable.Resolve`.
* `BodyLowering.Places.cs`: a getter read disturbs shared locals first, then
  resolves its key through the writer's table.
* `BodyLowering.cs`: the constructor sets the census fields, then the
  destination's. Dropped the census refusal `member: async`.
* `NOTES.md`: both appended sections kept, in task order.
* Not conflicts, but broken by the merge: three hand-built records in
  `WaitAnalysisTests` and `CleanupTreeTests` needed the new members.

Merging the check branch:

* `ClosedProgram.cs`: the destination's request with receiver and writer,
  handed to `BodyCheck.Lower` instead of `BodyLowering.Lower`.

### What the check needed for each new kind

| Kind | What was added |
| --- | --- |
| `MethodKey` on `Call`, `GetProperty`, `Construct`, `DelegateConstruction` | Rule 4 reads the closed owner and arguments from the key. It also asks `MemberTable.Resolve` for the key, through the writer's table when the receiver is `this`, and reports a key the table binds elsewhere. |
| `PayloadPlace` | Rule 2: the optional under it is a holder. Rule 1: it may be named only on a path where a presence test of that optional was true. The index records which tests prove which optional, and those tests keep their paths apart the way an ownership flag does. |
| `Suspend` holding an operation | Rule 2 settles the operation's operands. Rule 1 reads them and defines the result local. The step can throw. |
| `Release` carrying its steps | Rule 5: the action cannot leave. Rule 3: the target counts as released, then the action is walked, and the release throws only where its steps can. A value the action yields that owes a release must be ended inside the action. Such a value has no duty in the request, so the check derives it from the yielded type. |
| `ChosenPlace` | Rule 2: the choice is a value and each candidate a holder. Rule 1 reads the choice and every candidate. |
| `MakeFunction`, `Start`, `Invoke` | Making or starting reads the captures, so a capture not yet declared is a finding. `Invoke` reads the function value and its arguments. |
| `LoweredFunction` | Rule 4 on parameters and result. Rule 5 starts at depth zero. Rules 1 and 3 run on it as a body of its own, with its parameters and captures defined on entry. |
| Release-chain member | Its whole block is an ending: the receiver is released and each yielded value must be ended in turn. |
| Member table | The `Resolve` test above. `Upcast` needed no row beyond `Convert`. |
| Late fill | A flag store is also allowed where the duties say a local is filled beside a lent temporary. |

All bodies reach the check through the one call in `CloseDeclarations.Build`.
A temporary trace, removed before delivery, counted 106 bodies across the
twelve programs: methods, constructors, operators, a field initializer, a
getter and the release-chain member of `Countdown`, with zero findings.

### Bodies the check rejected along the way

| Body | Rule | Finding | Cause |
| --- | --- | --- | --- |
| The bodies of the twelve programs | | None. | |
| `Sink.Pick`, a test input | 1 | `flag is read before it is declared` | The input was wrong. It now declares the flag. |
| `Program.InitializerLoan()`, scratch | 3 | `made is not released when a step throws` | Lowering defect, fixed below. |
| `Program.Dead(Int32)`, scratch | 5 | `Evaluate follows Return in its block` | Lowering defect, fixed below. |
| A conditional access on a stored optional, from the lowering tests | 1 | `the value inside an optional is used as a place on a path where no test proved it is there` | My first version of the new rule was too narrow. See below. |

The fourth row needs its steps. The lowering reads the optional into a
temporary, tests the temporary, and names the payload of the stored optional
under that guard:

```text
Declare t1 = Read(place)
Declare t2 = Test IsPresent(t1)
Branch t2 { ... PayloadPlace(place) ... }
```

My first rule accepted only a test of the optional's own local. The brief
states the rule as "valid only where a test proved the optional holds a
value", and a test of a copy read from the same place is such a proof, so I
taught the rule this form and added a test for it. It leaves one gap: a
store to the optional between the read and the use is not seen. With that
row, the check accepts all 48 bodies the lowering tests produce.

To see that the check is live on real bodies I broke the lowering four ways,
one at a time, and ran a program. Three were caught at once: a yielded value
not ended (`t1 is never released`), statements kept after `return`, and a
call target not resolved through the writer (`names the slot Name on Person,
which the member table binds elsewhere`). The fourth was the late-fill defect
itself with the fix switched off, and the check **accepted** it. With the
fix off the lowering declares the ownership flag after the value is filled,
and the check treated a value with no flag yet as not owed. I made the rule
stricter: a value acquired before its flag is declared counts as owed. The
breakage is now reported as `made is not released when a step throws`, and a
Tier 1 case holds it.

### The two lowering defects

* **A local filled beside a lent temporary.** `var made = Make(new
  Handle(1).GetId());` declared `made`, filled it inside the block that holds
  the temporary, and installed its cleanup after that block. The temporary's
  own release ran in between. Now the duties answer `FilledLate` for such a
  declaration. The lowering declares the local empty, installs its cleanup
  under a flag, then fills it and sets the flag inside. The emitted C# then
  read a local in a `finally` that C# could not prove assigned, so stage 8
  starts such a local from the default of its type. The program now prints
  the same four lines on both pipelines. Before the merge it failed to
  compile under staged for the same C# reason on the loan itself.
* **A statement after `return`.** A block now stops at its first step that
  leaves it. Census inspection still looks at the dropped statements.

Each is held by a Tier 1 test with hand-built input:
`ALocalFilledBesideALentTemporaryIsHeldBeforeThatTemporaryEnds` and
`ABlockStopsAtTheFirstStepThatLeavesIt`. The stage 8 rule has
`ALocalReadInCleanupStartsFromTheDefaultOfItsStorage`.

### Release duties on the request

They are carried. `BodyRequest.Duties` is built once when the hand-off builds
the request, and the copy stage 2 makes with the receiver and writer shares
it. The lowering no longer holds the plan. It reads the duties for the
receiver, parameters, declared and task locals, storage, held operands,
discarded results, replacements, hand-off marks, re-arms and swaps. The
check reads the same object.

What is left: loans. `PrepareLoans` still asks the temporary-ownership
queries of the request per statement root, and the duties ask the same
queries over every root to recognize a loan's release. The answers come from
one source, but they are asked for twice.

### Size

Lines count as before, one more than `wc -l` per file. Added and deleted are
`git diff --numstat 48d9fa746`, the destination before the merges, so they
include what the other three branches brought.

| Stage | Files | Lines now | Added | Deleted |
| --- | ---: | ---: | ---: | ---: |
| 1. Analysis hand-off | 1 | 75 | 6 | 1 |
| 2. Closed declarations | 4 | 671 | 383 | 53 |
| 3. Body steps | 24 | 4,249 | 195 | 137 |
| 4. Wait propagation | 1 | 185 | 0 | 0 |
| 5. Representation | 4 | 323 | 60 | 5 |
| 6. Wait safety | 1 | 193 | 0 | 0 |
| 7. Tree, builder and walk | 4 | 409 | 54 | 6 |
| 8. Tree cleanup | 1 | 169 | 50 | 1 |
| 9. Names and printing | 1 | 325 | 20 | 4 |
| **Stages 1–9** | **41** | **6,599** | **768** | **207** |
| The check (`BodyCheck`, `BodyShape`, `BodyPaths` in three files) | 5 | 1,666 | 1,666 | 0 |
| Release duties (`ReleaseDuties`, read by stage 3 and the check) | 1 | 247 | 247 | 0 |
| Census (`StagedCensus`, `CensusRoots`, `BodyLowering.Census`, the report writer) | 4 | 458 | 458 | 0 |

The check branch delivered 1,672 lines for the check and the duties
together. They are 1,913 now. Tests add 1,044 lines against `48d9fa746`,
of which 396 are the new `BodyCheckStepKindTests`.

The emitted C# did not grow: `HelloMist` 252 lines, `GenericOptionals` 160,
`AsyncDropChaining` 217, `StructInheritance` 391, `AbstractTypes` 219,
`InheritedDefault` 83, `ChosenPlaceAcrossWait` 64, `PlacesAcrossWaits` 53,
`CleanupThatWaits` 82.

### Census before and after

| | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Before (MIST-4585) | 2,066 | 1,242 | 824 | – | 0 | 10,224 | 2,693 | 7,531 |
| Now | 2,094 | 1,294 | 800 | 0 | 0 | 10,300 | 2,818 | 7,482 |

Stage 4 marks 33 members as waiting, up from 0. There are 240 distinct body
blockers (232 before) and 542 declaration refusals (535). The check accepted
all 1,294 lowered bodies. The 20 largest body blockers now:

| Construct | Bodies blocked | Statements in those bodies | Only blocker |
| --- | ---: | ---: | ---: |
| type: refined | 155 | 2,114 | 18 |
| type: array or span | 125 | 1,623 | 3 |
| operator: built-in operator over a non-primitive | 106 | 1,596 | 8 |
| type: generic construction | 86 | 1,750 | 18 |
| property without a standalone getter | 67 | 1,570 | 15 |
| access: TypeResult | 64 | 817 | 0 |
| conversion: primitive to refined | 63 | 1,366 | 7 |
| expression: ArrayLiteralExpression | 57 | 1,222 | 3 |
| expression: ResultConstructionExpression | 56 | 355 | 27 |
| type: enum | 49 | 883 | 5 |
| expression: IndexExpression | 48 | 1,216 | 2 |
| construction: closing, spread or context machinery | 43 | 724 | 0 |
| type: tuple | 41 | 1,309 | 0 |
| access: enum member | 40 | 818 | 0 |
| call: local function | 39 | 741 | 5 |
| expression: FunctionReferenceExpression | 37 | 810 | 2 |
| type: unknown | 35 | 853 | 0 |
| construction: initializer block | 34 | 632 | 9 |
| call: closing, spread or catch machinery | 32 | 501 | 1 |
| expression: ArrayCreationExpression | 31 | 331 | 7 |

A check rejection is now its own outcome in the report, `rejected`, with the
findings. Before, it would have been counted as a crash.

### What got worse

* Two bodies of `AllFeaturesV2` that the census branch lowered are now
  refused: `Ownership.ExchangeDemo.Run()` and `StandardList.Program.Fielded()`,
  22 statements in all, both with `release: cleanup synthesized from
  storage`. That refusal is the destination's. It writes the steps of every
  release and has none for a type released field by field.
* Four blockers rose, only through the 28 newly reached bodies. `CENSUS.md`
  has the numbers.
* A staged build does more work per body. I did not measure the cost of the
  check. The census over `AllFeaturesV2` takes 12 seconds in all.
* Nothing in the nine programs' output or emitted line counts changed.

### What I did not get to

* Loans are still read twice, as described above.
* A scratch program that replaces an owned value through its holder lowers
  and passes the check, then stops in stage 7 with `MIST0736` naming
  `presence check on Handle`. Standard runs it. I did not look further.
* `CHECK.md` is the MIST-4582 report and is left as written, with a note at
  its top. Its list of what the check cannot see still holds, with two
  additions: a store to an optional between its presence test and a payload
  place, and what a nested function does to a captured local that owes a
  release.
* I found no new defect in the old emitter.

### Verification for MIST-4586

macOS arm64, SDK `10.0.113` selected by a `global.json` outside the
worktree. Builds, tests and program runs used `taskpolicy -a`. Program runs
and tests had `DOTNET_ROLL_FORWARD=Major` set, because only runtime 10.0.13
is installed here.

* `mist run <program> --quiet` under both selectors exited 0 and `cmp`
  matched for `HelloMist` (31 lines, 459 bytes), `GenericOptionals` (11,
  209), `AsyncDropChaining` (43, 1,479), `StructInheritance` (40, 1,086),
  `AbstractTypes` (23, 634), `InheritedDefault` (2, 46),
  `ChosenPlaceAcrossWait` (4, 59), `PlacesAcrossWaits` (4, 64) and
  `CleanupThatWaits` (11, 230).
* Staged printed one `MIST0736` each for `StructMemberThatWaits` (`a
  struct's own storage used by its member that waits (AddSlow)`),
  `WaitInGetter` (`wait in a getter (Current)`) and
  `WaitingFunctionToSuppliedCode` (`a function value that waits handed to
  supplied code (For)`), as before.
* Standard `AllFeaturesV2` exited 0 with empty stderr and matched
  `samples/__baselines__/AllFeaturesV2.out`, 3,863 lines and 112,314 bytes.
* `dotnet build Mist.slnx` reported zero warnings and zero errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0.
* `dotnet test Mist.slnx` passed all 39,444 cases in four assemblies. The
  commits after `a6b0a6c58` change only Markdown under `spikes/`.
* The new tests are Tier 1 with hand-built steps and requests: 27 cases in
  `BodyCheckStepKindTests`, one each in `ReleaseTests`, `BodyStepTests`,
  `TreeCleanupTests` and `StagedCensusTests`.
* A search of both stage folders found neither old emitter namespace and no
  `ThreadStatic`. `Source/Mist/Lowering` names nothing from `Mist.Backends`
  and has no C# wording. The static fields are three immutable sets and
  arrays in the lowering and one immutable type name in stage 5.

## MIST-4587 — Values known only at run time

The [project](programs/ClosingRoutedCalls) keeps all 242 lines of
`samples/RuntimeDependentValues/ClosingRoutedCalls.mist` byte for byte.
`Program.mist` supplies the sample's `Range`, `GridCell`, the three members
of `CaptureSource` used here and its trace field. Main makes the same three
calls with 15 as the sample. On the starting compiler at `6aa37229a`
standard printed 16 lines and staged stopped at one MIST0736 naming
`declaration TypeAlias RoutedIndex`. Both now print the same 974 bytes.

| Section | State | Observations in order |
| --- | --- | --- |
| `Locations` | All seven lines match | Selected receiver (17, 17, 0), writable reference (19, 19, 8), readonly reference (34, 1), both references before unit and wait (20, 9) and (35, 1), field (17, 0), static field (17). Both unit cases print `select mark await carry`. |
| `Result` | All three lines match | Forwarded reference `earlier carry (17, 20)`, reference argument `place carry (35)`, contextual arguments `earlier earlier carry (28)`. |
| `Evaluation` | All six lines match | Both groups print `pick carry load 0/15`. The first yields 15. The default prints `slot carry touch (30)`, the earlier operand `earlier mark carry (17, 1)`, the span `18 carry`, the loop and lambda `carry start/15 body carry step/15 carry lambda/15`. |

### Why the hand-offs changed

A capture identifies one evaluation. Using that identity in the queue
would make a new member for each call site. Stage 2 gives those arguments
a common unknown value type by domain within this program. A lifted
literal still distinguishes a key. The same decision adds the domain
to a method's parameter list or an instance field to a type. This is the
[contract change](STAGES.md#mist-4587--values-known-only-at-run-time).

Stage 3 can now read the bound slot from an evaluated argument. In the
first line of `Locations` the steps bind the selected index, bind the
earlier argument, wait for the array, bind its length, then call `Write`
on the element using the saved index. The array temporary supplies both
the length and the data. Even when another argument follows, the read
happens at the carrier, as in `DefaultThenTouch`. Here the first argument
reads `Size` and stores it in the cell, the second calls `Carry` and reads
the length, and only then does `Touch` run. Requirement 8 of
`specs/runtime-dependent-values/requirements.md` distinguishes the
earlier evaluation of stated arguments from inference through a carrier.

Reference locals and returns preserve the identity of a place when a
call selects it. Array and field places across waits reuse their parts.
The check now expects a place for a reference return. No new step,
operation or operand kind was needed. Stage 5 and later only see ordinary
fields and parameters for the values. Other work there gives the sample
its reference spelling, stored unit, tuples, small integer arithmetic
and stack allocation.

### Size

Additions and deletions from `git diff --numstat 6aa37229a` under
`Source`, with the check separate as in MIST-4586.

| Stage | Added | Deleted |
| --- | ---: | ---: |
| 1. Analysis hand-off | 2 | 0 |
| 2. Closed declarations | 122 | 11 |
| 3. Body steps | 367 | 45 |
| Check | 1 | 1 |
| 4. Wait propagation | 0 | 0 |
| 5. Representation | 18 | 1 |
| 6. Wait safety | 6 | 1 |
| 7. Tree, builder and walk | 24 | 6 |
| 8. Tree cleanup | 0 | 0 |
| 9. Names and printing | 18 | 5 |
| **Total** | **558** | **70** |

I counted every `.cs` file in a separate fresh output directory per
pipeline and also counted just the program declarations. Hidden counts
are fields and formal parameters added to carry a dependent value,
including generated construction helpers. They exclude temporary locals,
computed properties, ordinary source parameters and construction markers.

| Pipeline | Files | All C# lines | Program C# lines | Hidden fields | Hidden parameters |
| --- | ---: | ---: | ---: | ---: | ---: |
| Standard | 19 | 3,563 | 444 | 1 | 14 |
| Staged | 7 | 589 | 589 | 1 | 10 |

The ten source methods are `Write`, `Refer`, `Change`, `ReadLocation`,
`Contextual`, `Load`, `DefaultThenTouch`, `KeepEarlier`, `ReadSpan` and
`Note`. Each takes one extra integer in both outputs. Standard also
passes it through two `GridCell` constructors, `__FromParts` and
`__CreateDefault`. Its one field stores an offset. Staged stores the
value itself in `GridCell.__value_N`.

### Four stopping results

1. **No dependence on expression position, side channel or target limit observed.**
   The same call lowering handles statements, values, loop headers and
   the lambda. Stage 3 binds operands and selects places. Stage 6 judges
   survival and stage 7 supplies the cast for the small integer sum.
2. **No later lookup of a run-time value observed.** The generated
   `GridCell.Size` returns its field. A closed `Load` invokes its function
   and returns its integer parameter. No later pass has a dependent
   argument lookup or a separate value table.
3. **No key with competing signatures observed.** Each of the ten
   methods has one body. Two method groups use the same `Load` copy and
   all three `Note` calls use one copy. A separate scratch probe passed
   12 and 22 through inferred array lengths, a stated argument,
   forwarding and a cell. Both pipelines printed `12 12 12 4 12 12`
   then `22 22 22 4 22 22`. The literal copy returned 4 with no parameter.
4. **No disproportionate growth observed on this project.** The census
   reports 25 type rows, 35 member keys, 11 fields, 33 lowered bodies
   and three waiting members. Canonicalizing the array inside a function
   signature reduced two `Array<Int32, unknown>` rows to one.
   The program declarations grow by 145 lines (33%) with explicit
   temporaries, while total output falls by 2,974 lines. This measures
   one project and says little about many combinations of known values.

### Remaining sample needs, from reading only

* `Program`, `ClosingContracts` and `ClosingWrittenContracts` use fields
  initialized from slots, tests against values and refinements, return
  lengths tied to regular parameters, stampable domains and static
  storage per value. A shared run-time copy alone gives no such static
  separation.
* `ClosingValues`, `ClosingArrays` and `ClosingPatterns` need dependent
  elements initialized throughout arrays, collection and factory calls,
  projections through generic abstracts and patterns on held closings.
* `ClosingAncestorNames`, `ClosingComposition`, `ClosingDefaults` and
  `ClosingEntries` need the right inherited slots across multiple
  closings, conversions, extensions, default implementations, class
  inheritance, nested allocations and deconstruction.
* `ClosingInferredCalls`, `ClosingEvaluation` and `ClosingAsync` add
  object initializers, conditional carriers, captures in more constructs,
  and mutation of narrowed optionals from async lambdas.
* `ClosingConversions`, `ClosingOperations`, `ClosingOverloads` and
  `ClosingUnions` add user conversions, ownership transfers, nested
  and static storage, overloads distinguished by closings, local
  functions, union storage and run-time tests of nested type arguments.

This slice handles simple dependent construction and struct defaults.
It leaves user constructors that consume a run-time slot, dependent
initializers and the general cases above outside its scope. I found no
defect in standard in these comparisons.

### Verification for MIST-4587

At `066b0f9b6`, macOS arm64, SDK 10.0.113, `taskpolicy -a` with
`DOTNET_ROLL_FORWARD=Major` and `DOTNET_USE_POLLING_FILE_WATCHER=1`.

* Both selectors exited 0 with empty stderr and matching stdout for
  `ClosingRoutedCalls`, `HelloMist`, `GenericOptionals`, `AsyncDropChaining`,
  `StructInheritance`, `AbstractTypes`, `InheritedDefault`,
  `ChosenPlaceAcrossWait`, `PlacesAcrossWaits` and `CleanupThatWaits`.
  The check ran through `BodyCheck.Lower` throughout. The new project's
  census had no refusal, rejection or crash.
* Staged exited 1 with empty stdout, no output directory and one
  MIST0736 each for `StructMemberThatWaits` (struct storage in `AddSlow`),
  `WaitInGetter` (getter `Current`) and `WaitingFunctionToSuppliedCode`
  (waiting function passed to `For`). Standard ran all three.
* Standard `AllFeaturesV2` exited 0 with empty stderr and matched
  `samples/__baselines__/AllFeaturesV2.out` byte for byte, 3,863 lines
  and 112,314 bytes. No sample, baseline or standard emitter file changed.
* Both stage folders are free of the two old namespace imports and
  `ThreadStatic`. No static fields were added. The compiler folder
  contains no backend references or C# wording.
* Six hand-built Tier 1 cases in `RuntimeValueTests` cover signatures,
  constant and parameter reads, carrier evaluation and operand identity,
  key sharing and field selection. An early focused run exposed a changed
  refusal for `default(int)` in the Tier 2 census test. Restricting the
  new default cases preserved that refusal without changing the test.
* `dotnet build Mist.slnx` reported zero warnings and zero errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0.
* The full solution ledger passed 39,450 tests in four assemblies with
  zero failures. The six new cases, the census regression and the Tier 6
  baseline test all passed. Only this report and the stage contracts
  changed after the verified code revision.

## MIST-4588 — Owned types, construction tracking and a release made from storage

`samples/DropSemantics` does not run under staged yet. It stops with
`MIST0736` naming `property Spare without a standalone getter`. The fallback
holds: `programs/SessionFromStorage` prints the same 24 lines on both
pipelines, and so do three more new programs. The nine earlier programs
still match and the three refused ones are refused with the same construct.
The check ran on every lowered body and accepted all of them. No stopping
result was met. Code revision is `798f35cbf`; later commits change only
Markdown under `spikes/`.

### What was built

* **A release made from storage.** A type that owes a release and declares
  no `Drop` gets `MemberBody.Routine`, the member the repeating chains
  already use. Its body is nested `OnExit` steps, one per slot analysis says
  storage ends, in declaration order. Ending a value of the type is one call
  of it. It prints as `ReleaseChain__N`.
* **Whether a place is constructed.** The duties pass on the answer analysis
  already has (`LifetimePlan.ConstructionBefore`). Empty is one store.
  Constructed ends the old value with no flag. Path-dependent tests the
  ownership flag of the place before it reads the old value.
* **A constructor that leaves early.** Each slot a constructor fills has a
  flag, raised by the store. A cleanup around the body ends the slots whose
  flag is up. Before each `Return` and at the end of the body the flags are
  stored false, so only a failure ends anything. No new step kind was needed.
* **Owned types.** The census obstacle `owned type` is gone. Owned classes
  and structs lower as declarations. A slot of an owned class with a `Drop`
  is ended with the storage of a linear class that holds it.
* **Constructor chains** are only partly done. See "What is missing".

### How far the sample gets

`MIST_STAGED_CENSUS` on `samples/DropSemantics`: 29 user bodies, 22 lowered
and 7 refused. The refused bodies hold 115 of the 151 statements, and
`RunDemo` alone holds 62. Four declarations are refused.
`programs/DropSemanticsSections` is the sample's sections 1–6, 8, 9 and 11
cut out by line range. It prints the same 47 lines on both pipelines, of the
93 the sample prints under standard.

| Missing | Where the sample uses it | State |
| --- | --- | --- |
| `with` block | `LeaveEarly`, `RunDemo` (sections 7 and 12) | Not built. The release at the end of the block is decided inside the old emitter (`DropInsertion.ReleasesInWith`, the disposable contract and the view tiers), so the hand-off has no analysis answer to package yet. |
| Parameter and argument by reference | `ReadFd`, `RunDemo` (section 10) | Not built. Refused as `parameter: by reference` and `call: argument by reference`. |
| A property with a setter and no standalone getter | `PermitSlot.Spare` | Not built. This is the first refusal a normal build reports. |
| Indexer, element read and write, initializer block | `Rack`, `HandToGenericAndIndexer`, `StoreRefused` (section 14) | Not built. |
| `Result` construction and propagation | `Refuse`, `StoreRefused`, `Standard.Result<Int32, Error>` | Not built. |
| Generic method call, local function, array literal, generic constructions of `List`, `IEnumerable`, `IQueryable` | `AnyOverHeldResources` (section 13) | Not built. |

Outside the sample, these are refused by name or left open:

* **Constructor chain duties (work item 5).** A chain that forwards plain
  names or literals works, also where the target fills slots the body then
  owes (`Session(int only) : this(only, 0)` in the Session program). A
  parameter the constructor keeps is held from before the delegation, which
  is the right lowered form, and then stage 8 refuses it: `constructor
  delegation after other steps or inside a guarded region`. A computed
  argument is refused the same way. A parameter handed on beside a computed
  argument is refused in stage 3 (`release: a parameter handed on by a
  constructor chain that also computes an argument`), because the clause's
  own duties (`ChainLifetimes.At` and `OfCall`: what to end when a later
  argument fails) are not packaged in the request. A parameter handed on
  only on some paths keeps its old refusal. Two things are needed: the
  clause's plan as a second set of duties, and a stage 8 host that runs the
  steps before the delegation and returns flags through `out` locals. The
  old emitter does exactly that with `__ChainArgument` functions, so it is
  a C# legalization and not a stopping result.
* **State beside a location.** A relevant struct in a static field or an
  array element whose first store depends on the path is refused as
  `construction: a static field or an array element whose first store is
  known only at run time`. No local can follow such a place.
* **Stores a constructor does not see.** `this.F ??= value` and a store made
  by a method the constructor calls do not raise the slot's flag. The
  effect is a leak when the constructor then fails, never a double release.
  Inherited slots of a struct are not covered by constructor flags.
* **An optional of an owned value in released storage** (`Engine? Spare` in
  a linear class) keeps its earlier refusal, `type: optional of owned value
  (released storage)`.
* **Copies of named owned values at calls** (`CloneExpression`) are left to
  the order task, as agreed.

### One deliberate difference from standard

`programs/ConstructorThatThrows` stores one linear field and then fails in
a CLR call. Staged prints `Handle(60).Drop() called` before the exception
leaves. Standard does not. Both exit 134. The other lines match.

### Size

Lines count as before, one more than `wc -l` per file. Added and deleted are
`git diff --numstat 6aa37229a`.

| Stage | Files | Lines now | Added | Deleted |
| --- | ---: | ---: | ---: | ---: |
| 1. Analysis hand-off | 1 | 91 | 19 | 3 |
| 2. Closed declarations | 4 | 671 | 0 | 0 |
| 3. Body steps | 24 | 4,327 | 101 | 23 |
| 4. Wait propagation | 1 | 185 | 0 | 0 |
| 5. Representation | 4 | 323 | 0 | 0 |
| 6. Wait safety | 1 | 193 | 0 | 0 |
| 7. Tree, builder and walk | 4 | 410 | 3 | 2 |
| 8. Tree cleanup | 1 | 180 | 13 | 2 |
| 9. Names and printing | 1 | 325 | 0 | 0 |
| **Stages 1–9** | **41** | **6,705** | **136** | **30** |
| The check | 5 | 1,674 | 11 | 3 |
| Release duties | 1 | 348 | 104 | 3 |
| Census | 4 | 453 | 0 | 5 |

Tests add 306 lines: `ConstructionTests` (292, twelve cases), one case in
`TreeCleanupTests`, and one changed expectation in `ReleaseTests`. The five
new programs are 696 lines of Mist.

Emitted C#, counted over `.cs` files from `mist build --output`:

| Program | Staged | Standard, the program's own file | Standard, all it writes |
| --- | ---: | ---: | ---: |
| `SessionFromStorage` | 214 | 132 | 2,164 |
| `ConstructionStates` | 419 | 285 | 3,451 |
| `OwnedTypes` | 211 | 179 | 2,211 |
| `DropSemanticsSections` | 516 | 422 | 2,770 |
| `ConstructorThatThrows` | 118 | 87 | 2,119 |
| `samples/DropSemantics` | not emitted | 842 | 4,197 |

Staged writes only the program's types. Standard also writes its library and
helper files. Staged is longer per program because every temporary and every
flag is a statement of its own. No construction state appears in an emitted
signature: the only `bool` parameters in the staged output of these programs
are the ones the Mist source declares (`stored`, `again`, `early`, `keep`).
Every flag is a local such as `owns5`.

### Why the contracts changed

`STAGES.md` lists the changes under "Contract changes in MIST-4588".

* **`Droppable` and `Synthesizes` on the request.** Which types get a
  release from their storage, and which slots it ends, is an analysis
  decision (`DropSynthesis`). The lowering had refused it as `release:
  cleanup synthesized from storage` because nothing carried the answer.
* **Constructor slots as duties.** Without them a constructor's early
  `return` and its failure look the same to the check, and the lowering
  could omit either without a finding.
* **Construction state on the duties.** The first lowering ended the old
  value of every replaced place under its flag. For a place analysis knows
  is empty that read has no value to read, and the check said so (first row
  below).
* **Parameters held before the delegation.** A kept parameter must be ended
  when the target constructor fails. With the old order the check rejected
  the body (third row below).
* **Flag stores for a fill and a hand-over.** The flag of a slot is written
  by the assignment that fills it and by each way out, and neither is a
  mark, a fill of a local, a replacement or a swap.
* **Yielded values the request names.** An owned class with a `Drop` owes
  nothing on its own, yet the storage release of a linear class ends it.
  The check knew only types that owe a release (fifth row below).
* **Presence of a reference.** Ending a replaced class value tests it for
  presence first, and stage 7 had a row only for types written as optional.
  This closes the item left open in MIST-4586 (`presence check on Handle`).
* **A delegation inside a guarded region.** Holding a parameter across the
  delegation put it in a `CsTry`, and the printer refused it by node name.
  Stage 8 now names the construct.

### Four stopping results

1. **A stage must know where an expression sits, needs a side table, or the
   compiler side names a C# limit.** Did not show up. Construction state is
   asked by assignment (`ConstructionBefore(assignment)`), slot duties by
   member, and both come from the request. The two refusals added in stage 3
   name what the steps cannot say (state beside a static field or an
   element, duties of a chain clause). The C# limit on delegation is named
   in stage 8 only. The search of `Source/Mist/Lowering` finds no
   `Mist.Backends` and no C# wording.
2. **Construction state cannot be an ordinary value in steps and must
   travel in signatures.** Did not show up in what was built. It is an
   ownership flag, a truth-valued local, written by `Store` and read by
   `Branch`. `ConstructionStates` covers empty, constructed, path-dependent,
   a read between two stores, a parameter, and a field in a constructor, and
   no emitted signature gained a parameter. Not examined: a place passed by
   reference, because by-reference parameters are not built. That is where
   state would have to cross a call if it ever does.
3. **The printer decides order, or a release cannot be a step.** Did not
   show up. The storage release is a member whose body is `OnExit` and
   `Release` steps. A constructor's cleanup is `OnExit`, `Branch` and
   `Release`. Stage 9 was not touched.
4. **The check cannot be told what these bodies owe and must be switched
   off.** Did not show up. The check is on for every body. It reads
   `OfStorage`, `StoresInto`, `Delivers`, `Builds` and `ConstructionBefore`
   from the same duties as the lowering. One weakness is real: where the
   duties themselves are wrong, lowering and check agree. That happened
   once and is described after the table.

### Bodies the check rejected along the way

| Body | Rule | Finding | Cause |
| --- | --- | --- | --- |
| The bodies of the fourteen programs that run | | None. | |
| `Program.Empty()`, scratch | 1 | `t is read on a path that gives it no value` | Lowering defect. The old value of a replaced place was read before its flag was tested. The read now sits under the flag. |
| `Session.ReleaseChain()` in `SessionFromStorage` | 2 | `Declare of t1 takes a MemberPlace as a value; a Read must bind it first`, twice | Lowering defect. The ending of a stored reference used the field place where a value is required. It is read into a temporary first. |
| `Pair.Pair(Int32, Handle)`, scratch chain | 3 | `spare is not released when a step throws` | Lowering defect. The delegation was lowered before the parameter was held. Parameters are now held first. Stage 8 then refuses the body by name. |
| `Car.Car(Engine, Int32)`, scratch | 3 | `t2 is released though the request owes no release there` | Duties defect. Constructor slots were listed for an owned class that owes no release. They are listed only for a type that owes one. |
| `Garage.Garage(Int32, Int32)`, scratch | 3 | The same finding for `t4` and `t2` | The check was too narrow. A slot value of an owned class with a `Drop` is ended by the storage release, and the check now takes the request's word for it. `OwnedTypes` holds the shape. |

One wrong body was **accepted**. `Pocket` in `ConstructionStates` stores a
relevant struct field on one path of its constructor. The plan marks that
assignment as a replacement with no flag, so lowering ended a value that was
never stored, the check agreed, and staged printed one extra
`Token(0).Drop() called`. Only the comparison with standard showed it. The
constructor's slot flag now guards that store.

To see that the new rules are live I broke the final lowering three ways and
ran `SessionFromStorage`. All three stopped with `MIST0423`:

* No hand-over before `Return`: `the field Primary is released though the
  constructor returns the value that holds it`.
* No hand-over at the end of the body: the same for `Primary` and `Backup`.
* The flag not raised after the store: `the field Primary is not released
  when a step throws`.

### Defects seen in the old emitter

* A constructor that fails after storing a linear field never ends that
  field (`programs/ConstructorThatThrows`).

### Verification for MIST-4588

macOS arm64, SDK `10.0.113` selected by a `global.json` outside the
worktree. Builds, tests and program runs used `taskpolicy -a`. Program runs
and tests had `DOTNET_ROLL_FORWARD=Major` set.

* `mist run <program> --quiet` under both selectors exited 0 and `cmp`
  matched for the nine earlier programs, with the line and byte counts of
  the MIST-4586 report, and for `SessionFromStorage` (24 lines, 703 bytes),
  `ConstructionStates` (40, 929), `OwnedTypes` (15, 398) and
  `DropSemanticsSections` (47, 1,592).
* `ConstructorThatThrows` exits 134 on both. Staged prints the one extra
  line described above.
* Staged printed one `MIST0736` each for `StructMemberThatWaits`,
  `WaitInGetter` and `WaitingFunctionToSuppliedCode`, with the same
  constructs as before.
* Standard `AllFeaturesV2` exited 0 with empty stderr and matched
  `samples/__baselines__/AllFeaturesV2.out`, 3,863 lines and 112,314 bytes.
* `dotnet build Mist.slnx` reported zero warnings and zero errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0.
* `dotnet test Mist.slnx` passed all 39,457 cases in four assemblies.
* The new tests are Tier 1 with hand-built input and compile no program.
  `ConstructionTests` holds the release made from storage (three cases),
  an assignment in each of the three construction states and the refusal
  beside a static field, the constructor that leaves early with two cases
  where the check reports a broken one, and the two chain cases.
* A search of both stage folders found neither old emitter namespace and no
  `ThreadStatic`. `Source/Mist/Lowering` names nothing from `Mist.Backends`.
  No static field was added.

## MIST-4589 — Evaluation order in six programs

All six programs print the expected answers after stage 8. No stopping
result occurred. The inputs and [RESULTS.md](programs/RESULTS.md) are
copies from `spikes/backend/probes` at `654c3e6b5246`. I used its Expected
column as the oracle and ran both selectors with `mist run <path> --quiet`.
Each row below gives the output following the printed label, in order.
For L01 the two headings end in `, whose initializer throws first:` and
the indented lines are separated here by a line break.

| Program and label | Expected | Standard | Staged |
| --- | --- | --- | --- |
| L00 method call | read before | read before | read before |
| L00 conversion | read before | read after | read before |
| L01 new Counter() | threw: True | threw: True | threw: True |
| L01 default(Counter) | threw: True | bump ran<br>threw: True | threw: True |
| L02 property read | N 1, matched True | N 1, matched True | N 1, matched True |
| L02 property pattern | N 1, matched True | N 0, matched True | N 1, matched True |
| L03 ToString call | read before | read before | read before |
| L03 interpolation | read before | read after | read before |
| L03 concatenation | read before | read after | read before |
| L05 switch over class | one, reads 1 | one, reads 1 | one, reads 1 |
| L05 switch over abstract | one, reads 1 | one, reads 1 | one, reads 1 |
| L05 tuple over class | read before | read before | read before |
| L05 tuple over abstract | read before | read after | read before |
| L06 Count read | read before | read before | read before |
| L06 list pattern | read before | read after | read before |

At `6aa37229a` staged refused L00 (declared operator on Runner), L01 and
L02 (owned type on Box), L03 (class inheritance on Probe) and L06 (indexer
on Bag) with `MIST0736`. L05 already got the tuples right but printed
`other, reads 2` for both switches. Standard stdout for all six remained
byte-identical to the starting revision. No additional standard defects
surfaced.

### What the steps express

The [contract changes](STAGES.md#mist-4589-contract-changes-for-evaluation-order)
make a read final when it happens. A write clock on visible locals could
not describe what happens inside a call. Stage 3 now uses `Snapshot` for
the mutable values in an input sequence, including values identifying a
place. A place itself retains its identity. Constants, the current receiver
and temporary values already have their meaning fixed. The old `Mark`,
`Settle` and disturbance tracking are gone.

| Form added or extended | Inputs and operation in evaluation order |
| --- | --- |
| Tuple switch | Evaluate elements left to right, then test arms in order. Test components until failure, then on success run the guard and only the selected body. The existing tuple decomposition uses the same snapshot as other sequences. |
| Declared explicit or implicit conversion | Read the input, transfer it to the selected operator parameter, then `Call` the closed static method. |
| Ordinary or function call with an inserted copy | Read receiver or function, then written inputs including their conversions in source order. Transfer inputs in parameter order, performing any `Clone` on the saved reference, then call. `CallInput` keeps the operand and copy obligation together. |
| Class default | For a Mist reference class without an explicit instance constructor, `Construct` with no arguments. The field initializer evaluates its size then `AllocateArray`. An array length read evaluates its receiver then `ArrayLength`. |
| Property test and switch | Evaluate the subject. For each demanded member read the field or run `GetProperty` on that subject, then test the result. Concrete and abstract access use the resolved slot. |
| Indexer and fixed list | A direct read evaluates receiver, index, then getter call. A list evaluates its subject once, reads Count or array length, then tests equality with the required size. Each success enables the next index in ascending order, getter call or element read, then subpattern. |
| Interpolation and string addition | Read parts from left to right, converting each non-string value to text at that input, then join. The supplied base and its virtual slot let the program's override run. |
| Static function reference | `MakeFunction` with a body that passes the parameters in order to the selected static method, then returns its result. |
| Synchronous caught call | Evaluate the function and inputs, then `Attempt` invokes them under protection. Read the resulting tag or payload with `Convert`. `Holds` tests the payload and `Take` extracts it under its guard. |

Two distinctions matter. Saving a reference fixes *which object* will be
copied. The copy reads the object's fields at transfer. Thus L02's getter
runs before the copy and L01's construction can throw before the next
input runs. Release steps still come from the ownership plan. Neither
Box owes a release. The implementation admits compiler-derived flat
copies of classes with primitive fields and no release duty.

The [switch requirements](../../../specs/switch-expressions/requirements.md)
8.5–8.7 define one observation per resolved property path. Repeating the
getter changes the answer even with perfectly ordered inputs. The
switch subject carries a tree of repeated paths. Each has explicit value
and ready locals. The first demand observes the member, even when that
arm goes on to fail. Later tests reuse that observation. Tuple positions
remain independent. An unrelated access reads the property afresh.

### Scope by stage

Lines from `git diff --numstat 6aa37229a 8c226686d -- Source Test`.
The step walk and type helpers count with stage 3, the tree and its walk
with stage 7. The check is counted separately.

| Stage | Added | Removed | Responsibility |
| --- | ---: | ---: | --- |
| 1 | 5 | 0 | Pass the supplied base's slot fills through analysis |
| 2 | 57 | 11 | Reach declarations, closed constituents, operator and indexer keys, preserve supplied owners |
| 3 | 388 | 234 | Input sequences, patterns, calls and operation vocabulary |
| Check | 10 | 0 | Shape and path indexing for `Attempt` |
| 4 | 0 | 0 | Unchanged |
| 5 | 35 | 3 | Flat copy representation, primitive success and exception storage, payload union |
| 6 | 0 | 0 | Unchanged |
| 7 | 55 | 2 | Typed memberwise copy, overrides, caught invocation in a function, payload test |
| 8 | 0 | 0 | Unchanged |
| 9 | 8 | 1 | Base, override, catch and type test syntax |
| Tests | 276 | 3 | Hand-built inputs and step checks |

`Attempt` is the only new operation kind. Its function and arguments
are value positions. The walk, closure and body checks visit them and
require defined values. The check retains the throwing path because
packaging the result may fail. `ResultTag` and `ResultValue` use the
single-input `Convert` row. The result representation here covers
primitive success and a class error. Waiting catch, general unions,
deep ownership and construction tracking, Mist class inheritance, list
slices and more general indexers remain outside this slice.

### What stage 8 did

For a direct comparison I printed the tree on entry to `TreeCleanup.Run`
with `SourcePrinter.Print` in a temporary diagnostic build. I diffed those
files against normal `out/*.g.cs` and repeated the comparison after
removing the instrumentation. The changes were identical. Numbers below
are the suffixes of `t` locals within the named method, including its
lambdas. Ranges include both ends. Methods on the same row have identical
sets. Methods with no temporaries are omitted.

| Program | Method | Folded | Kept |
| --- | --- | --- | --- |
| L00 | Main | 2, 4 | 1, 3 |
| | ByCall | 8, 11 | 1–7, 9, 10 |
| | ByConversion | 3, 8, 11 | 1, 2, 4–7, 9, 10 |
| | Runner.Go, Runner.op_Explicit_Int32__1 | 2 | 1 |
| L01 | Counter.Initialize_Items__1 | 1, 2 | none |
| | Main | 1, 7, 8, 14 | 2–6, 9–13 |
| | Keep | 6 | 1–5 |
| | Suspect, Control | 5 | 1–4 |
| | RunSuspect, RunControl | 1, 2 | none |
| L02 | Box.Next | 3 | 1, 2 |
| | Main | 1, 3, 4, 6 | 2, 5 |
| | Keep, ByPattern | 6 | 1–5 |
| | ByRead | 5 | 1–4 |
| L03 | Probe.ToString | 4 | 1–3 |
| | Main | 2, 4, 6 | 1, 3, 5 |
| | ByCall | 11, 17 | 1–10, 12–16 |
| | ByInterpolation | 7, 10 | 1–6, 8, 9 |
| | ByConcatenation | 8, 11 | 1–7, 9, 10 |
| L05 | Caller.Next | 2 | 1 |
| | Probe.Next | 3 | 1, 2 |
| | Main | 1, 7, 8, 14, 16, 18 | 2–6, 9–13, 15, 17 |
| | ByClass, ByAbstract | 5–10 | 1–4 |
| | TupleOverAbstract | 10, 13 | 1–9, 11, 12 |
| | TupleOverClass | 9, 12 | 1–8, 10, 11 |
| L06 | Bag.Count | 2 | 1 |
| | Main | 2, 4 | 1, 3 |
| | ByCount | 8, 11 | 1–7, 9, 10 |
| | ByListPattern | 8, 12, 15 | 1–7, 9–11, 13, 14 |

An initialized temporary with one use can fold into its immediate
consumer when `Substitute` accepts that tree shape. This explains the
last join in each `WriteLine`, returned calls and comparisons assigned
directly to a branch result. Shared reads and values spanning another
statement stay. Branch results with separate assignments lack a single
initializer. Some retained names are conservative. For example the pass
doesn't push inputs into a binary expression, a constructor argument or
a multi-argument call. The following excerpts show the relevant lines,
with intervening branches omitted where indicated.

**L00.** In `ByConversion` the operator input `t3` goes directly into the
single-input static call. The earlier `x` must survive the call and both
arm tests. The first arm's comparison `t8` folds into the store to `t7`.

```csharp
int t2 = x;
int t4 = global::L00.Runner.op_Explicit_Int32__1(r);
// First arm
t7 = (t4 == 5);
```

**L01.** The initializer folds to `return new int[2147483647];`.
Construction still has to precede `Bump`. The call to `Keep` folds into
the return in both `Suspect` and `Control`. Its argument positions alone
would put the copy ahead of `Bump` if both were inlined. The function
invocations inside the reference lambdas fold into returns while the
function values stay outside the protected invocation.

```csharp
global::L01.Counter t1 = new global::L01.Counter();
global::L01.Box t2 = box;
int t3 = global::L01.Program.Bump();
global::L01.Box t4 = t2.Copy__3();
return global::L01.Program.Keep(t1, t4, t3);
```

**L02.** In `ByPattern` the first reference spans the getter and its
test. The second names the pattern subject. The copy stays after the
getter and only the final call folds into the return.

```csharp
global::L02.Box t1 = box;
global::L02.Box t2 = box;
int t3 = t2.Next;
bool t4 = (t3 == 1);
global::L02.Box t5 = t1.Copy__2();
return global::L02.Program.Keep(t5, t4);
```

**L03.** Both formatting paths retain `n` before the user conversion.
The concatenation result is shared by arm tests. The comparisons fold
into branch stores. Interpolation compares `t3` directly, and the
explicit call also retains the optional test and extraction.

```csharp
int t2 = n;
string t3 = Convert.ToString(probe, CultureInfo.InvariantCulture);
string t4 = ("" + t3);
// First arm of ByConcatenation
t7 = (t4 == "p5");
```

**L05.** In each plain switch the negations and comparisons fold into
conditions and the getter folds into the guarded assignment. The subject,
result, shared value and ready flag remain. The second arm repeats the
guard, so the second getter site is skipped. In `TupleOverAbstract` the
first read survives the dispatch, just as `t2` does in `TupleOverClass`.
Only the final comparisons fold into the tuple branch stores.

```csharp
if ((!t4))
{
    t3 = t1.Next;
    t4 = true;
}
if ((t3 == 2))
```

```csharp
int t3 = n;
global::L05.IProbe t4 = p;
int t5 = t4.Next;
```

**L06.** The first read survives Count in both methods. The list subject
feeds Count and the indexer. The element read stays under the length
guard. The comparison `t8` folds into the assignment there, and `t12`
and `t15` fold into later branch stores.

```csharp
int t2 = n;
global::L06.Bag t3 = bag;
int t4 = t3.Count;
bool t5 = (t4 == 1);
bool t6;
if (t5)
{
    int t7 = t3.GetItem__1(0);
    t6 = (t7 == 7);
}
```

### Stopping results

1. **No form needed a private ordering rule.** I searched additions in
   `git diff 6aa37229a 8c226686d -- Source` case-insensitively for
   `MayRun|CanRun|RunsCode|IsStable|Disturb|Effect|lastWrite|Settle|CanThrow|MayThrow`
   and found none. I also reviewed the added predicates, the `Snapshot`
   sites and the call and pattern walks. No input inspects later forms
   to decide whether to save a read. The repeated-path test determines
   which member reads denote one observation. It does not classify getters
   by their effects.
2. **No expression position, side table of values or target restriction
   was needed.** Operands, transfers and branch locals carry the values.
   The observation tree belongs to the subject during lowering and the
   steps contain all its storage. Stages 5 and 7 choose the representation
   and the protected call. Searching both stage folders for
   `Mist.Backends.CSharpTranspiler.(Emitter|Lowering)|ThreadStatic`
   and the lowering folder for `C#|CSharp|Mist.Backends` gave no hits.
   There are no new static fields or changes to the standard emitter.
   Unsupported forms still refuse the whole program.
3. **Folding worked from the tree alone.** The stage 8 diff is empty.
   The tree walk visits both sides of the new catch. The comparisons
   above show actual substitutions in every program, including calls
   and allocation. All six expected answers came from the folded output.

### Verification for MIST-4589

* With `MIST_STAGED_CENSUS` the six builds lowered 6, 9, 6, 6, 9 and
  6 bodies respectively. All 42 passed the check. Nested functions are
  checked within their enclosing bodies. The twelve runs of the six
  programs under both selectors exited 0 with empty stderr.
* The nine earlier programs still match byte for byte under both selectors.
  They are `HelloMist`, `GenericOptionals`, `AsyncDropChaining`,
  `StructInheritance`, `AbstractTypes`, `InheritedDefault`,
  `ChosenPlaceAcrossWait`, `PlacesAcrossWaits` and `CleanupThatWaits`.
* Three runs still emit only one `MIST0736` apiece. `StructMemberThatWaits`
  names `a struct's own storage used by its member that waits (AddSlow)`,
  `WaitInGetter` names `wait in a getter (Current)` and
  `WaitingFunctionToSuppliedCode` names `a function value that waits handed
  to supplied code (For)`.
* Thirteen additional Tier 1 cases use hand-built inputs. Twelve in
  `OperandOrderTests` inspect steps and one in `BodyCheckStepKindTests`
  checks both missing inputs to `Attempt`. The indexed store and gated
  ownership tests now account for explicit input reads. No new test
  compiles a program.
* On SDK 10.0.113, `dotnet build Mist.slnx` reported zero warnings and
  errors, `dotnet format Mist.slnx --verify-no-changes` exited 0 and
  `dotnet test Mist.slnx` passed all 39,457 tests across four assemblies
  on source revision `8c226686d`.
* Standard `AllFeaturesV2` exited 0 with empty stderr. Its 3,863 lines
  (112,314 bytes) matched `samples/__baselines__/AllFeaturesV2.out`
  byte for byte.

## MIST-4590 — The three hard cases together

`spike/staged-emitter` now holds the work of MIST-4587 (values known only at
run time), MIST-4588 (owned types and construction tracking) and MIST-4589
(evaluation order). Every program prints what its branch reported, the three
refused programs are refused with the same construct, and the check found
nothing in any body. The write clock is gone and nothing had to be brought
back. Code revision is `787791bc8`; later commits change only Markdown and
three new programs under `spikes/`.

| Program | Result under `--pipeline staged` |
| --- | --- |
| `HelloMist`, `GenericOptionals`, `AsyncDropChaining`, `StructInheritance`, `AbstractTypes`, `InheritedDefault`, `ChosenPlaceAcrossWait`, `PlacesAcrossWaits`, `CleanupThatWaits` | Same output as standard. |
| `ClosingRoutedCalls`, `SessionFromStorage`, `ConstructionStates`, `OwnedTypes`, `DropSemanticsSections` | Same output as standard. |
| `L00`, `L01`, `L02`, `L03`, `L05`, `L06` | The Expected column of `programs/RESULTS.md`, byte for byte what the MIST-4589 compiler prints. |
| `ConstructorThatThrows` | Standard's nine lines plus `Handle(60).Drop() called`. Both exit 134. |
| `StructMemberThatWaits`, `WaitInGetter`, `WaitingFunctionToSuppliedCode` | One `MIST0736` each, same construct as before. |

### Conflicts and how each was resolved

I merged the order branch first, because its way of fixing a read is the
one that stays. That merge had no conflict.

Merging the construction branch:

* `BodyLowering.Calls.cs`: kept the refusal of a chain that hands a
  parameter on beside a computed argument, in front of the order branch's
  operand list.
* `BodyLowering.Releases.cs`: kept both flag stores in `Assign` and dropped
  the two `Wrote` calls beside them.
* `CensusRoots.cs`: the order branch had narrowed the `owned type` obstacle
  to types without a flat copy, the construction branch had removed it.
  Removed.
* `NOTES.md`: both reports kept.
* Not a conflict, but broken by the merge: `SessionFromStorage` was refused.
  See "One thing the merge broke" below.

Merging the run-time values branch:

* `AnalysisHandoff.cs`: the request keeps `Values` and hands `Synthesizes`
  to the duties.
* `ClosedProgram.cs`: `CloseDeclarations` takes the supplied overrides and
  the value closings, and the one call passes both.
* `MemberTable.cs`: the methods include indexer getters and the fields end
  with the run-time fields.
* `BodyLowering.Calls.cs`, the call: the target is resolved before the
  arguments, as the run-time values need, from the order branch's operand
  list. No `Settle`, no `Disturb`.
* `BodyLowering.Calls.cs`, the arguments: the order branch's read and
  transfer, with the carrier callback and the by-reference input added to
  it. `Passing` kept, `Passed` over the operand list.
* `BodyLowering.Expressions.cs`: the rows that read a run-time parameter or
  slot come first, then the order branch's array length and result rows. A
  static method reference keeps `LowerReference` and a method group on a
  receiver keeps `LowerGroup`.
* `BodyLowering.Places.cs`: an element place over an array or a span, with
  `Snapshot` where the branch had `Mark` and `Settle`.
* `NOTES.md`: the three reports are in task order, each byte for byte as its
  branch wrote it.
* `STAGES.md`: rewritten. See "One STAGES.md" below.

### From the write clock to reads fixed as they happen

| Code | Branch | Was | Now |
| --- | --- | --- | --- |
| A by-reference argument in `LowerArguments` | MIST-4587 | `Mark(location)`, settled after all arguments | `ReadInput` returns `Snapshot(location)`: the locals that name the place are copied, the place stays a place. |
| The carrier read in `LowerArguments` | MIST-4587 | Called with `evaluated[^1].Operand` after `Mark` | Called with the input's settled operand inside the read loop, before the next input is read and before any transfer. |
| The call in `LowerInvocation` | MIST-4587 | `evaluated[0].Operand.Type`, `Settle`, `Disturb` | The operand list itself. |
| `LowerTuple` in `BodyLowering.Values.cs` | MIST-4587 | `Mark` per element, then `Settle` | `Snapshot` per element as it is read. |
| The element place over a span | MIST-4587 | `Mark` and `Settle` of array and index | `Snapshot` of each. |
| `Assign` in `BodyLowering.Releases.cs` | MIST-4588 | `Wrote(target)` after each store | Nothing: there is no record of writes. |
| `LowerChain` | MIST-4588 | `List<Evaluated>`, `Settle` | The operand list. |

Nothing could not be expressed. These needed no port because they never
used the clock: the stated capture (evaluated into a temporary), the
forwarded slot, `InitializeSlots`, `LowerArray` (each element is stored as
it is read), `LowerGroup` (the receiver is captured into a temporary),
reference locals and reference returns.

One read is deliberately not copied: a forwarded slot reads the value
parameter of the enclosing method directly. That local stands for a type
argument and the language has no assignment to it.

A search of `Source/Mist/Lowering` and the staged backend folder for
`Mark`, `Settle`, `Wrote`, `Disturb`, `Evaluated`, `lastWrite`, `Unsettled`,
`Rebased` and `clock` as whole words finds nothing.

### Reads off a carrier

The read still happens at the argument that carries the value. In
`ClosingRoutedCalls.Evaluation` the emitted C# for `DefaultThenTouch` is, in
order: read `capture.Size` and store it in the cell, call `Carry`, read the
length of what it returned, call `Touch`, then call the member.

```csharp
int t28 = capture.Size;
global::RuntimeDependentValues.GridCell__1 t29 = default(global::RuntimeDependentValues.GridCell__1);
t29.__value_N = t28;
global::RuntimeDependentValues.CaptureSource t30 = capture;
int[] t31 = data;
int[] t32 = t30.Carry(t31);
int t26 = t32.Length;
global::RuntimeDependentValues.CaptureSource t33 = capture;
t33.Touch__15();
int result = global::RuntimeDependentValues.ClosingRoutedCalls.DefaultThenTouch__10(t29, t32, default(global::System.ValueTuple), t26);
```

What the port adds is that the length is read from the copy taken at that
input. `programs/CarrierThenWrite` holds the case: the carrier is a local, a
field or a parameter, and the next argument replaces it with a shorter
array. Both pipelines print 1516 three times, the length of the array that
was passed. `ACarrierNamedByALocalIsReadFromTheCopyTakenThereBeforeTheNextArgumentRuns`
holds the steps at Tier 1.

### Copies at calls for owned values

Nothing was extended. The rule is the order branch's: a compiler-inserted
copy of an owned class with no base, a derived clone, only primitive
instance fields and no release duty. The construction branch makes owned
types ordinary declarations, so the rule now meets programs neither branch
could emit. `programs/CopiesAtCalls` holds the four that work, and
`programs/CopyOfNestedOwned` one that is refused.

| Shape | Order branch alone | Construction branch alone | Merged |
| --- | --- | --- | --- |
| A flat copy inside a constructor that owes a slot (`Take(box, Bump(box))` in `Holder`) | `release: cleanup synthesized from storage` | `expression: CloneExpression` | Works. The copy is made at the transfer, after `Bump`, inside the region that ends the slot on failure. |
| A flat copy handed to the constructor of an owned class that keeps it (`new Crate(box, Bump(box))`) | `owned type on Crate` | `expression: CloneExpression` | Works. |
| A copy of an owned class with primitive fields and a declared `Drop` | Works | `expression: CloneExpression` | Works. |
| An owned struct lent and handed on to an owned parameter | `owned type on Vec2` | Works | Works. The binder inserts no copy step. |
| A copy of an owned class that holds an owned class | `owned type on Car` | `expression: CloneExpression` | Refused: `copy into an owned parameter with nontrivial storage`. |
| A copy of a closed generic owned class, with or without a run-time slot | — | — | Refused with the same name. |
| A copy outside a call (`owned var mine = box;`) | `expression: CloneExpression` | The same | The same. |

All working rows print the same as standard.

### One thing the merge broke

`Session(int only) : this(only, 0)` was refused after the first two merges:
`constructor delegation after other steps or inside a guarded region`. With
reads fixed as they happen, `only` is copied into a temporary before the
delegation, so the delegation was no longer the first step. The copy is
right and stays in the steps. Stage 8 now names such reads in the
delegation: when every step before a delegation is a single-use temporary
that reads a parameter or a literal and is named in it, nothing runs
between the reads and the delegation, so they move into it. Anything else
before a delegation is refused as before. This is the one place I changed a
stage's behaviour. `ParameterReadsDirectlyBeforeADelegationAreNamedInIt`
holds both halves.

### A defect of the run-time values branch the census showed

The first census on the merged branch had one body rejected by the check:
`ClosingOperations.OwnSlot()`, rule 4, `an argument in Declare of t5
mentions the open type Array<Int32, N>`. The MIST-4587 compiler rejects the
same body. `LowerGroup` passed the arguments of a method group at the
callee's declared parameter types, which are open on a generic owner. It
now passes them at the closed types of the function. The body lowers.
`AMethodGroupPassesItsArgumentsAtTheClosedParameterTypes` holds it.

### One STAGES.md

The three contract-change sections are gone and their content sits in the
contract it changes. Each contract is stated once. Two things follow for
the reports above, which are kept as written: the MIST-4587 and MIST-4589
reports link to headings in `STAGES.md` that no longer exist, and the
MIST-4588 report names a section "Contract changes in MIST-4588" that is
now part of stage 1, stage 3, the check and stages 7 and 8.

Statements that were corrected while folding:

* "Order" described `Settle`. It now describes `Snapshot`.
* Stage 6 listed its refusals without the two the run-time values branch
  added (a reference local alive across a wait, a reference signature on a
  member that waits).
* "A caught function that waits is refused" stood under stages 5, 7 and 9.
  Stage 3 refuses it.
* Stage 8's delegation rule includes the hosting described above.

### Size

Lines count as before, one more than `wc -l` per file. Added and deleted are
`git diff --numstat 6aa37229a`. The stage 2 count now includes
`ValueClosings.cs`, stage 3 the four new `BodyLowering` files and stage 7
`TreeBuilder.Attempts.cs`.

| Stage | Files | Lines now | Added | Deleted |
| --- | ---: | ---: | ---: | ---: |
| 1. Analysis hand-off | 1 | 98 | 26 | 3 |
| 2. Closed declarations | 5 | 828 | 173 | 16 |
| 3. Body steps | 28 | 4,801 | 851 | 299 |
| 4. Wait propagation | 1 | 185 | 0 | 0 |
| 5. Representation | 4 | 372 | 53 | 4 |
| 6. Wait safety | 1 | 198 | 6 | 1 |
| 7. Tree, builder and walk | 5 | 481 | 82 | 10 |
| 8. Tree cleanup | 1 | 207 | 41 | 3 |
| 9. Names and printing | 1 | 345 | 26 | 6 |
| **Stages 1–9** | **47** | **7,515** | **1,258** | **342** |
| The check (`BodyCheck`, `BodyShape`, `BodyPaths` in three files) | 5 | 1,684 | 22 | 4 |
| Release duties (`ReleaseDuties`) | 1 | 348 | 104 | 3 |
| Census | 4 | 453 | 3 | 8 |

Stages 1–9 grew by 916 lines for three hard cases, 14% of what was there.
Stage 3 took 552 of them. Stages 4 and 6 are all but untouched. Tests add
835 lines in seven files: `ConstructionTests` (292), `OperandOrderTests`
(293), `RuntimeValueTests` (198), `TreeCleanupTests` (35) and three small
changes.

Emitted C#, counted over `.cs` files from `mist run --output`. "Standard,
own" is what standard writes for the program's own declarations: the files
outside `Standard/` and outside its top-level support files. "Before" is
what the branch that added the program wrote, or `6aa37229a` for the nine
earlier programs.

| Program | Staged | Staged before | Standard, own | Standard, all |
| --- | ---: | ---: | ---: | ---: |
| `HelloMist` | 316 | 252 | 189 | 2,223 |
| `GenericOptionals` | 178 | 160 | 108 | 2,232 |
| `AsyncDropChaining` | 226 | 217 | 222 | 2,254 |
| `StructInheritance` | 398 | 391 | 399 | 2,694 |
| `AbstractTypes` | 229 | 219 | 214 | 2,246 |
| `InheritedDefault` | 83 | 83 | 120 | 2,152 |
| `ChosenPlaceAcrossWait` | 68 | 64 | 104 | 2,136 |
| `PlacesAcrossWaits` | 55 | 53 | 79 | 2,111 |
| `CleanupThatWaits` | 89 | 82 | 86 | 2,118 |
| `ClosingRoutedCalls` | 706 | 589 | 444 | 3,563 |
| `SessionFromStorage` | 221 | 214 | 132 | 2,164 |
| `ConstructionStates` | 424 | 419 | 285 | 3,451 |
| `OwnedTypes` | 224 | 211 | 179 | 2,211 |
| `DropSemanticsSections` | 538 | 516 | 422 | 2,770 |
| `ConstructorThatThrows` | 122 | 118 | 87 | 2,119 |
| `L00` | 130 | 130 | 65 | 2,097 |
| `L01` | 112 | 112 | 115 | 2,220 |
| `L02` | 65 | 65 | 68 | 2,100 |
| `L03` | 205 | 205 | 73 | 2,105 |
| `L05` | 252 | 252 | 105 | 2,137 |
| `L06` | 144 | 144 | 71 | 2,103 |
| `CopiesAtCalls` | 230 | – | 203 | 2,235 |
| `CarrierThenWrite` | 82 | – | 73 | 2,109 |

The nine earlier programs match what the order branch already wrote for
them, line for line in count. The growth against "before" is the cost of
reads fixed as they happen: each named local read as an input is a
statement of its own, and stage 8 folds only a single-use temporary that
sits directly before its consumer.

### Census

`CENSUS.md` has the numbers and the blocker table beside the previous ones.
In short: 1,491 of 2,148 reached bodies lower (1,294 of 2,094 before),
3,486 of 10,436 statements (2,818 of 10,300), the check accepts every
lowered body, nothing crashed, and declaration refusals fell from 542 to
344. No body that lowered before the merges or on any of the three branches
is refused now. Ten bodies lower only on the merged branch.

### What got worse

* **More C# per program.** `ClosingRoutedCalls` grew from 589 to 706 lines
  and `HelloMist` from 252 to 316. The output is unchanged.
* **Refined types lower as their base type everywhere**, not only where the
  run-time values program needs it. I checked the two ways that could go
  wrong: a cast to a refinement that is not proven is refused by analysis
  (MIST0272) on both pipelines, and a pattern that tests a refinement is
  refused by name under staged. I did not examine every place a refinement
  can carry a run-time test.
* **The check and the duties agree where the duties are wrong.** That is
  the weakness the MIST-4588 report named. Nothing in this task narrows it.
* Nothing in the output of the 21 running programs changed against what
  each branch printed.

### What I did not get to

* The duties of a constructor chain clause are still not packaged, so a
  chain with a computed argument is still refused in stage 8, and one that
  also hands a parameter on in stage 3.
* Stage 8 still folds only an adjacent single-use temporary. The snapshot
  copies would mostly fold with a rule that looks further back, and that
  rule needs to know which steps between can write the local. I left it.
* Loans are still read twice (stage 3 and the duties).
* I did not measure what the check or the extra temporaries cost in compile
  time. The census over `AllFeaturesV2` takes about 12 seconds.
* `CHECK.md` is still the MIST-4582 report as written.
* A carrier that reaches its parameter through an inserted copy is not
  recognized as the carrier: its slot would be evaluated from the capture's
  own expression, before the ordinary arguments. I saw it only by reading
  `CarrierIndex`. No program I could write reaches it, because the one copy
  that is admitted is of a class with no type arguments.

### Defects seen in the old emitter

None new. The six order programs still show the ones MIST-4557 recorded,
and `ConstructorThatThrows` the one MIST-4588 recorded.

### Verification for MIST-4590

macOS arm64, SDK `10.0.113` selected by a `global.json` outside the
worktree. Builds, tests and program runs used `taskpolicy -a`. Program runs
and tests had `DOTNET_ROLL_FORWARD=Major` set, because only runtime 10.0.13
is installed here.

* `mist run <program> --quiet` under both selectors exited 0 with empty
  stderr and `cmp` matched for `HelloMist` (31 lines, 459 bytes),
  `GenericOptionals` (11, 209), `AsyncDropChaining` (43, 1,479),
  `StructInheritance` (40, 1,086), `AbstractTypes` (23, 634),
  `InheritedDefault` (2, 46), `ChosenPlaceAcrossWait` (4, 59),
  `PlacesAcrossWaits` (4, 64), `CleanupThatWaits` (11, 230),
  `ClosingRoutedCalls` (16, 974), `SessionFromStorage` (24, 703),
  `ConstructionStates` (40, 929), `OwnedTypes` (15, 398),
  `DropSemanticsSections` (47, 1,592), `CopiesAtCalls` (11, 315) and
  `CarrierThenWrite` (3, 127).
* `L00`, `L01`, `L02`, `L03`, `L05` and `L06` under staged print the
  Expected column: every label reads `read before`, `threw: True` with no
  `bump ran`, `N 1, matched True` or `one, reads 1`. The staged output is
  byte for byte what the MIST-4589 compiler prints, and so is the standard
  output.
* `ConstructorThatThrows` exits 134 on both. `diff` shows the one added
  line, `Handle(60).Drop() called`.
* Staged printed one `MIST0736` each and no output for
  `StructMemberThatWaits` (`a struct's own storage used by its member that
  waits (AddSlow)`), `WaitInGetter` (`wait in a getter (Current)`),
  `WaitingFunctionToSuppliedCode` (`a function value that waits handed to
  supplied code (For)`) and `CopyOfNestedOwned` (`copy into an owned
  parameter with nontrivial storage`).
* The check: every staged build above went through `BodyCheck.Lower` with
  no `MIST0423`. In census mode the 24 programs of the brief lower 242
  bodies, the two new running programs 28, and none is rejected. The census
  over `AllFeaturesV2` has 1,491 lowered bodies and none rejected.
* Standard `AllFeaturesV2` exited 0 with empty stderr and matched
  `samples/__baselines__/AllFeaturesV2.out`, 3,863 lines and 112,314 bytes.
* `dotnet build Mist.slnx` reported zero warnings and zero errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0.
* `dotnet test Mist.slnx` passed all 39,481 cases in four assemblies
  (38,167, 935, 333 and 46).
* Five new tests, all Tier 1 with hand-built input: one in
  `TreeCleanupTests`, two in `OperandOrderTests` (a tuple literal, a
  by-reference argument) and two in `RuntimeValueTests` (the carrier, the
  method group). No new test compiles a program.
* A search of `Source/Mist/Lowering`, the staged backend folder and the two
  staged driver files found neither old emitter namespace and no
  `ThreadStatic`. `Source/Mist/Lowering` names nothing from `Mist.Backends`
  and has no C# wording. The static fields are the same four immutable ones
  as before: two sets in `TypeClasses`, the array of exits in `BodyPaths`
  and the task type name in stage 5. None of the three branches added one.

## MIST-4591 — Folding temporaries in stage 8

For the 23 programs that ran at `bd1cb549a`, staged C# fell from **5,097
lines to 3,811**. Standard emits **3,843** for their own declarations.
The number of temporary declarations fell from **1,288 to 430**. All 23
programs kept their stdout and exit status. The three new programs gave
the same answers with folding on, with it off and with standard. No
stopping result occurred.

### The rule and its home

[`TemporaryFolding.cs`](../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Cleanup/TemporaryFolding.cs)
in stage 8 decides every substitution, including constructor arguments.
Keep a binding unless it has one eager value use in the same block and its
initializer can move past **both** the intervening statements **and** the
earlier inputs of that consumer. Try inputs right to left, so a later call
can move into its argument before we try moving an earlier read. The
result still evaluates left to right.

* Literals, defaults, type names and a single-use value temporary are fixed
  inputs. A computation can move past them. A plain read can also pass
  another plain read, an empty declaration or a simple store of a fixed
  value or read to a different by-value local.
* Everything else imposes order. This includes calls through any target,
  getters, element access, arithmetic that could throw and waits. The rule
  assumes any call could invoke a closure or write through a reference. It
  needs no catalogue of functions or aliases.
* Count uses across the whole method, including nested functions. Never
  move into a deferred, repeated or conditional use, or substitute a value
  for a place. Two branches that do nothing except store to the same
  `bool`, `int` or `string` temporary can form one lazy initializer.
  The test runs once and only the chosen arm runs. Its result goes through
  the same single-use rule.

This is the first stage with both the final evaluation order and the C#
storage and syntax to prove a substitution legal. In particular, replacing
a copy of a struct with the original as a receiver could mutate the
original. Stage 7 carries stage 5's storage answer on the local. Stage 8
keeps that copy. Stage 9 prints the tree. Lowering still fixes every read.

In `HelloMist.Factorial`, the old cleanup left four lines for the recursive case.

```csharp
int t3 = n;
int t4 = n;
int t6 = global::HelloMist.Program.Factorial((t4 - 1));
return (t3 * t6);
```

The same reads and call now appear in order on one line.

```csharp
return (n * global::HelloMist.Program.Factorial((n - 1)));
```

### Measurements

I ran `mist run <path> --quiet --pipeline <selector> --output <fresh-dir>`
on the five samples and every project under `programs/`. Before uses the
stage 8 code at `bd1cb549a`, including its adjacent folds. After uses
`d6e823ae8`. I counted physical lines in all staged `.cs` files and, for
standard, the program subdirectories excluding `Standard/` and top-level
support files. The temporary columns count declarations named `tN` or
`refN`, including uninitialized bindings and name suffixes. None of the inputs declares
such names. Ownership flags and loop counters have their own local kinds.
The last four rows emitted no staged files.

| Program | Standard own lines | Before lines | Before temps | After lines | After temps |
| --- | ---: | ---: | ---: | ---: | ---: |
| `HelloMist` | 189 | 316 | 88 | 196 | 22 |
| `GenericOptionals` | 108 | 178 | 45 | 102 | 9 |
| `AsyncDropChaining` | 222 | 226 | 27 | 204 | 5 |
| `StructInheritance` | 399 | 398 | 161 | 273 | 36 |
| `AbstractTypes` | 214 | 229 | 27 | 204 | 2 |
| `InheritedDefault` | 120 | 83 | 6 | 80 | 3 |
| `ChosenPlaceAcrossWait` | 104 | 68 | 19 | 56 | 7 |
| `PlacesAcrossWaits` | 79 | 55 | 19 | 44 | 8 |
| `CleanupThatWaits` | 86 | 89 | 18 | 76 | 5 |
| `ClosingRoutedCalls` | 444 | 706 | 387 | 470 | 168 |
| `SessionFromStorage` | 132 | 221 | 37 | 196 | 12 |
| `ConstructionStates` | 285 | 424 | 53 | 404 | 33 |
| `OwnedTypes` | 179 | 224 | 44 | 192 | 12 |
| `DropSemanticsSections` | 422 | 538 | 98 | 456 | 16 |
| `ConstructorThatThrows` | 87 | 122 | 15 | 113 | 6 |
| `L00` | 65 | 130 | 21 | 53 | 6 |
| `L01` | 115 | 112 | 23 | 98 | 9 |
| `L02` | 68 | 65 | 18 | 54 | 7 |
| `L03` | 73 | 205 | 38 | 67 | 9 |
| `L05` | 105 | 252 | 44 | 151 | 19 |
| `L06` | 71 | 144 | 24 | 57 | 7 |
| `CopiesAtCalls` | 203 | 230 | 49 | 192 | 11 |
| `CarrierThenWrite` | 73 | 82 | 27 | 73 | 18 |
| `StoreInArgument` | 26 | 23 | 8 | 16 | 1 |
| `ReferenceInArgument` | 36 | 36 | 12 | 26 | 2 |
| `CaptureInArgument` | 36 | 38 | 14 | 26 | 2 |
| `StructMemberThatWaits` | 81 | 0 | 0 | 0 | 0 |
| `WaitInGetter` | 42 | 0 | 0 | 0 | 0 |
| `WaitingFunctionToSuppliedCode` | 33 | 0 | 0 | 0 | 0 |
| `CopyOfNestedOwned` | 70 | 0 | 0 | 0 | 0 |

Across all 26 that ran, the totals are 5,194 to 3,879 lines and 1,322 to
435 temporaries, against 3,941 standard lines. Some expressions got wider.
Across the 99 files, lines longer than 140 characters after stripping
indentation rose from three to nine. The longest grew from 230 characters
to 249. I did not add line wrapping.

### Reads on either side of a write

`Combine` puts the first read in the hundreds digit, the middle argument in
the tens digit and the final read in the units digit. Every row starts with
`x = 1` and changes it to 2. In the last two programs a second invocation
saves the result of the middle argument and prints it again. The reuse
requires the call to stay separate, so moving the first read past it would
give 232 or 242.

For the **Off** column I built a scratch CLI at `ecc90860d` with the tree passed
directly from `TreeBuilder.Build` to `SourcePrinter.Print` in
`StagedEmission.Emit`. These three programs need no other stage 8
legalization. I restored the driver before building the new rule. Each
column lists the lines in order. All runs exited 0 with empty stderr.

| Program | Off | Before | After | Standard |
| --- | --- | --- | --- | --- |
| `StoreInArgument` | 122 | 122 | 122 | 122 |
| `ReferenceInArgument` | 132, 132, 3 | 132, 132, 3 | 132, 132, 3 | 132, 132, 3 |
| `CaptureInArgument` | 142, 142, 4 | 142, 142, 4 | 142, 142, 4 | 142, 142, 4 |

The direct store keeps the first snapshot.

```csharp
int t1 = x;
x = 2;
Console.WriteLine(global::StoreInArgument.Program.Combine(t1, 2, x));
```

A reference call can nest when the order is already right. With reuse the
same rule keeps both the snapshot and the call.

```csharp
Console.WriteLine(global::ReferenceInArgument.Program.Combine(x, global::ReferenceInArgument.Program.Change(ref x), x));
x = 1;
int saved = 0;
int t5 = x;
int t6 = global::ReferenceInArgument.Program.Change(ref x);
saved = t6;
Console.WriteLine(global::ReferenceInArgument.Program.Combine(t5, t6, x));
```

A function that captures `x` follows the same rule.

```csharp
Console.WriteLine(global::CaptureInArgument.Program.Combine(x, change(), x));
x = 1;
int saved = 0;
int t6 = x;
int t8 = change();
saved = t8;
Console.WriteLine(global::CaptureInArgument.Program.Combine(t6, t8, x));
```

### What stays separate

**An earlier input can do work.** In `L02` the getter runs before the
copy, although the copy is the first argument. Inlining the test into the
second argument would reverse them. The snapshot also stays because the
getter could run code.

```csharp
global::L02.Box t1 = box;
bool t4 = (box.Next == 1);
return global::L02.Program.Keep(t1.Copy__2(), t4);
```

**Repeated uses and control flow.** The array in `HelloMist.Sum` is used
twice. Its length is read once before the loop. Nesting it in the test
would repeat that read.

```csharp
int[] t1 = numbers;
int t2 = t1.Length;
int index = 0;
while ((index < t2))
```

**Storage and waits.** `ClosingRoutedCalls` keeps a reference binding and
the carrier used for its length and the later call. The rule leaves
reference arguments intact, including the operands that name their
locations. It keeps wait results separate to preserve the lifetimes checked by
stage 6. It also keeps stack-only values, array allocations and lambdas
bound so storage and target typing stay explicit. It leaves literal, default and constant arithmetic
initializers alone in ordinary expressions to avoid changing C# constant
evaluation or overload selection.

```csharp
ref int ref18 = ref t19.ValuePlace();
int[] t22 = source.Carry(data);
int t17 = t22.Length;
global::RuntimeDependentValues.ClosingRoutedCalls.Change__6(ref ref18, t22, t17);
```

**Limits of the size comparison.** `ConstructionStates` still has 404
lines against 285 and `SessionFromStorage` has 196 against 132. The latter
has only 12 temporaries left. Guarded releases and nested cleanup remain
explicit. In `L05` the shared observation needs storage across arms and the
branch also sets a flag. A single conditional value cannot express both
stores under this rule.

```csharp
int t3 = default(int);
bool t4 = false;
if ((!t4))
{
    t3 = t1.Next;
    t4 = true;
}
```

### Stopping results

1. **Source-specific safety rule — no.** The new pass matches C# tree
   values, statements and storage. A search of the source additions for
   `Origin`, `Bound` and `ProgramModel` found no matches. The same movement
   check handles all three writes above.
2. **Unsafe default — no observed counterexample.** Every original stdout
   and status matched before and after. The new programs matched with
   stage 8 bypassed. The reversed-call and live-prefix unit cases also
   exercise a use where adjacency alone would give a wrong answer.
3. **Length requires unproved movement — no.** The original set is within
   1% of standard in total. The three examples in the brief reached 196
   vs 189, 470 vs 444 and 67 vs 73. The outliers above show the limits of
   that aggregate.
4. **More than one folding decision — no.** `TemporaryFolding` owns the
   movement proof and the conditional rewrite. The separate `Hosted` and
   `Substitute` paths are gone. Delegation still accepts only parameter
   reads and literals as substitutions. A computed prelude still refuses.

### Size by stage

`git diff --numstat bd1cb549a` for production source. Stage 7 includes the
tree data and walk. The check, release duties, census and driver are unchanged.

| Stage | Added | Deleted |
| --- | ---: | ---: |
| 1. Analysis hand-off | 0 | 0 |
| 2. Closed declarations | 0 | 0 |
| 3. Body steps | 0 | 0 |
| 4. Wait propagation | 0 | 0 |
| 5. Representation | 0 | 0 |
| 6. Wait safety | 0 | 0 |
| 7. Tree, builder and walk | 8 | 1 |
| 8. Tree cleanup and folding | 274 | 75 |
| 9. Names and printing | 3 | 0 |
| **Total** | **285** | **76** |

### Verification

I used macOS arm64, SDK `10.0.113` and `taskpolicy -a` for builds, tests and
runs. The runs and ledger used `DOTNET_ROLL_FORWARD=Major` and
`DOTNET_USE_POLLING_FILE_WATCHER=1`.

* All sixteen original matches to standard were byte-identical across
  selectors, before and after. They are the first fourteen rows and
  `CopiesAtCalls` and `CarrierThenWrite`. Each exited 0 with empty stderr.
* The six order programs exited 0 and retained every line from the Expected
  column of [RESULTS.md](programs/RESULTS.md), as detailed below.
* `ConstructorThatThrows` exited 134 on both selectors. Staged retained
  standard's nine lines followed by `  Handle(60).Drop() called`.
* The four refusals exited 1 with empty stdout and the same single
  `MIST0736` on stderr as before. In table order the constructs were
  `a struct's own storage used by its member that waits (AddSlow)`,
  `wait in a getter (Current)`, `a function value that waits handed to
  supplied code (For)` and `copy into an owned parameter with nontrivial storage`.
* `CloseDeclarations.Build` passes each body to `BodyCheck.Lower`.
  Across the 30 projects the census counted 281 lowered bodies, one
  refused (`CopyOfNestedOwned.Program.Lend`), zero rejected and zero
  crashed. Separately, the composed `AllFeaturesV2` census counted 1,491
  lowered and 657 refused, zero rejected or crashed. The census ends
  before emission.
* Standard `AllFeaturesV2` exited 0 with empty stderr. `cmp` matched
  `samples/__baselines__/AllFeaturesV2.out` byte for byte, 3,863 lines
  and 112,314 bytes.
* The 30 new Tier 1 cases in `TemporaryFoldingTests` call
  `TreeCleanup.Clean` on hand-built trees. They cover both directions of
  movement across live reads, simple stores, potential aliases and
  ordered computations, plus conditional evaluation, multiple uses,
  addressability, binding types, waits, repeated and deferred use.
  No new test compiles a program.
* Searches of `Source/Mist/Lowering`, the staged backend and staged driver
  files found neither old backend namespace nor `ThreadStatic`. Lowering
  had no matches for `Mist.Backends`, `CSharp` or `C#`. No mutable static
  state was added. The standard emitter and whole-program gate are unchanged.
* On `60491d126`, `dotnet build Mist.slnx` produced zero warnings and
  zero errors, `dotnet format Mist.slnx --verify-no-changes` exited 0 and
  `dotnet test Mist.slnx` passed all 39,511 cases across the four
  assemblies (38,197, 935, 333 and 46). The full ledger run was
  `TestResults/ledger/20261226-182146-4-g6Nvmi/`.

### Order results and existing standard differences

No new standard defect appeared. Each row records the staged observations
before and after and the previously reported difference on standard.

| Program | Staged | Standard difference |
| --- | --- | --- |
| L00 | Both reads before | Conversion reads after. |
| L01 | Both threw True, no bump | The default case prints `bump ran`. |
| L02 | Both `N 1, matched True` | The property pattern prints `N 0, matched True`. |
| L03 | All three reads before | Interpolation and concatenation read after. |
| L05 | Both switches `one, reads 1`, both tuple reads before | The abstract tuple reads after. |
| L06 | Both reads before | The list pattern reads after. |
| ConstructorThatThrows | The first handle drops on failure | The last drop line is missing. |

## MIST-4592 — Deciding for every kind of read whether it is fixed when it happens

`FoldStructSelfArgument` now prints `direct: 45` and `saved: 56` under
`--pipeline staged`, the same as standard. The decision is total: `Reads`
holds one answer per kind of operand and local, `Snapshot` asks it, and a
kind that is not listed stops the lowering. Four reads were wrong at
`4ced0b56f` and are fixed. Four constructs that gave wrong output or C#
that did not compile are now refused by name. Every other program and
sample prints what it printed before. No stopping result occurred.

### The table

The table is in [`STAGES.md`](STAGES.md) under stage 3, and
[`Reads.cs`](../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Facts/LoweredReads.cs) is its only home in
the code. The answer comes from the kind of the operand, the kind of the
local and the local's `Passing`.

| Read | Answer | At `4ced0b56f` |
| --- | --- | --- |
| `Constant` | Fixed | Same. |
| Receiver of a class | Fixed | Same. |
| Receiver of a struct | Copied | **Taken as fixed.** |
| Parameter | Copied | Same. |
| Value parameter (a run-time value for a type argument) | Fixed | Copied, as a parameter. It had no kind of its own. |
| Declared local, counter | Copied | Same. |
| Ownership flag | Copied | Taken as fixed by fall-through. The one read, in a swap, made its own copy. |
| Temporary held by value | Fixed | Same. |
| Temporary that is a reference | Copied | Taken as fixed by fall-through. I found no lowering that reads one as a value. |
| `LocalPlace`, `StaticPlace`, `ChosenPlace` | Place | Same. |
| `MemberPlace`, `PayloadPlace` | Place, holder settled | Same. |
| `ElementPlace` | Place, array then index settled | Unchanged by `Snapshot`. Every maker settled both parts itself. |

The old `Snapshot` ended in `_ => value`, so the receiver, an ownership
flag, an element place and any kind added later were all "fixed" without
anyone saying so. That arm is gone. `Reads.Of` and `Reads.Settle` throw
for an operand, a local kind or a place they do not list.

Two answers rest on a rule that nothing stores to the local. The check now
holds it: under rule 2 a `Store`, or an argument passed by reference or as
an output, that names a local whose reads are fixed is a finding. The
check exempts temporaries, because the steps that make a joined temporary
store to it. So the temporary row rests on reading the lowering, not on the
check.

### What the table showed to be wrong

Base is the compiler at `4ced0b56f`. Each program is under `programs/`.

| Read | Program | Base staged | Now |
| --- | --- | --- | --- |
| A struct's `this` as an argument, a tuple element, twice in one call, in a constructor, and ahead of `this = other` | `ReadStructSelf`, `FoldStructSelfArgument` | `55 5`, `66`, `66`, `666`, `88`: every read saw the later change | Same as standard: `45 5`, `56`, `56`, `566`, `58` |
| A struct's `this` as a switch subject whose guard changes a field | `ReadStructSelfSubject` | `right read after the guard` | `right read before the guard`, as standard |
| The holder of a swapped field, changed by the other side's index | `ReadSwapHolder` | `1 7 2`: the swap wrote to the new holder | `7 2 1`, as standard |
| An owned struct lent to a `borrowed` parameter | `ReadLentStruct` | C# error for `borrowed T`. Without that line, the callee changed a copy: `spun self: 1101`, `lent local: 111`, `spun local: 11 1` | Same as standard on all eleven lines |

* **A struct's `this`.** The receiver local of a class has `Passing`
  value. The receiver of anything else is a reference to the caller's
  storage, and `Reads` copies it like any other named storage. Of the
  cases the brief lists: a class is fixed, because Mist refuses an
  assignment to `this` in a class (MIST0210). A struct is copied. A
  constructor copies the fields as they stand, including before any is
  stored: a probe that reads `this` in the first statement of a
  constructor sees the default fields on both pipelines. An owned
  struct lent by reference is a place, below. A struct member that waits
  is still refused by stage 6, with the same message as before.
* **Swap.** `LowerSwap` took both places and then read them. The second
  place can run a call that changes the holder of the first. Both places
  are now settled before either read.
* **Lending.** A `borrowed` parameter of a mutable owned struct means the
  lender's storage. Stage 3 copied the struct into the call, so the callee
  changed a copy, and a later input that changed the lender was not seen.
  The parameter local is now a reference, and the argument is a place
  where it names storage of the parameter's type. A value that names no
  storage is bound to a temporary and the temporary is lent. `Passings.Of`
  is the one place that turns a parameter and its closed type into a
  passing. A `borrowed T` closed over a class is now an ordinary value
  parameter. Before, it was a reference parameter fed from a private copy.
  `ReleaseTests` held that answer and now holds the new one.
* **Value parameters.** Nothing was wrong. They were parameters by kind
  and so were copied. They have their own kind now, so the answer is
  stated: nothing can store to one.

Four constructs are refused by name, one MIST0736 each:

| Program | Base staged | Refusal |
| --- | --- | --- |
| `ReadSelfCaptured` | C# error: a lambda in a struct cannot use `this` | `a struct's own storage captured by a function value (Later)` |
| `ReadLentOptional` | Wrong output: `after: 1`, standard prints 11 | `parameter: an optional or a union of an owned struct lent as its lender's storage` |
| `ReadLentSlot` | Wrong output: `slot: 1101`, standard prints 1111 | `a parameter passed by reference on a slot of an abstract (Spin)` |
| `ReadReferenceSlot` | C# error: `ref` on one side of the slot only | `a parameter passed by reference on a slot of an abstract (Change)` |

The last was wrong before this task and has nothing to do with lending: a
slot has a signature and no body, and a signature does not carry how a
parameter is passed. I refused it in stage 2 because lending made the same
hole reachable from correct-looking code.

### Reads that never reach `Snapshot`

I read every use of an operand in `BodyLowering*.cs` that does not go
through `Snapshot`. `ReadOtherKinds` runs the five reads the brief names
that are not covered by an earlier program.

| Read | Finding |
| --- | --- |
| A struct value out of a field or an element | Fixed. The place is settled, then a `Read` binds the value to a temporary before the next input runs. `FoldStructFieldHolder`, `FoldStructElementIndex`. |
| A captured local | Copied. Inside the function it is a declared local like any other. `ReadOtherKinds` prints `captured: 4556`. |
| A loop variable and a `foreach` counter | Copied. A `for` variable is a declared local. The counter is read by the element read that directly follows, and by nothing a source expression can reach. `counter: 1`. |
| A pattern-bound local | Copied. It is a declared local. `bound: 45`. |
| A value parameter | Fixed, by its own row. `sized: 63`. |
| The one input of an operation, a `Return`, a `Branch` condition, the value of a `Store`, the last input of a compound assignment or an indexer | Not settled, and need not be: the step that uses it is the next step, so nothing runs between. |
| A struct's `this` | **Was not fixed.** Fixed above. |
| The two places of a swap | **Were not fixed.** Fixed above. |
| An owned struct lent to a parameter | **Was copied where its identity was needed.** Fixed above. |
| A struct's `this` inside a function value | Cannot be read at all. Refused above. |

### A newtype over a struct in stage 5

By reading: `Representation.Holds` asks `TypeClasses.Declaration`, which
answers a newtype with the `Newtype` itself, not the struct underneath.
The last arm would then answer `ByReference`, and the `Receiver` rule of
stage 8 would fold away the copy of a receiver. The same holds for an
enum.

By program: I could not make one reach stage 5. Six programs, with a
newtype over a struct as a local, a result, a list element, a tuple
element and a receiver, were all refused in stage 2 with
`declared operator on Score`, because a newtype's conversions have no
body. Stage 3 also refuses `type: newtype`. So the hazard is real in the
code and not reachable today. `Holds` now refuses a newtype and an enum by
name instead of answering, and a Tier 1 test holds that. Whoever admits
newtypes in stage 3 has to give stage 5 the answer first.

### Cost

Counted as in the MIST-4591 table: physical lines of all staged `.cs`
files, and declarations named `tN` or `refN`. My count of temporaries
differs from that table on four rows (for example `L05` 31 against 19),
so I ran base and new through the same script and report the difference.
Standard is the program's own files.

Of the 47 programs and samples that existed, 46 emit the same C# file
sizes as before. The totals went from 4,974 lines and 606 temporaries to
4,973 and 605.

| Program | Standard own lines | Before lines | Before temps | After lines | After temps |
| --- | ---: | ---: | ---: | ---: | ---: |
| `FoldStructSelfArgument` | 66 | 42 | 2 | 41 | 1 |
| The other 42 that run | | 4,932 | 604 | 4,932 | 604 |
| `ReadStructSelf` | 111 | 97 | 19 | 92 | 14 |
| `ReadStructSelfSubject` | 70 | 101 | 23 | 103 | 25 |
| `ReadSwapHolder` | 47 | 46 | 9 | 47 | 10 |
| `ReadLentStruct` | 131 | 121 | 16 | 128 | 23 |
| `ReadOtherKinds` | 101 | 85 | 6 | 85 | 6 |
| `ReadSelfCaptured` | 59 | 36 | 1 | 0 | 0 |
| `ReadLentOptional` | 68 | 51 | 5 | 0 | 0 |
| `ReadLentSlot` | 76 | 48 | 1 | 0 | 0 |
| `ReadReferenceSlot` | 49 | 34 | 0 | 0 | 0 |

The copy of `this` costs nothing where the read is used once. Stage 8
could not nest `this` at all, so `Join(this, Bump())` was emitted as
`int t1 = this.Bump(); return Join(this, t1);`, which is the defect. With
`this` allowed to nest like a plain read, stage 8 moves the copy back into
the argument and then the call after it:
`return Join(this, this.Bump());`. C# copies a struct argument when it
evaluates it, so the order is the lowered one. That is why
`ReadStructSelf` got shorter.

Copies stage 8 does not fold:

* **A copy of `this` used more than once**, such as a switch subject. It
  is needed when a guard runs between the reads. In
  `this is { Left: 4, Right: 5 }` nothing runs between and the copy is
  one extra line. Stage 3 may not look ahead to see that, and stage 8
  folds single uses only.
* **The holder of a swapped field.** It is read and then stored through.
* **A call after a lent place.** `Join(ref c, c.Bump())` stays as
  `int t7 = c.Bump();` before the call. The earlier input is a place, not
  a fixed input, and stage 8 does not move a call past one. Here the
  result would be the same.
* **A fresh value that is lent.** `Spin(ref t26)` needs storage to refer
  to.
* **The holder of a lent field.** `ref t18.Main` keeps the copy of
  `dash`, because a value cannot stand in for the holder of a place.

I did not weaken any copy to save a line.

### Stopping results

1. **A read that cannot be decided when it happens — no.** Every row uses
   the operand kind, the local kind and `Passing`. The switch subject is
   the case that looks like it needs to see ahead. It does not: the copy
   is made at the read and is right whether or not a guard follows.
2. **A list of kinds that is not closed — no.** The receiver was the
   candidate, since `this` in a class and in a struct are one source
   construct with two answers. `Passing` on the local tells them apart.
   A lent parameter is the same: the parameter and its closed type give
   the passing, and the read asks only the local.
3. **Copying wrong and not copying also wrong — no, with one near case.**
   For an owned struct lent to a parameter a copy is wrong and a late
   value read is wrong, and the third answer, a place, is right. Where
   the place cannot be expressed (an optional of an owned struct, a slot
   of an abstract, `this` in a function value) the construct is refused.

### What got worse

* **Five bodies of `AllFeaturesV2` that lowered are now refused**, all in
  `LendableComposites`: `Nudge`, `Pick`, `Read`, `Spin` and `Twice`, 13
  statements, each lending an optional or a union of an owned struct.
  The census went from 1,491 lowered and 657 refused to 1,486 and 662.
  `ReadLentOptional` shows the code they lowered to was wrong.
* **`ReadLentSlot` compiled and ran before**, with wrong output, and is
  refused now. So is any slot of an abstract with a reference parameter.
* **More temporaries where a copy is used more than once.** Two in
  `ReadStructSelfSubject` and one in `ReadSwapHolder`. `ReadLentStruct`
  has seven more than the C# that did not compile.

### Size by stage

`git diff --numstat 4ced0b56f` for production source.

| Stage | Added | Deleted |
| --- | ---: | ---: |
| 1. Analysis hand-off | 0 | 0 |
| 2. Closed declarations | 5 | 0 |
| 3. Body steps | 125 | 22 |
| The check | 13 | 0 |
| 4. Wait propagation | 0 | 0 |
| 5. Representation | 1 | 0 |
| 6. Wait safety | 0 | 0 |
| 7. Tree, builder and walk | 15 | 0 |
| 8. Tree cleanup and folding | 1 | 1 |
| 9. Names and printing | 0 | 0 |
| **Total** | **160** | **23** |

Stage 3 includes `Reads.cs` (77 lines) and `Passings` (14).

### Verification

macOS arm64, SDK `10.0.113`, `taskpolicy -a` for builds, tests and runs,
with `DOTNET_ROLL_FORWARD=Major` and `DOTNET_USE_POLLING_FILE_WATCHER=1`.

* `FoldStructSelfArgument` prints `direct: 45` and `saved: 56` on both
  selectors.
* I ran the other 41 programs that existed and the five samples on both
  selectors with the base compiler and the new one, and compared stdout,
  stderr and exit status: 282 files, one difference, which is the line
  above. The four refusals name the same constructs. `L00` to `L06` and
  `ConstructorThatThrows` differ from standard exactly as they did.
* The five new programs that run print the same as standard. The four
  refused ones give the single MIST0736 in the table.
* The check runs on every body through `BodyCheck.Lower`, unchanged. The
  census over the 51 programs and five samples counted 446 lowered bodies,
  three refused bodies and two refused slots, none rejected and none
  crashed. Over `AllFeaturesV2` it
  counted 1,486 lowered and 662 refused, none rejected and none crashed.
* Standard `AllFeaturesV2` exited 0 with empty stderr and matched
  `samples/__baselines__/AllFeaturesV2.out` byte for byte.
* Tier 1 tests on hand-built input: `ReadsTests` holds the answer for
  every row of the table and the three refusals to guess. `FixedReadTests`
  holds the receiver, the swap and the lending through the lowering.
  `BodyCheckStepKindTests` holds the new part of rule 2,
  `ClosedProgramTests` the slot refusal, `HeldStorageTests` the stage 5
  guard and the captured receiver, `TemporaryFoldingTests` the nesting of
  `this`, and `RuntimeValueTests` the value parameter. None compiles a
  program.
* Searches of `Source/Mist/Lowering`, the staged backend and the staged
  driver files found neither old backend namespace and no `ThreadStatic`.
  Lowering has no match for `Mist.Backends`, `CSharp` or `C#`. No mutable
  static state was added.
* `dotnet build Mist.slnx` gave zero warnings and zero errors,
  `dotnet format Mist.slnx --verify-no-changes` exited 0 and
  `dotnet test Mist.slnx` passed all 39,568 cases across the four
  assemblies (38,254, 935, 333 and 46).

No new defect of the standard emitter appeared.

### What I did not get to

* An optional or a union of an owned struct lent to a parameter. It needs
  a way to change the payload of an optional in place, which the storage
  stage 5 chose for an optional of a struct does not give.
* A slot of an abstract that takes a reference. `SignatureOnly` would
  have to carry the passing of each parameter.
* A function value in a struct member that reads `this`. Standard prints
  `captured: 55`, the value after the later change. I did not work out
  which copy that is.
* A rule in the check for temporaries. Today nothing proves that no step
  stores to a temporary after an operand has been handed out.
* The extra line where a copy of `this` is read several times and
  nothing runs between the reads.
* Compile time. I did not measure it.

## MIST-4593 — Lowering belongs to the C# emitter

The code at `be0fb6b9c` moves the first four stages and the check into
`Source/Mist/Backends/CSharpTranspiler/Staged/`. The only driver changes
are the new imports, the coordinator call and removal of the unused slot
refinements argument on the staged path. The standard emitter and analysis
are unchanged.

### Layout

Physical lines count the last line even in files without a trailing newline.
The two `Facts` rows are disjoint. Tests mirror the stage folders under
`Test/Mist.Tests/Backend/Staged/`. The shared `Helpers/LoweredSteps.cs`
printer stays with the other test helpers.

| Stage or shared code | Folder or file | C# files | Lines | Test tree files |
| --- | --- | ---: | ---: | ---: |
| 1 | `Requests` | 1 | 47 | 1 |
| 2 | `Declarations` | 2 | 442 | 3 |
| 3 | `Steps` | 19 | 3,927 | 9 |
| Check | `Check` | 5 | 1,664 | 2 |
| 4 | `Waits` | 1 | 70 | 1 |
| 5 | `Storage` including the C# vocabulary | 5 | 508 | 2 |
| 6 | `Safety` | 1 | 199 | 1 |
| 7 | `Tree` | 3 | 320 | 2 |
| 8 | `Cleanup` | 3 | 463 | 2 |
| 9 | `Printing` | 1 | 350 | 0 |
| Shared declaration and step types, traversal and census | `Data` | 19 | 1,404 | 0 |
| Door and answer contracts | `Facts` | 6 | 426 | 0 |
| Decisions owed to analysis | `Facts/Provisional` | 12 | 1,103 | 2 |
| Coordinator and test fixture | `StagedProgram.cs` and `TestRequests.cs` | 1 | 40 | 1 |
| Total | | 79 | 10,963 | 26 |

### What is behind the door

[FACTS.md](FACTS.md) records **91 questions**. **23** pass through from
analysis or its shared model helpers, **51** have provisional answers and
**17** are tangled in building or checking steps. The 23 include two
direct calls to helpers shared with analysis, `DropSynthesis.Droppable` and
`TaskResult.Dropped`. When an answer adds a decision to an analysis result,
the decision counts as provisional.

The table below gives each provisional answer’s method lines and the
extent of independent coverage in analysis. The IDs match the source
ranges, readers and named analysis implementations in [FACTS.md](FACTS.md).
The method spans total 769 lines. The rest of the 1,103 lines include
imports, declarations, shared helpers and projections of the plan.


| ID | Decision | Lines | Analysis coverage |
| --- | --- | ---: | --- |
| P01 | Inherited methods | 5 | Partial. SlotFillers.Answers treats slots, without this copy list. |
| P02 | Inherited slot precedence | 5 | Partial. DefaultSlots.Answering and SlotFillers.Answers consider competing answers. |
| P03 | Slot fillers and defaults | 64 | Partial. Rules/ConformanceAnalyzer.Fillers, ConformanceAnswers.Method and Property pick fillers. SlotFillers.Answers also enumerates method answers. The recursion and fallback live here. |
| P04 | Writer of inherited body | 11 | Partial. DefaultSlots.Answering and Rules/AbstractDefaultCallAnalyzer cover defaults, without the first concrete writer table. |
| P05 | Dispatch on receiver | 27 | Partial. BoundSlots.Rechosen, DefaultSlots.Answering and SlotFillers.Of consider possible dispatches. |
| P06 | Written passing mode | 9 | Partial. Ownership/UsesTable.Calling.cs reads modifiers for ownership. |
| P07 | Lending by location | 6 | Partial. Shared ProgramModel LendingConvention.ByLocation and Located. OwnedTypes and Flow/LentValues also consult lending rules. |
| P08 | Passing the settled operand | 5 | No equivalent on emitted places. ValueWrites.ThroughParameter checks writes. |
| P09 | Receiver by location | 4 | Partial. OwnedTypes.IsValueHolder, IsStructStorage and ValueWrites.By. |
| P10 | Read stability | 21 | Partial. OwnedTypes.ReadOf and ArrayRead concern stored reads. ValueWrites tracks mutation, without a total read table. |
| P11 | Place identity | 34 | Partial. FlowGraphBuilder.TargetParts and Ownership/UsesTable.Places.cs reason about target parts. |
| P12 | Direct storage | 13 | Partial. Rules/StorageClosing.Stored and ValueWrites examine storage. |
| P13 | Getter execution | 4 | Partial. ValueWrites.Accessed and PurityJudge.Reads.cs consider getter effects. |
| P14 | Property identity | 9 | No equivalent observation key found. |
| P15 | Repeated switch paths | 17 | No shared-read plan found. FlowGraphBuilder.Pattern visits patterns. |
| P16 | Run-time domain | 15 | Partial. Rules/ClosingDependencies and ClosingIdentity track uses and equivalence. |
| P17 | Dependent parameters | 4 | Partial. Rules/ClosingDependencies.Recorded inventories uses without a transport list. |
| P18 | Domain type | 4 | Shared model ConversionRelation.Unrefined. No separate analysis transport answer found. |
| P19 | Dependent fields | 5 | Partial. Rules/StorageClosing and ClosingDependencies track storage and dependencies. |
| P20 | Carrier argument | 13 | Partial. FlowGraphBuilder.Captured walks captures, without this settled argument index. |
| P21 | Length slot | 4 | Partial. Rules/RefinementAnalyzer.ReturnLengths.cs concerns length proofs. |
| P22 | Constant slot | 5 | Bound LiftedType in the model. No separate analysis storage selection found. |
| P23 | Direct conversion | 29 | Shared model ConversionRelation.Inherits and WidensNumerically. Rules/AssignabilityAnalyzer checks admissibility. |
| P24 | Optional and union routes | 37 | Partial. Rules/AssignabilityAnalyzer judges the conversion without these steps. |
| P25 | Closed type test | 10 | Partial. Rules/FactReading and FlowGraphBuilder.Pattern track tests without this specialization. |
| P26 | Function captures | 16 | Yes on bound locals. Captures.Outer and OwnNames cannot see introduced temporaries. |
| P27 | Throwing operations and stores | 15 | Yes on source expressions. LocalLifetimes.MayThrow and StatementExits.CanLeave use different inputs. |
| P28 | Loan scope | 12 | Partial. FreshReceivers.Within, LentValues.Once, Repeated, Initializing and InitializerReceivers. |
| P29 | Closed ownership | 11 | Partial. OwnedTypes.IsOwnedValue and LocalLifetimes.IsTracked. Includes optional payload treatment here. |
| P30 | Release discipline | 4 | Yes for discipline. OwnedTypes.DisciplineOf and LocalLifetimes.IsTracked. |
| P31 | Relevance | 4 | Yes for discipline. LocalLifetimes.IsRelevant also checks actual drop behavior. |
| P32 | Ending a result | 4 | Partial. PurityJudge.Ending and Flow/EndedValues track transitive effects and discards. |
| P33 | Declared drop | 6 | Yes. PurityJudge.Drops and Parameterless also select a member. |
| P34 | Cycles in yielded values | 19 | Partial. PurityJudge.Drops follows chains for effects. |
| P35 | Held parameters | 9 | Partial. LocalLifetimes.IsTracked and PurityJudge.ExitDrops classify parameters. |
| P36 | Parameter duty | 24 | Partial. LifetimePlan.ReleaseOf, Covers, Follows and Narrowed. Includes a relevant-value fallback. |
| P37 | Local duty | 12 | Partial. LifetimePlan.ReleaseOf and Narrowed, TaskHolders.Following and PurityJudge.ExitDrops. |
| P38 | Late initialization | 19 | Partial. LentValues.Within and LocalLifetimes determine loans and duties separately. |
| P39 | Synthesized ending | 4 | Partial. FlowGraphs.SynthesizesDrop and SlotFillers.HasSynthesizedDrop. Also excludes a declared drop here. |
| P40 | Storage duties | 46 | Partial. LifetimePlan.ReleaseOf, PurityJudge.DropStorage and FieldDrops, plus model InstanceStorage. |
| P41 | Constructor failure duties | 21 | Partial. LocalLifetimes.PlanConstruction, Rules/StorageDefaults and LifetimePlan cover construction and replacement. |
| P42 | Field state on entry | 6 | Partial. Rules/StorageDefaults.HasConstructorDefault and ChainLifetimes.Of. |
| P43 | Receiver writes | 15 | Partial. LocalLifetimes.PlanConstruction and ValueWrites.To. |
| P44 | Return handover | 4 | No equivalent constructor flag handover answer found. |
| P45 | Held operands | 4 | Partial. LifetimePlan.HoldsOperand and ReleaseOf plus Flow/HeldOperands. |
| P46 | Discarded results | 4 | Partial. LifetimePlan.EndsAtStatement and EndedValues.EndingAt, filtered by closed discipline. |
| P47 | Replacement duties | 4 | Partial. LifetimePlan.Replaces plus the closed discipline. |
| P48 | Lent temporary set | 44 | Partial. LentValues.Within and FreshReceivers.Within. Root enumeration is local. |
| P49 | Transitive waits | 89 | Partial. ReferenceReceivers.Suspends and Awaits, Refinements/ObjectMembers.Suspends and PatternSuspensions.AwaitingExits all cover narrower questions. |
| P50 | Waiting function | 4 | Partial. BlockingWaits.Within and ReferenceReceivers.Suspends. No closed function-type set found. |
| P51 | Suspending call | 9 | Partial. ReferenceReceivers.Awaits, BlockingWaits.InMember and PatternSuspensions.Conflicts. |

### Where the design meets the existing code

* `StagedProgram.cs` coordinates a loop. Stage 2 cannot discover every
  reachable declaration before stage 3 supplies the next body's references.
  `Declarations/CloseDeclarations.cs` takes callbacks and consumes checked
  results from prior iterations. No stage imports the implementation of a
  later stage. Shared types in `Data/` describe both sides of the callback.
* `Data/MemberTable.cs` and `Facts/Provisional/Dispatch.cs` still share
  closed keys and getter construction. The provisional dispatch code also
  records unsupported slots in the census. A language-level answer would
  identify declarations without depending on these representations.
* `Facts/Provisional/WaitGraph.cs`, `Reads.cs` and `StepEffects.cs` answer
  questions over generated steps and locals. Analysis would need to identify
  corresponding source operations, places, closures and calls. Merely moving
  those files would introduce a dependency on the backend.
* `Steps/BodyLowering.Calls.cs` still orders reads before transfers.
  `BodyLowering.Releases.cs` still nests holds and installs the replacement
  in cleanup. `BodyLowering.Patterns.cs` still decides when each guard runs.
  T01–T16 cover these and the other remaining step decisions. T17 records
  the exceptional edges in `Check/BodyPaths.Steps.cs`. Lowering and checking
  share release duties, so they can agree on a mistaken duty.
* `Steps/BodyLowering.Census.cs` uses the parent to choose which refused
  child to probe as a location. This applies only to collecting diagnostics
  after failure. That inspection never returns a body to the emitter.
* `Data/ValueClosings.cs` retains interning and field naming. `Data/TypeClasses.cs`
  retains the subset of copies that C# can implement with the generated
  memberwise method. Neither expands the set of supported programs.

### Verification

I compared `2fad689db` and `be0fb6b9c` on macOS with SDK `10.0.113`,
`taskpolicy -a`, `DOTNET_ROLL_FORWARD=Major` and
`DOTNET_USE_POLLING_FILE_WATCHER=1`.

* The staged runs covered all 51 projects under `programs/` and `HelloMist`,
  `GenericOptionals`, `AsyncDropChaining`, `StructInheritance` and
  `AbstractTypes`. All 56 stdout, stderr and exit status triples matched.
  All 146 emitted C# files matched by relative path and bytes (187,535 bytes).
  There were 47 exits of 0. `ConstructorThatThrows` printed
  `Handle(60).Drop() called` before its expected exit 134.
* The same eight projects exited 1 with one identical MIST0736 each and
  no C# files. They were `CopyOfNestedOwned`, `ReadLentOptional`,
  `ReadLentSlot`, `ReadReferenceSlot`, `ReadSelfCaptured`,
  `StructMemberThatWaits`, `WaitInGetter` and `WaitingFunctionToSuppliedCode`.
* The `AllFeaturesV2` census TSV and `measure.py` output matched byte for
  byte. Both lowered 1,486 of 2,148 bodies and 3,473 of 10,436 statements.
  Both refused 662 bodies, rejected none, crashed on none and marked 35
  members as waiting. This measures stages 1–4 only.
* Standard `AllFeaturesV2` exited 0 with empty stderr. All 112,314 stdout
  bytes matched `samples/__baselines__/AllFeaturesV2.out`.
* Searches found zero old emitter imports, thread-static fields or imports
  of analysis outside `Facts/` in the staged tree. The four static fields
  are immutable. Only the door imports `Facts.Provisional` in production.
* `dotnet build Mist.slnx` gave zero warnings and zero errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0. The full ledger
  run of `dotnet test Mist.slnx` passed 39,568 cases, including the 265
  moved staged cases (249 Tier 1 and 16 Tier 2). No new system tests.
  The run is `TestResults/ledger/20261227-022202-1-s6JunR/`.

## MIST-4596 — Members and arguments on flow steps

[CONTENT.md](facts/CONTENT.md) went to the working branch first in
`99e8f5e75`. The comparison starts at `1b527b013`. The 91 rows in
[FACTS.md](FACTS.md) keep their original IDs.

| Source of the answer | Count | IDs or scope |
| --- | ---: | --- |
| Flow content and its shared selectors | 14 | A23, P05–P09, P12–P15, P20, P33, T03, T10 |
| Other existing analysis and model providers | 22 | A01–A22 |
| Provisional inside the facts interface | 40 | Remaining P rows |
| Tangled in step-building or checking | 15 | Remaining T rows |

Two of 17 order questions moved in full. T03 covers the call sequence
and T10 the demand for pattern reads. T06 still includes dependent
initialization beyond the call. The part of places needed here is the
storage endpoint, receiver, index and lending identity. General place
acquisition, writes and exchange remain separate work, as do ownership
obligations, slot tables, wait propagation and rule verdicts. A recorded
edge need not be representable by the current staged subset.

Git counts 1,071 lines added and one removed under `ProgramAnalysis`.
The staged tree loses 416 lines and gains 399, a net decrease of 17.
Of the removals, 154 are in `Facts/Provisional`. The separate passing,
member-read and switch-read implementations are gone. The facts
interface adapts the same selectors for declarations and checks.

### Reading a body

`step.Content(view)` uses a `FlowContent` for one graph and substitution.
An open reading uses the identity substitution. Another reading indexes
the same graph and nested graphs, caching its own answers by node, step
kind and variable. Associated sites such as a constructor clause use
the same description. The cache holds local effects. Edges and steps
still give path and occurrence. `BodyRequest.Content` exposes the staged
projection. Analysis receives no method key or copy queue.

A binding preserves the actual, formal, declared ordinal, pack position,
target, marker and effective mode. Reverse lookup accepts the selected
formal and its source declaration. A fixed suffix counts from the end.
Closing a forwarded pack can give zero transfers or several from one
read. Substituting an owned struct can turn an open loan into a location.
The constrained receiver keeps the selected slot alongside a known
implementation. A constructor constraint uses its bound signature.

### Order within one node

The design counts eight families of local ordering in the inventories.
The graph already orders children and separates conditional paths. A
call also needs the order of receiver, captures, input reads including
conversions, transfers including inserted copies, and invocation. A
dependent read follows its supplying input even through a conversion.
A pattern can demand no access, just a length, or a length followed by
selected elements. The first demanded property read can follow an
earlier guard, and a later arm can share it.

For a frequency measure I counted the first request per call site in
each staged body view at `aa6682b73` during the AllFeaturesV2 census.
The temporary counter also recorded each arm or property test sequence
requested and each list sequence enumerated. The instrumented TSV matched
the original. These are static requests including work on refused bodies.
The count is independent of how often the compiled program executes a site.

* Of 10,657 plans, 7,485 had inputs and 122 had captures. The census
  encountered no inserted argument copies. The hand-built transfer test
  and `CopiesAtCalls` exercise that boundary separately.
* The plans cover 8,360 calls, 1,563 constructions, 164 indirect calls,
  120 waits, 102 getter plans, 87 deferred references, 86 conversions,
  71 delegations, 60 operators and 44 caught invocations.
* There were 419 pattern sequences (382 arms, 24 properties, 13 lists).
  Of these, 47 had more than one action.

### Program comparisons

All 51 projects in `programs/` and the five requested samples
(`HelloMist`, `GenericOptionals`, `AsyncDropChaining`, `StructInheritance`,
`AbstractTypes`) match byte for byte on stdout, stderr and all 146
generated C# files. Exit codes match too. There are 47 successes, eight
identical `MIST0736` refusals, and the deliberate `ConstructorThatThrows`
failure with the same cleanup output and `ArgumentOutOfRangeException`
(exit 134). No existing emitted file changed.

Three previously refused projects in `facts/programs/` now produce C#.
Each exits 0 and matches standard, with the following lines in order.

| Project | Earlier staged refusal | Emitted behavior | Output |
| --- | --- | --- | --- |
| CallDiscardedProperty | representation of unknown | The discard evaluates the subject and skips Reading. Only the literal comparison calls the getter. | `True`, `getter`, `True` |
| CallDiscardedIndex | list pattern with a slice or optional input | Bare rest has no tests. A discard needs only Length. The literal also reads index 0 after Length succeeds. | `True`, `length`, `True`, `length`, `index`, `True` |
| CallSwitchObservation | representation of unknown | Guard runs before the first demand for Reading. A saved value and ready flag share that read between the next two arms. | `guard`, `getter`, `30` |

Incidental observations

* The selected Console.WriteLine overload accepts `unknown`. Staged storage now represents that type as `System.Object` for the already accepted conversion.
* A bare rest has no slice operation. Other list patterns requiring slice lowering and optional list inputs still meet the existing refusal.

### Stopping results

1. **Existing graph changes required? No.** The only edit to an existing
   analysis file adds a method to `FlowStep`. Its fields, kinds, builders,
   edges, earlier consumers and standard emitter are unchanged.
2. **A second lowering in analysis? No.** The schedule names phases,
   input indices and captures. Pattern data names tests, projections and
   paths. Only lowering allocates locals, readiness flags and branches.
3. **Copy-specific facts outside substitution? No.** Hand-built tests
   read one graph at different pack widths, loan types, constrained
   receivers and constructor signatures. The open view stays independent.
4. **Order still chosen by the emitter for these operations? No.**
   `CallPlan.Follow` consumes the ordered input actions. Arm tests, tuple
   parts, property demands, list positions and shared paths come through
   `BodyContent`. The three output traces above distinguish skipped,
   delayed and shared reads. The emitter still chooses how to save values.

### Verification

* Standard `AllFeaturesV2` exited 0 with empty stderr. All 112,314 bytes
  matched `samples/__baselines__/AllFeaturesV2.out`.
* The [census](CENSUS.md) TSV matched byte for byte. Of 2,148 bodies
  and 10,436 statements, 1,486 and 3,473 lower. The same 662 bodies
  are refused for the same reasons. No check rejected a body and none
  crashed.
* Both inventories have 89 node and associated-site rows. The 23 new
  Tier 2 cases construct inputs directly and exercise the flow module.
  C13 checks constructor, operator, conversion, extension, Add,
  counted/slice and pattern edges. A8–A10 check suffix pairing in both
  directions, ref identity and frozen ownership at zero width, plus a
  multi-element pack. The focused run including staged tests passed
  288 cases. Only the shared request fixture changed in prior tests.
* Both maps contain all 91 IDs exactly once. Searches of the staged
  tree found no old emitter imports, no analysis imports outside
  `Facts/`, no thread-static fields and only immutable static fields.
  The new content has no backend references.
* On .NET SDK 10.0.113, `dotnet build Mist.slnx` reported zero warnings
  and errors. `dotnet format Mist.slnx --verify-no-changes` exited 0.
  The full `dotnet test Mist.slnx` ledger run at
  `TestResults/ledger/20261227-035553-5-wWBdk0/` passed all 39,591 cases,
  including 265 staged tests, 23 content tests and the Tier 6 baseline.
  The program comparisons used `aa6682b73`. The sole source changes
  after those comparisons were formatter edits validated by the full run.

## MIST-4597 — Writes, places and exchanges on flow steps

Compared the branch at `82ddcc50c` with the implementation at `1687bfdce`.
Git counts 778 lines added and 5 removed in `ProgramAnalysis`, and 518
added and 347 removed in the staged emitter. These counts exclude tests
and documentation. The provisional `Reads.cs` is gone.

### Nine rows in [FACTS.md](FACTS.md)

| Rows | What the emitter now reads |
| --- | --- |
| P10, P11 | A typed root, ordered hops, value stability and the receiver and index occurrences that preserve a location. Settling generated operands stays in `LoweredReads` and `PlaceParts`. |
| P12, P13 | Direct or backing storage, accessor, returned address or copy. A read can run a getter. A swap or replacement of automatic storage uses the backing slot. |
| P43 | The destination identifies a receiver slot. Constructor lowering and its check use the same answer together with lifetime tracking. |
| T04, T05 | An input or binding names its location. A selection retains each arm and its candidate place. The emitter materializes a copy or saves the chosen parts. |
| T07 | Ordered actions give the target, old read, incoming value, computation, crossed peers, stores, ownership transfer point and expression result. |
| T08, content only | Conditions on writes and individual actions distinguish an unconditional acquisition from an installation on the absent path. The lifetime policy for failure in `Assign` and `EndOld` remains provisional. |

P12 and P13 already used shared selectors. Seven rows moved between
sections. Only the nine rows changed in the inventory, so its introductory
counts still describe the previous step. All 91 IDs occur once. Counting
T08 here gives 21 content rows, 22 passed through, 37 provisional and 11
in step-building or checking. The staged tree has no analysis imports outside `Facts/`, no imports of either old backend
namespace and no thread-static fields. The standard emitter is untouched.

### Four stopping results

1. **No change to existing steps was needed.** The diff leaves `FlowStep`,
   the graph builder, edges and rule readers alone. The compound test sees
   the same write on the existing early `Run` and late `Evaluate`. A call
   describes an output destination separately from the graph's existing
   evaluation of its argument.
2. **No representation was needed in analysis.** `FlowPlace`, `FlowWrite`
   and `WriteAction` name model identities, types, occurrences, conditions
   and phases. The changed analysis files have no backend references.
   Only lowering introduces locals, flags, storage representations and
   cleanup blocks.
3. **One body and one substitution suffice.** The same hand-built body
   supplies an object receiver in one closing and value storage in another.
   Pack tests pair the suffix by its bound input. A returned address retains
   the invocation and its arguments without guessing the callee's aliases.
4. **No store or exchange order remained to choose.** `LowerWrite` and
   `LowerSwap` follow `BodyContent.Stores`. Plain assignment acquires the
   target first. Replacement evaluates its input first, and take completes
   the source exchange before acquiring the receiving target. Swap acquires
   both locations, reads both, writes the crossed values and then transfers
   ownership state. The emitter chooses how to save each value.

### Content checks

The two inventories each cover 87 kinds including auxiliary sites.
`FlowPlaceContentTests` and `FlowWriteContentTests` add 24 Tier 2 cases.
Two existing Tier 2 tests in `FlowPrimitiveContentTests` also check places
and writes, including sites with no local effect. They build model inputs
directly and exercise flow content without compiling programs.

| Cases in [WRITES](facts/WRITES.md) and [PLACES](facts/PLACES.md) | What the tests observe |
| --- | --- |
| W-E1, P-E1 | Output acquires the location without reading the prior payload, evaluates receiver and index, and fills on normal return. |
| W-E2, P-E6 | Two pack elements precede the actual suffix. Both a captured ref write and a returned address retain the correct actual. |
| W-E3, P-E5 | The computed operator result replaces the fresh receiver before the next field write. Postfix yields the old read. |
| W-E4, P-E4 | A rebind designates the parameter cell. A write through that alias precedes the returned field access. |
| W-E5 | A rebind exposes the new generic referent before the widened store. |
| P-E2 | Computed and literal zero have one constant index key and distinct evaluation sites. |
| P-E3 | A take retains the ref binding, dereference and both ends of the transfer. |

These assertions cover local facts. Existing judgments about aliasing,
freshness, escape and definite assignment stay with their current readers.
Ref rebinds and output arguments have content even where staged emission
still refuses them.

### Observations during comparison

* A static field can root an instance member path. Only the field itself is static.
* A built-in array slice can be read without supplying writable element storage.
* Suppressing all automatic getters changed four `NewtypeClones` conversion refusals. Restricting that distinction to exchange access restored every original reason.

### Verification

* Standard `AllFeaturesV2` exited 0 with empty stderr. All 112,314 bytes
  matched `samples/__baselines__/AllFeaturesV2.out`.
* The [census](CENSUS.md) TSV and measurement report matched byte for
  byte, including all refusal reasons. Both runs reached 2,148 bodies and
  10,436 statements. They lowered 1,486 bodies and 3,473 statements and
  refused 662 bodies and 6,963 statements. No body was rejected or
  crashed. Stage 4 marked the same 35 members as waiting.
* Compared stdout, stderr and exit status for all 51 projects in
  `programs/`, the five samples `HelloMist`, `GenericOptionals`,
  `AsyncDropChaining`, `StructInheritance` and `AbstractTypes`, and the
  three MIST-4596 projects `CallDiscardedProperty`, `CallDiscardedIndex`
  and `CallSwitchObservation`. All 59 matched. Fifty exited 0.
  `ConstructorThatThrows` printed the same cleanup trace and exited 134
  with the same `ArgumentOutOfRangeException`.
* The same eight exited 1 with identical MIST0736 messages. They were
  `CopyOfNestedOwned`, `ReadLentOptional`, `ReadLentSlot`,
  `ReadReferenceSlot`, `ReadSelfCaptured`, `StructMemberThatWaits`,
  `WaitInGetter` and `WaitingFunctionToSuppliedCode`.
* **No program changed its generated C#.** The relative paths and bytes
  of all 152 emitted C# files matched across the two runs.
* With .NET SDK 10.0.113 and macOS background priority, `dotnet build Mist.slnx`
  reported zero warnings and errors and `dotnet format Mist.slnx --verify-no-changes`
  exited 0. The full `dotnet test Mist.slnx` run against that build passed
  all 39,615 tests in `TestResults/ledger/20261227-042559-3-0jWgIm/`.
  Its results include all 47 flow content cases and 265 staged cases.

## MIST-4598 — Remaining evaluation order on flow steps

Compared `e72c628b4` with `a9161ae7a`. Git counts 494 lines added and
two removed in `ProgramAnalysis`, 227 removed and 228 added in `Steps/`,
and 283 added in seven new files under `Facts/`. These counts exclude
tests and documentation. Only the eight assigned rows moved in
[FACTS.md](FACTS.md). Its historical introduction still gives the earlier
counts. All 91 IDs occur once.

### Where the order comes from

| Row | What the graph and content supply | What stays and why |
| --- | --- | --- |
| T01 | `Operands` pairs each read with its conversion or formatting. Both tuple paths share it. An explicit size precedes allocation. An array literal allocates before its first element and each store completes before the next read. If an action fails, no later action runs. | Lowering settles each operand, chooses heap or stack storage and joins the formatted parts. Declared operators and conversions use the existing call order. |
| T02 | `Choice` and `Formatting` give the guard and the result on each edge. Presence can open a payload and run a call. Absence can read a fallback, supply absence or text, or skip a unit call. The existing write actions gate coalescing stores. | Lowering chooses payload storage, result locals and structured branches. |
| T06 | `Schedule` places stated captures before inputs and inferred reads at the carrier. A capture of the input itself reuses the settled operand. `ValueOf` identifies constants, parameters and receiver slots. `Constructing` records capture order separately from installation order. | Runtime domains and carrier knowledge remain provisional. Signature slots, fields and saved values describe representation. |
| T09 | The graph supplies exits, loop headers, introductions, latches and scope ends. `BranchEdges` and `Round` give the statement and iteration occurrences. The collection is obtained once, movement repeats, current belongs to success, and the selected end belongs to exit. | Arrays use a counter. The existing refusal for other collection shapes remains. Repeated loan duties stay behind the interface. |
| T11 | `Success` connects a matched binding write with its subject path, optional payload or union constituent. It preserves the distinction between a whole subject and an opened one. | The emitter stores observed values. Proofs of redundant tests and permitted conversions remain provisional. |
| T12 | `Constructing` and the selected default run identify absence, zero, construction, dependent fills and ordered entries. Each initializer entry refers to its own effects on the same receiver. | Unsupported initializer blocks still stop staged emission. Declaration initializers retain their separate emitted bodies. |
| T13 | The constructor sequence names base or sibling delegation, initializer sites and body entry. Delegation uses the existing argument schedule. | Copying a base layout and handing over flags are lowering. Failure and replacement duties remain provisional, including the restriction on handing on a parameter beside computed chain arguments. |
| T16 | `Activation` separates formation from invocation and links nested bodies. A receiver is captured on creation. Forwarded inputs belong to the invocation. A lift starts work and an existing task passes through. | Generated captures, function signatures and result storage belong to lowering. Transitive waiting remains provisional. |

### Orders still decided in step-building or checking

* T08 and T13 retain the provisional lifetime policy for replacement,
  failed construction and handover. The local write and delegation order
  comes from content.
* T14 schedules holds, ownership marks and cleanup on exits.
* T15 orders the actions of a release, including nested and awaited results.
* T17 concerns exceptional successors and ownership in the check.

The emitter still walks structured statements. It chooses where to put
temporaries, flags, counter updates and cleanup blocks. None of those
choices selects a source operand or decides which source arm runs.

### Four stopping results

1. **No change to existing flow steps.** The diff leaves `FlowStep`,
   `FlowGraphBuilder`, graph edges, existing rule readers and the standard
   emitter untouched. The view indexes the existing nested graphs and
   refers to their steps.
2. **No second lowering.** Content names occurrences, input positions,
   guard results, paths, member selections and phases. It creates no
   temporary or control-flow block. Only the facts folder imports analysis
   in the staged tree. The changed analysis files have no backend imports.
3. **One reading sufficed.** The same graph supplies an open receiver
   parameter and a substituted constant in separate views. No queue of
   generic copies enters the answer.
4. **No remaining local order in the eight rows required a decision by
   step-building.** The consumers follow operand, guard, capture, loop,
   match, construction and activation data. The lifetime and proof
   questions above stay at the boundary specified by [CONTENT.md](facts/CONTENT.md).

### Observations during comparison

* A method parameter can name its enclosing type. Checking the owning method's parameter list preserves its source.
* Canonicalizing tuple elements separately let `TupleSwitches` lower and reached `ReadTuple`. Keeping the tuple's element targets restored the original reach.
* An unsupported optional and an unrepresentable union constituent still need their original representation checks to preserve census refusal messages.

### Verification

* The 16 new Tier 2 cases in `FlowOrderTests` build model inputs by hand.
  They exercise the flow module, including separate readings of one
  graph, nested exits, the two ends of an iteration with a break,
  conversion at repeated occurrences, capture reuse and deferred work.
  No new test compiles a program.
* Standard `AllFeaturesV2` exited 0 with empty stderr. Its 112,314 bytes
  matched `samples/__baselines__/AllFeaturesV2.out`.
* Both [census](CENSUS.md) runs reached 2,148 bodies and 10,436 statements.
  Both lowered 1,486 bodies and 3,473 statements and refused 662 bodies
  and 6,963 statements. No rejection or crash occurred. The same 35 members
  waited. The complete TSV and measurement report matched byte for byte.
* Compared stdout, stderr and exit status for all 51 projects under
  `programs/`, the three probes `CallDiscardedProperty`, `CallDiscardedIndex`
  and `CallSwitchObservation`, and the five samples `HelloMist`,
  `GenericOptionals`, `AsyncDropChaining`, `StructInheritance` and
  `AbstractTypes`. All 59 matched. Fifty exited 0. `ConstructorThatThrows`
  printed the same cleanup trace and exited 134 with the same
  `ArgumentOutOfRangeException`.
* The eight refusals exited 1 with identical MIST0736 messages.
  They were `CopyOfNestedOwned`, `ReadLentOptional`, `ReadLentSlot`,
  `ReadReferenceSlot`, `ReadSelfCaptured`, `StructMemberThatWaits`,
  `WaitInGetter` and `WaitingFunctionToSuppliedCode`.
* **No program changed its emitted C#.** The relative paths and contents
  of all 152 generated C# files matched.
* On macOS at background priority with .NET SDK 10.0.113,
  `dotnet build Mist.slnx` reported zero warnings and errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0.
  The full `dotnet test Mist.slnx` ledger run against that build passed
  39,631 tests in `TestResults/ledger/20261227-044606-9-Ur4n53/`,
  including the 16 new cases, all 47 previous flow content cases,
  265 staged cases and the Tier 6 baseline. The failures file is empty.

## MIST-4599 — Body lifetime duties in analysis

Compared `5043221d4` with code revision `678a81870`. All 22 assigned rows
moved. Git counts 533 lines added and five removed in `ProgramAnalysis`,
611 removed and 419 added in the staged emitter. These counts exclude
tests and documentation. [FACTS.md](FACTS.md) changes just these rows.

### Where the answers come from

* **P28–P32 and P48.** `BodyLoans` indexes the source roots once per body
  reading. It separates scope loans from evaluation loans, including
  repeated tests and iterators. The inverse lookup uses the same bound
  identities. `ValueEndings` reads ownership and discipline after
  substitution. Whether the target can represent the type is a separate
  question for lowering.
* **P34–P38 and T14.** `BodyLifetimes.Entry` orders the receiver and
  parameters. The lifetime plan supplies the initial state and marks
  for evaluation, argument transfer and receiver gates. A local that
  acquires its first value before an initializer loan ends is protected
  before evaluation and becomes owned when filled. Task use, narrowing
  and closed drop capability participate in the answer.
* **P39–P42 and T15.** `ValueEndings.Action` selects presence, waiting,
  a declared drop or synthesized storage. It follows substituted results
  and distinguishes returning to the original type from entering another
  cycle. `BodyLifetimes.Storage` lists slots in release order. Lowering
  nests their holds in reverse so later cleanups still run on failure.
  A constructor owes droppable receiver slots written by its body or
  filled on entry through an initializer or sibling delegation.
* **P45–P47 and T08.** The closed reading filters held operands, discards
  and replacements. Before the incoming value is ready the old value
  remains in place. Once ready, the incoming value is installed even
  when ending the old value throws. The replacement answer includes
  the owner, construction state and presence test.
* **T17.** An optional `LifetimeExits` records ownership during the existing
  solver replay. Scope exits, returns and breaks retain the state before
  leaving their scopes. Failure sees argument transfers, excludes the
  result of the operation that failed, and includes the possibility of
  failure before entry on an absent receiver. `BodyLifetimes.AtExit`
  transfers the constructed slots on successful return or fallthrough.
  The check compares definite answers to live ownership flags at
  corresponding calls, constructions,
  getters, waits and control exits. A release consumes its target before
  its action runs. The check still walks the generated paths, including
  cleanup that can itself fail.

The three provisional implementations are gone. `Facts/ReleaseDuties`
projects the analysis answers. P44 stays in the emitter because the
constructor hands over generated flags. P27 still covers failures of
generated operations and stores. Temporary storage, flags, helper methods
for recursion and cleanup nesting remain lowering choices.

### Can the check read a second list?

No independent list covers these duties. `OwnershipResults.Under` exposes
`BodyFindings` with uses, refusals, annotations, signatures and the body
view. It has no schedule of closed releases. `PurityJudge.ExitDrops`
reports possible effects and itself consults `LocalLifetimes.Plan` and
`LentValues`. The exit snapshots give the check evidence beyond the
emitted flag writes, but they come from the same solver. A mistaken shared
duty can still pass. A joined state that admits either owner cannot prove
which path was taken.

### Stopping results

1. **No duty required generated storage.** The analysis inputs are source
   identities, a substitution and model or lifetime answers. Two readings
   of one hand-built plan retain the linear duties and remove them for
   the affine argument. No changed analysis file names a backend.
2. **No existing analysis decision changed.** Only the staged request
   opts into exit collection in production. The solver's transfer, joins,
   ownership decisions and diagnostics are unchanged. The standard
   emitter has no diff.
3. **No remaining decision about whether a release is owed in these rows.**
   Steps read entry, storage, local, loan, operand, discard, replacement
   and ending answers through the door. The check reads the same duties
   and the additional exit states. Only `Facts/` imports analysis in the
   staged tree.

### Observations

* The stage description says storage ends last-declared first, but the running emitter and `StorageIsReadAtExitInDeclarationOrder` establish declaration order.
* The earlier table counts and provisional paths in the unassigned text of `FACTS.md` are historical.
* The initial exit comparison in `SessionFromStorage` mistook a filled field for a duty remaining after successful return. A hand-built constructor now covers failure, early return and fallthrough.

### Verification

* Four new Tier 1 cases cover classification, the optional payload and
  both orders of a handoff around a throwing call. Twenty new Tier 2 cases
  exercise closed readings, storage, loan boundaries, chains and flow
  exits. All inputs are hand-built. No new test compiles a program.
  The focused ledger at `TestResults/ledger/20261227-050607-7-Wl6Kri/`
  passed all 289 cases.
* Standard `AllFeaturesV2` exited 0 with empty stderr. All 112,314 bytes
  matched `samples/__baselines__/AllFeaturesV2.out`.
* The [census](CENSUS.md) TSV and report matched byte for byte. Both
  reached 2,148 bodies and 10,436 statements, lowered 1,486 bodies and
  3,473 statements, refused 662 bodies and 6,963 statements and marked
  35 members as waiting. The check rejected no body and none crashed.
* Compared stdout, stderr and exit status for the 51 projects in
  `programs/`, `CallDiscardedProperty`, `CallDiscardedIndex`,
  `CallSwitchObservation`, `HelloMist`, `GenericOptionals`,
  `AsyncDropChaining`, `StructInheritance` and `AbstractTypes`.
  All 59 matched. Fifty exited 0. `ConstructorThatThrows` printed the
  same cleanup trace, including the drop of Handle(60), then exited 134
  with the same `ArgumentOutOfRangeException`.
* Eight exited 1 with identical MIST0736 messages. They were
  `CopyOfNestedOwned`, `ReadLentOptional`, `ReadLentSlot`,
  `ReadReferenceSlot`, `ReadSelfCaptured`, `StructMemberThatWaits`,
  `WaitInGetter` and `WaitingFunctionToSuppliedCode`.
* **No program changed its emitted C#.** All 152 relative file paths and
  contents matched. These comparisons use a fresh run after the final
  compiler build. A separate run overlapping a rebuild lost one CLI
  process to SIGKILL and is excluded.
* With .NET SDK 10.0.113 and `taskpolicy -a` on macOS,
  `dotnet build Mist.slnx` finished with zero warnings and zero errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0 with no diagnostics.
  The full `dotnet test Mist.slnx` ledger run against that build passed
  all 39,655 tests across four assemblies in 124 seconds.
  The ledger is `TestResults/ledger/20261227-050732-8-Q3xV0D/`.

## MIST-4602 — Join the two step 2 branches

Merge `0a1ca63de` joins `222f5795f` and `8591b3bea`.

* `ProgramFacts.cs` keeps the flow-backed read and lifetime duties and brings in analysis-backed wait, inheritance and run-time value answers.
* `BodyLowering.Optionals.cs` keeps the unified `MatchPlan` and asks `ConversionFacts.Preserves` about its selected payload.
* `FACTS.md` combines the flow, duty, wait, inheritance, run-time value and conversion rows under their current producers.

[FACTS.md](FACTS.md) tallies 53 rows from analysis flow, lifetime and wait
content, 35 from other analysis answers and shared model helpers, two
provisional answers behind the door, and one emitter decision. Of the
provisional files, only `Facts/Provisional/StepEffects.cs` remains.
The staged tree has zero imports from the old emitter's two namespaces
and zero `[ThreadStatic]` declarations. All of its analysis imports
are under `Facts/`.

### Source lines after the merge

Physical C# lines include blank lines and the last line of each file.
Each staged emitter row counts the files directly in its folder.
The analysis paths are relative to `Source/Mist/ProgramAnalysis/` and
cover all 17 files added since the step 2 starting commit `82ddcc50c`.

| Staged emitter folder | Files | Lines |
| --- | ---: | ---: |
| Root | 1 | 40 |
| `Check` | 6 | 1,703 |
| `Cleanup` | 3 | 463 |
| `Data` | 20 | 1,416 |
| `Declarations` | 2 | 442 |
| `Facts` | 24 | 1,456 |
| `Facts/Provisional` | 1 | 41 |
| `Printing` | 1 | 350 |
| `Requests` | 1 | 48 |
| `Safety` | 1 | 199 |
| `Steps` | 20 | 3,944 |
| `Storage` | 5 | 514 |
| `Tree` | 3 | 320 |
| `Waits` | 1 | 68 |
| Total | 89 | 11,004 |

| Analysis file | Lines |
| --- | ---: |
| `Flow/BodyLifetimes.cs` | 248 |
| `Flow/BodyLoans.cs` | 103 |
| `Flow/FlowActivation.cs` | 46 |
| `Flow/FlowConstruction.cs` | 115 |
| `Flow/FlowControl.cs` | 100 |
| `Flow/FlowMatches.cs` | 63 |
| `Flow/FlowOperands.cs` | 122 |
| `Flow/FlowPlaces.cs` | 355 |
| `Flow/FlowWrites.cs` | 393 |
| `Flow/LifetimeExits.cs` | 67 |
| `Flow/MemberWaits.Releases.cs` | 158 |
| `Flow/MemberWaits.cs` | 261 |
| `Flow/ValueEndings.cs` | 98 |
| `Flow/WaitMember.cs` | 154 |
| `MemberInheritance.cs` | 111 |
| `RuntimeValues.cs` | 59 |
| `ValueConversions.cs` | 134 |
| Total | 2,587 |

### Verification

* Fresh runs on the two parents and the merge matched exit status, stdout
  and stderr for all 59 staged projects. Fifty exited 0. Eight returned
  the same MIST0736 refusal and emitted no C#. `ConstructorThatThrows`
  printed the same cleanup trace and exited 134 with the same exception.
  Across the 51 projects that emitted C#, all 152 relative paths and file
  contents matched both parents byte for byte.
* Standard `AllFeaturesV2` exited 0 with empty stderr and matched all
  112,314 bytes of `samples/__baselines__/AllFeaturesV2.out`.
* The [census](CENSUS.md) lowered 1,486 of 2,148 bodies and 3,473 of
  10,436 statements. The check rejected zero bodies and none crashed.
  The merged TSV and its measurement report matched the side parent
  byte for byte. Against the working parent the TSV changed from 35 to
  71 waiting members and added one `__value_N` row for a separately
  closed `RuntimeDependentValues.GridCell<unknown>`. All body outcomes
  and refusals matched.
* With SDK 10.0.113 and macOS background priority, `dotnet build Mist.slnx`
  reported zero warnings and errors. `dotnet format Mist.slnx --verify-no-changes`
  exited 0.
* The full `dotnet test Mist.slnx` ledger passed all 39,701 cases in four
  assemblies with zero failures or skips. It includes the parents'
  hand-built Tier 1 and Tier 2 coverage and the Tier 6 baseline.
  The ledger is `TestResults/ledger/20261227-051658-1-4LlTXr/`.
  The test run used `DOTNET_USE_POLLING_FILE_WATCHER=1`.

## MIST-4603 — Stages read analysis content directly

Compared `94566d4db` with code revision `2d0c42136`. The door lost 646
lines. Step-building gained 51, mainly where lowering maps construction
actions to closed fields. Across the staged emitter and analysis together
the change removes 341 lines.

### Source lines

Physical C# lines count blanks and the last line of each file. The door
includes the unchanged 41 lines of `Facts/Provisional/StepEffects.cs`.
Rows overlap.

| Scope | Before | After | Change |
| --- | ---: | ---: | ---: |
| `Staged/Facts/` including subfolders | 1,497 | 851 | −646 |
| `Staged/Facts/` directly | 1,456 | 810 | −646 |
| `Staged/Steps/` | 3,944 | 3,995 | +51 |
| All of `Staged/` | 11,004 | 10,405 | −599 |
| The same 17 analysis files listed under MIST-4602 | 2,587 | 2,356 | −231 |
| New `ProgramAnalysis/Content/` files | 0 | 634 | +634 |
| All analysis files added since `82ddcc50c` (17 then 26) | 2,587 | 2,990 | +403 |
| Those files plus seven older analysis files touched here | 3,844 | 4,102 | +258 |

The last row counts both ends of moves out of older files such as
`FlowContent.cs` and `FlowInputs.cs`. The added-file list comes from
`git diff --name-only --diff-filter=A 82ddcc50c <revision> -- Source/Mist/ProgramAnalysis`.

### The two questions

* No stage needed a new analysis question. `BodyContent.Of` supplies
  `StepContent` from the existing reading. `MemberRun.Follow`,
  `StepContent.FollowRound` and the two `GuardedValue` walks follow
  the recorded order. Lowering still supplies the operands and locals.
* `BoundInput` mixed data with parameter classification. `FlowContent`
  now owns `Declared` and `Passing`. `PlaceConstruction` builds and
  projects places, classifies value holders and supplies root stability.
  `FlowPlace` reads the results. The nested graph behind `FlowActivation`
  stays on `FlowContent`, where analysis can still retrieve it by site.
  One projection remains deliberate. `LifetimeMark.Choice.Selection`
  reaches `ArgumentSelection.Choose`, which assigns owner indices and
  mutates the leaf table. Lowering needs only the flag update and whether
  it depends on that choice. `OwnershipMark` cuts off the mutable object
  without changing the lifetime plan shared with standard.

### Types kept in the door

| Type | Work |
| --- | --- |
| `ProgramFacts` | Opens the model graph scope, binds the closing and loan sources, shares one reading across both body consumers and resolves writer bindings to closed keys. |
| `BodyContent` | Queries that reading by site, refuses unresolved calls and settles lowered operands using source place stability. |
| `ReleaseDuties` | Joins the lifetime plan with closed duties, maps release routines to their storage owner and checks flag writes and constructor handover by origin. |
| `OwnershipMark` | Restricts argument selection to the information needed for a flag store or refusal, as described above. |
| `ExitSchedule` | Pairs source holdings with the failure answer for an emitted operation, including generated cleanup. |
| `ConversionFacts` | Checks representation support and translates a route to step conversion kinds. |
| `InheritedMembers` | Rebinds inherited method and getter keys, builds slot bindings and finds the writer's table. |
| `LoweredReads`, `ReadAnswer` | Classify constants, introduced locals and places as fixed, copied or needing their parts settled, then settle them. |
| `WaitFacts`, `IWaitFacts` | Adapt the wait fixed point to closed keys, operations and nested lowered functions. The interface also lets stage 4 tests supply those answers directly. |
| `StepEffects` | Finds captures and possible failures in generated steps, including introduced temporaries. |

### Verification

The searches in [rule 4](STAGES.md#the-facts-interface) ran from the
repository root.

```sh
staged=Source/Mist/Backends/CSharpTranspiler/Staged
rg --no-filename -g '*.cs' -g '!**/Facts/**' 'ProgramAnalysis' "$staged" | sort -u
rg 'CSharpTranspiler\.(Emitter|Lowering)\b|\bThreadStatic(Attribute)?\b' "$staged"
```

The first printed only `using Mist.ProgramAnalysis.Content;` (17 imports).
The second had zero matches. The only flow types named inside the data
namespace are the existing enums `Holding`, `LifetimeRelease` and
`ConstructionFact`, imported individually in `LifetimeAnswers.cs`.

* Fresh staged runs covered all 51 projects in `programs/`,
  `CallDiscardedProperty`, `CallDiscardedIndex`, `CallSwitchObservation`,
  `HelloMist`, `GenericOptionals`, `AsyncDropChaining`, `StructInheritance`
  and `AbstractTypes`. All 59 matched exit status and both output streams.
  Fifty exited 0, eight returned identical MIST0736 refusals with no C#,
  and `ConstructorThatThrows` printed the same cleanup trace and exited
  134 with the same exception. All 152 C# paths and file contents across
  the 51 emitting projects matched byte for byte.
* Standard `AllFeaturesV2` exited 0 with empty stderr both times and
  matched all 112,314 bytes of `samples/__baselines__/AllFeaturesV2.out`.
* Both the [census](CENSUS.md) TSV and the output of `measure.py` matched
  byte for byte. Of 2,148 bodies, 1,486 lowered and 662 were refused.
  Of 10,436 statements, 3,473 lowered and 6,963 were refused. There were
  71 waiting members, 291 distinct body blockers, 344 distinct declaration
  refusals, zero check rejections and zero crashes.
* With SDK 10.0.113 and macOS background priority, `dotnet build Mist.slnx`
  reported zero warnings and errors. `dotnet format Mist.slnx --verify-no-changes`
  exited 0 with no diagnostics.
* The full `dotnet test Mist.slnx` run passed all 39,701 cases in four
  assemblies with no failures or skips. It includes the Tier 1 lowering
  and check tests, Tier 2 flow content and lifetime tests and the Tier 6
  baseline. The ledger is `TestResults/ledger/20261227-053416-1-umyhCP/`.
  The run used `DOTNET_USE_POLLING_FILE_WATCHER=1` and took 123 seconds
  after the build.
