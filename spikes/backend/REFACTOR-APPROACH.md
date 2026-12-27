# C# emitter: the refactor approach

Written 2026-12-26, after [backend-restructure-map.md](backend-restructure-map.md). The map says what is wrong. This says how to get out.

It comes from a design round run the same day: three readers inventoried the emitter, three designers each made the strongest case for one approach, and two critics opened the code to break each design. Nothing was built for this document. Sizes are estimates unless they say measured.

## Where this stands (2026-12-27)

The owner ruled on the design on 2026-12-27, and it differs from what the sections below proposed. Read this section first; the rest is kept as the record of how the design was reached.

**The owner's rulings:**

- **Lowering belongs to the emitter.** Rewriting a program into steps exists because C# cannot say the Mist program directly. There is no lowering stage in the compiler. The stage table below, with four compiler stages, is superseded.
- **Facts belong in analysis.** What a program does (order, writes, releases, which body a call runs, which members wait) is answered in analysis, which may get substages. The emitter reads facts and decides none.
- **Closed copies of generics are the C# emitter's own rule**, not a Mist rule. There is no outside caller to protect: Mist distributes as source and recompiles everything.
- **Standard is emitted only where a program uses it.**
- **Mist is frozen** while this is done. The work stays on `spike/staged-emitter`; nothing lands on main until the switch, and the old emitter is not singled out for a freeze.
- **Each step's content goes on the flow graph analysis already builds.**

**The plan the owner accepted, and where it is:**

| Step | What | State |
|---|---|---|
| 1 | Reshape the new emitter to the design and list the facts it needs | Done, verified |
| 2 | Move those facts into analysis, once | Done, verified |
| 3 | Bring the rest of the language over, by kind of construct | Wave 1 done, verified. Wave 2 running |
| 4 | Switch, and delete the old `Emitter` and `Lowering` folders | |
| 5 | Move analysis's own rules onto the same facts | |

All coding work runs on Carbonek, locked to Codex at the owner's direction.

### Step 1: reshape and list

The compiler-side folder is gone. The new emitter is one tree under `Backends/CSharpTranspiler/Staged/`, a folder per stage: `Requests`, `Declarations`, `Steps`, `Check`, `Waits`, `Storage`, `Safety`, `Tree`, `Cleanup`, `Printing`, with shared `Data` and the door, `Facts`. Every question the emitter asks about what a program does was listed: 91 of them. At that point 23 were answered by analysis, 51 by the emitter itself behind the door, and 17 were tangled into the step-building. All 17 were about order.

### Step 2: the facts move into analysis

Analysis already built an ordered account of every body, the flow graph, read by 60 of its own files. A step said when something happens but carried only the node, so every reader worked out for itself what the node does. Four groundwork tasks counted the separate answers: 60 for "what does this write", 40 for "what place is this", 21 for "which members does this run", 35 for "which parameter does this argument fill". Eighteen of those answers are wrong, each with a program that shows it: fifteen in analysis and three in the new emitter.

Step 2 kept the graph and its order and added each step's content, worked out once: the members it runs, how each argument is bound and passed, what it writes, what place it names, what a pattern reads and when. One graph is read once per set of type arguments, so analysis knows nothing about the emitter's copies. Answers that are about more than one site also moved: what a body owes, which members wait, what a type inherits, how run-time values travel, which conversion carries a value.

| Where the answer comes from | Start of step 2 | End |
|---|---:|---:|
| Analysis | 23 | 88 |
| The emitter, behind the door | 51 | 2 |
| Decided in the step-building | 17 | 1 |

The three left concern locals and operations the emitter itself introduces, so they are lowering.

| | After step 1 | After step 2 |
|---|---:|---:|
| New emitter, lines | 10,963 | 10,405 |
| of which the step-building | 3,927 | 3,995 |
| of which the door | 1,529 | 851 |
| Added to analysis | 0 | about 4,100 |
| Tests in the whole suite | 39,568 | 39,701 |

No existing flow step changed, no existing analysis rule decides differently, and no emitted C# changed for any program that ran before. The three defects in the new emitter (a getter and an indexer run for a discarded pattern, a switch property read before its guard) are fixed by the content.

**What step 2 found:**

- **Moving facts does not shrink the emitter.** Following an order takes about as much step-building code as deciding it. The saving in lines comes at step 4, when the old emitter goes, and at step 5, when analysis's own 156 separate answers are replaced by reads of the content.
- **A rule of mine cost 646 lines.** "Only the door may import analysis" made the door keep a copy of every data type. It was replaced by "only the door asks analysis a question; a stage may read the plain data", checked by a search, and the copies were deleted.
- **The check on the emitter's steps is still not independent.** It reads what a body owes from the same solver the step-building reads. It now also compares against the ownership state recorded at each exit, but a wrong duty shared by both can still pass. The comparison with the standard pipeline is the only independent test of that.
- **"Does a call through a function value wait" is decided by the function's type, program-wide.** One waiting function of a given type marks every call through that type. It is safe and coarse, and it will make more emitted C# async than needed once whole samples run.
- **Three slot answers differ from analysis's own rule** in one sample, and 233 conversions the assignability rule accepts have no route in the new emitter yet. Both are recorded for step 3.
- **None of the results that would have stopped the design showed up** in any of the six tasks that moved facts. In particular the content did not turn into a second copy of the step-building: it names actions and their order, and only the emitter makes locals and branches.

### Step 3: the language comes over

The rest of the language comes over one kind of construct at a time. Each wave is four tasks on four branches from the working branch, then a join that merges them, runs mixes of the four kinds and recounts. Three numbers are reported after every wave: statements of `samples/AllFeaturesV2` that get through the step-building, source lines added per newly lowered statement, and samples that run whole and print what the standard pipeline prints. If the second number rises wave over wave, the work stops.

**Wave 1 (2026-12-27):** arrays and spans; enums; properties and indexers; class inheritance, nested types, extension blocks and declared operators. Joined at `ea9092f26`.

| | Before | After wave 1 |
|---|---:|---:|
| Samples that print the same on both pipelines, of 115 | 16 | 42 |
| Statements that lower | 3,473 of 10,436 | 6,196 of 11,601 |
| Bodies that lower | 1,486 of 2,148 | 2,186 of 2,680 |
| Declarations refused | 344 | 30 |
| New emitter, lines | 10,405 | 12,175 |
| Analysis, lines | 85,895 | 86,278 |
| Tests in the whole suite | 39,701 | 39,735 |

The totals grow because the count follows references out of code that lowers. The wave added 2,543 source lines for 2,723 more statements, 0.93 per statement, against about 1.4 for the first piece. By task: arrays 0.60, properties 0.88, declarations 1.76, enums 2.31. Only 418 of the lines went into analysis, because the content from step 2 already said most of what these constructs needed.

No task and no join met a stopping result. No sample prints something different, none is refused for anything but a named construct, and none lost a match. Rerun on Kyrios, the numbers agree with the workers' on every count.

**What wave 1 found:**

- **The coverage count cannot see the later stages.** It stops after the step-building. One sample failed inside the stage that picks storage, and another got through to C# that did not compile. The per-sample run is the only measure of stages 5 to 9, so it is reported with every wave.
- **Three disputed slot answers were settled from the spec.** The qualified member wins (explicit closing implementations, Requirements 3, 5, 6.1 to 6.3). Analysis already said so; the new emitter was asking with the wrong receiver.
- **Emitted C# got noisier in one place.** To make constant arithmetic wrap, the join prints `unchecked(...)` around every integer `+`, `-` and `*`. C# needs it only for constant operands. Wave 2 corrects it.
- **One program runs that the standard pipeline refuses.** An indexer whose parameter is passed by reference is refused by the old backend (`MIST0626`), because C# has no such indexer. The new emitter emits a method and the program prints what it says. Whether such an indexer should be legal Mist at all is a language question to settle before the switch.
- **A join brief must name the programs that differ on purpose.** The first join stopped for four hours on that question.

**Wave 2 (running):** generic construction and members reached through a type parameter; `unknown`, `Result`, unions, optionals and the type tests over them; `with` blocks, context clauses and run-time type arguments; calls, function values, conversions and operators. What stops the most statements after wave 1: generic construction 1,042, `unknown` 893, type tests through a union 596, `with` blocks 532.

## The approach

**Build a second emitter beside the old one, made of stages that hand data to each other. A whole program is emitted by one or the other, never both. Bring the samples over group by group against the baseline that already exists. When the new one prints the whole baseline, make it the default and delete the old `Emitter` and `Lowering` folders in one commit.**

This is how the standard pipeline replaced the older compiler:

| Date | What happened |
|---|---|
| 2026-07-18 | First program on the new pipeline. Its emitter was 7 files and about 550 lines. |
| 2026-07-25 | 3 samples held by the baseline. |
| 2026-10-01 | 93 samples. |
| 2026-10-02 | The old compiler deleted in one commit: 929 files, 354,400 lines. |

That replacement never fell back to the old compiler for part of a program.

Both critics ranked this approach first, and both gave the same four changes to it. They are folded in below.

## Why not the other two

| Approach | What the critics found |
|---|---|
| **Change the old emitter into stages in place.** | The old printer looks at the original child of an expression, not at what replaced it: the body files hold 386 tests of an expression's kind, and of 98 uses of "does this await" only two take account of work already done. Retiring one construct does not free its files, because the same files serve others. One critic's verdict was that it does not work. |
| **Replace bodies first and keep the old declarations.** | The soonest way to delete `BodyEmitter`. But a call's C# name depends on whether the receiver is written `this` and on why the body is being printed, so the new body code would have to answer the old emitter's private questions. Two of its own stop conditions are already true in the code. It leaves about 218 of the 299 thread-static fields and 65,000 lines for a second project. |

The prototype on `spike/backend-stage` is the second of these. Its lowering has no C# in it and carries over unchanged. Its printer and its gate do not.

## The stages

Four are in the compiler and name no C#. Five are in the emitter.

| # | Stage | Where | Decides | Estimated lines |
|---|---|---|---|---|
| 1 | Hand-off from analysis | compiler | Nothing new. A release that depends on a type parameter says so, instead of giving an upper bound for the emitter to narrow. | 1,500 |
| 2 | Closed declarations | compiler | Which declarations exist, starting from what the program reaches. One closed copy per use of a generic. Which member answers a call for a closed type. Flattened struct layout. | 7,000 |
| 3 | Body steps | compiler | The order operands are read, which temporaries exist, what a pattern reads, when a value is released or moved, where a wait happens. | 12,000 |
| 4 | Whole-program passes | compiler | Which members wait, by following calls until nothing changes. | 1,000 |
| 5 | How C# holds each value | emitter | One answer per type, member or local. Never per position. | 7,000 |
| 6 | What survives a wait | emitter | No C# reference or stack-only value lives across a wait. | 2,500 |
| 7 | Build a C# tree | emitter | Only which C# node expresses a step. The tree is data, not text. | 5,500 |
| 8 | Make it legal and readable | emitter | What C# cannot say directly, and folding a temporary back into its single use. | 2,500 |
| 9 | Name, collect support code, print | emitter | Names and using lines. Which support files are needed is read off the tree. | 3,500 |

About 42,500 lines in all, against 117,908 in the two folders they replace. Only the figure for stage 3 rests on a measurement: the prototype lowering is about 3,450 lines for 46% of bodies. The designer says stages 2, 5 and 6 could each be off by a factor of two.

One fact makes the total plausible. On 2026-12-10 the same two folders held 109 samples in about 28,700 lines. Today they hold 119 samples in 117,908.

### Three rules for the new code

1. It imports nothing from the old `Emitter` or `Lowering` folders.
2. It declares no thread-static field.
3. No stage decides by where an expression sits.

### Where the thread-static fields go

A reader sorted all 299.

| Today | Count | New home |
|---|---|---|
| Whole-program tables | 78 | The closed program and the table from stage 5, built once and then read-only |
| "Was this used" flags | 58 | Gone. The tree is walked to see what it uses |
| Channels for order, temporaries, patterns and releases | 43 | Gone. They are steps |
| How a value is held here | 27 | The table from stage 5 |
| Waits and restored places | 19 | Fields of stage 6 while it handles one body |
| Legality and hosting | 13 | Fields of stage 8 while it handles one tree |
| Context, modes, names, print state, diagnostics | 61 | Ordinary arguments and objects |

### Generics

A Mist generic whose arguments are known is one closed declaration per set of arguments. There is no shared C# generic for a Mist declaration, and no witness for a known argument. A copy exists because a lowered body mentions it, so a method nobody calls can no longer cause endless copies. The spikes support this: hidden parameters fell from 124 to 31, and all 31 serve values known only at run time.

## The order of work

| Step | What is built | Old code deleted | Workers at once |
|---|---|---|---|
| 0 | The seam: everything after `Transpile` callable by either emitter, a second `--pipeline` value, shared helpers moved out of the old folders. | None | 1 |
| 1 | The first piece: every stage, thin, on a few programs (see below). | None | 1 author |
| 2 | A report that runs the compiler stages over all of `AllFeaturesV2` and ranks what is missing. Then the 23 plainest samples. | None | 3 to 4 |
| 3 | Kinds of type: optionals, unions, tuples, enums, refinements, arrays, newtypes, packed types, `unknown`, functions. About 65 samples. | None | 8 to 10, one per kind |
| 4 | Waiting and owning: the wait pass, stage 6, releases that wait, loans, construction flags, contexts. About 20 samples. | None | 4 to 5 |
| 5 | Declarations at full strength: struct inheritance, default members, packs, unions over type parameters, run-time dependent values. About 14 samples. | None | 4 |
| 6 | `AllFeaturesV2` as one program, libraries, the C# reference samples, the book snippets. | None | 3 to 4 |
| 7 | Make it the default and delete. | `Emitter` and `Lowering`: 615 files, 117,908 lines, and the tests that call them | 1 |
| 8 | Better folding, native C# `switch`, `?.` and `??` where the steps allow. | Stage 5 helpers only the old emitter used | several |

**Nothing old is deleted before step 7.** That is the cost of this approach, and the designer's stated weakness: if the work stops at 100 of 119 samples, the repository holds two emitters.

About 8,500 lines carry over unchanged: `AmbientProvider`, `Naming` without its text scanner, `Runtime`, `Inspection`, and the compile and deploy files.

## The first piece

One author builds all nine stages, thin, with nothing to fall back on. Splitting it would give several designs, because the data passed between stages is the design.

Both critics said the designer's three samples were too easy to kill the approach, so the hard cases are added:

| Program | What it puts under pressure |
|---|---|
| `HelloMist` | Starting from what the program reaches. The old emitter writes 2,223 lines of C# for it, including 18 copies of `Standard.Result`. |
| `GenericOptionals` | Closed copies, optionals, a pattern that opens one, `??`. |
| `AsyncDropChaining` | Function values, waits inside members written as sync, releases that wait. No spike covered this. |
| The evaluation-order programs L01, L02, L03, L05, L06 | If order is decided once, they pass with no code written for them. |
| `ClosingRoutedCalls` from `RuntimeDependentValues` | A value known only at run time, handed on through hidden parameters. |
| A constructor from `DropSemantics` that needs tracking | Construction state as ordinary steps. |
| A place chosen by a `switch` and lent across a wait | Stage 6. |
| A struct that inherits a member and restates a default | The case where one call spells differently in different bodies. |

Any one of these results stops the approach, with the old emitter untouched and only this piece lost:

1. A stage needs to know where an expression sits, needs a value passed by a side table, or the compiler side has to name a C# limit to produce correct steps.
2. The printer has to decide order, or a release cannot be written as a step.
3. Starting from what is reached still drags in most of Standard.
4. The piece passes about 12,000 lines including the 3,450 reused. By the designer's count, on 2026-08-27 the old folders held 43 samples in 5,366 lines.

## The first piece: results

Built on `spike/staged-emitter` at `bd1cb549a` by eleven worker tasks (MIST-4579 to MIST-4590), 2026-12-26. I reran the build, every program on both emitters, the rule searches, the census, format and the full suite on another machine. My run agrees with the workers' reports on every point. Nothing is on main.

| Hard case | Result |
|---|---|
| `HelloMist` | Same output. 316 lines of C# against 2,223, because Standard is emitted only where reached. |
| `GenericOptionals` | Same output. One closed copy per use of a generic. |
| `AsyncDropChaining` | Same output. Waits and releases that wait are steps. |
| The evaluation-order programs L00 L01 L02 L03 L05 L06 | All print the right answer. The standard pipeline gets six of the fifteen cases in them wrong. No rule about order was written for any construct. |
| `ClosingRoutedCalls` | Same output. A run-time value is an ordinary field or parameter: 10 hidden parameters against 14. |
| A constructor from `DropSemantics` that needs tracking | Partly. Four cut-down programs match. The whole sample does not run yet: 22 of its 29 bodies lower. Construction state is an ordinary true/false local, and no signature carries it. |
| A place chosen by a `switch` and lent across a wait | Same output (`ChosenPlaceAcrossWait`). |
| A struct that inherits a member and restates a default | Same output (`InheritedDefault`). |

In all, 21 programs run on the new emitter and four more are refused with one error that names the construct.

| Measure | Value |
|---|---|
| New code, stages 1 to 9 | 7,515 lines in 47 files |
| The check on the lowered form | 1,684 lines |
| Release duties and the census tool | 801 lines |
| Thread-static fields, imports from the old emitter | 0 and 0 |
| Bodies of `AllFeaturesV2` that lower (stages 1 to 4 only) | 1,491 of 2,148, 69% |
| Statements of `AllFeaturesV2` that lower | 3,486 of 10,436, 33% |
| Bodies the check rejects, bodies that crash | 0 and 0 |
| Different things still missing | 290 in bodies, 344 declarations refused |
| Tests written for the new code | 178 cases in 17 files, all on hand-built input |
| Whole suite | 39,481 pass |

### The four stopping results

1. **A stage needs to know where an expression sits, a side table, or a C# limit on the compiler side.** Did not show up in any task.
2. **The printer decides order, or a release cannot be a step.** Did not show up.
3. **Starting from what is reached still drags in most of Standard.** Did not show up. `HelloMist` emits no Standard at all, and all of `AllFeaturesV2` reaches 33 Standard type definitions.
4. **Size: the piece passes about 12,000 lines including the 3,450 reused.** Reached. Stages 1 to 9 with the reused code are about 11,000 lines; with the check and the release duties, about 13,000.

On the fourth: the piece does more than the one the line was drawn for. It has the check, which the critics added afterwards, and it lowers two thirds of the bodies in `AllFeaturesV2`, not a few programs. But the count is what it is, and the old emitter was also small when it did little: 5,366 lines for 43 samples in August. Starting small proves nothing.

What decides whether this design sprawls is what each further construct costs. Between the two integrations the new code grew by 916 lines while 668 more statements of `AllFeaturesV2` lowered and three hard cases came in. The evaluation-order task added nine kinds of construct and came out with 234 fewer lines in the old ordering code than it started with. That is the right direction and too short a run to call. **The number to watch is lines added per statement newly lowered. If it rises as the harder two thirds come in, the design is sprawling too.**

### What it found that the design did not expect

- **The new emitter's C# was longer, and one rule fixed most of it.** At the integration it wrote 20 to 60 percent more lines than the standard pipeline for a program's own code, because every read is a temporary of its own. See "Folding" below. It still prints every name in full (`global::L01.Counter`), against the ruling that emitted C# uses the shortest name that binds.
- **Some language decisions live inside the old emitter.** When a `with` block releases its value is decided there, so analysis has no answer to hand over. Each such decision has to move into analysis before the new emitter can use it. Nobody has counted them.
- **The check is not independent of the lowering.** Both read the same list of what a body owes. Where that list was wrong, both agreed, and one wrong body got through. The comparison with the standard pipeline caught it.
- **Same output as the standard pipeline cannot be the bar everywhere.** The new emitter differs on purpose in seven programs: the six evaluation-order ones, and a constructor that fails after storing a linear field, which the old emitter never releases.
- **Refinements lower as their base type.** That matches the ruling that refinements are checked at compile time only, but not every place a refinement can carry a run-time test was examined.
- **The merge of three branches broke one program with no text conflict**, and the fix was a new rule in the folding stage. Parallel work on the lowering collides more than the plan assumed.

### Folding

One more task (MIST-4591) put every decision to fold a temporary back into one file of 253 lines, `TemporaryFolding.cs`. `spike/staged-emitter` now holds it, at `4ced0b56f`.

The rule: a temporary is written inline only if it is used once and can move past everything between where it was computed and where it is used. Anything that could run code blocks the move: a call, a getter, an element read, a wait. The default is to leave the temporary alone. So a gap in the rule costs a longer line, not a wrong answer. The old emitter works the other way: it nests by default and keeps lists of what might run code, and its ordering defects are the forms those lists miss.

| | Before the rule | After | Standard's own code |
|---|---|---|---|
| All 23 programs, lines of C# | 5,097 | 3,811 | 3,843 |
| Temporaries | 1,288 | 430 | not counted |
| `HelloMist` | 316 | 196 | 189 |
| `ClosingRoutedCalls` | 706 | 470 | 444 |
| `ConstructionStates` | 424 | 404 | 285 |
| `SessionFromStorage` | 221 | 196 | 132 |

Code with guarded releases and ownership flags is still a third to a half longer than today's. Everything else is level.

I reran it: every program prints what it printed before, and 39,511 tests pass.

Because this is the one stage where a mistake gives a wrong program, four reviewers then read the rule and wrote 20 programs meant to make folding change an answer. None found a hole by reading. 17 of the 20 run on the new emitter, and all 17 print the same before and after folding.

One of those programs found a defect somewhere else. A struct member that passes itself by value and then changes itself, `Join(this, Bump())`, prints 55 on the new emitter where 45 is right. The lowering copies a local at the moment it is read, but its list of what to copy left out a struct's own `this`. The design's claim is that this list is short and closed where the old emitter's lists are open. The list was still incomplete, and nothing in the code made the gap visible.

### Every kind of read decided

The next task (MIST-4592) made that list total. One 77-line file, `Reads.cs`, gives the answer for every kind of thing a body can read: already fixed, must be copied, or keeps its identity as a place. A kind with no stated answer stops the compiler. `spike/staged-emitter` holds it at `2fad689db`, and I reran it: every program as expected, 39,568 tests pass.

Writing the list out found three more wrong reads besides the struct's `this`:

| Read | Before | Now |
|---|---|---|
| A struct's own `this`, in five positions | Saw the later change | Right |
| A struct's `this` as a switch subject with a guard | Read after the guard | Right |
| The holder of a swapped field | The swap wrote to the wrong object | Right |
| An owned struct lent to a `borrowed` parameter | The callee changed a copy | The callee gets the lender's storage, as ruled on December 12 |

Four constructs that had given wrong output or C# that did not compile are now refused by name. The cost was 160 lines, and 46 of the 47 existing programs emit C# of the same size as before. Five bodies of `AllFeaturesV2` that used to lower are now refused because what they lowered to was wrong: 1,486 of 2,148 lower.

One case is unexplained. A function value inside a struct member that reads `this` prints, on the standard pipeline, the value after a later change. Nobody has worked out whether that is an old defect or a language question. The new emitter refuses it for now.

### Build time

On four small programs the new emitter builds in about 2.0 seconds against 2.7 for the standard pipeline, with the check on. It writes far less C#, since Standard is emitted only where reached. Nothing larger can be timed until a whole sample runs.

### What it does not show

- No sample from the hard areas runs whole: not `DropSemantics`, not `RuntimeDependentValues`.
- `AllFeaturesV2` has never gone through the new emitter as one program. The 69% is the compiler side only.
- Only 22 of the 110 large bodies lower. The large bodies hold half the statements.
- Compile time with the check on is not measured.

### What it means for the test count

Of the 38,129 cases in `Mist.Tests`, 10,876 sit in the 697 files that name the old emitter's folders. That is 28%. Replacing the emitter can remove that share and no more: the other 72% test the parser, the program model, analysis and the CLI.

The new code has 178 cases for about 10,000 lines. The old folders have 10,876 for 117,908. That comparison flatters the new code, which is young and has had no edge-case campaign run against it.

## Language questions the old emitter answers itself

The rule of the new design is that the backend decides only how to spell a program in C#. Everything about what the program does has to be answered on the compiler side: in analysis, or in the lowering stages that know nothing of C#. Building the first piece showed the old emitter breaks that rule (the release at the end of a `with` block), and nobody had counted how often.

A read-only survey counted it. Seven readers each took one theme across the old `Emitter` and `Lowering` folders, and a checker grouped their 131 reports into 42 questions and opened the code for each. Nothing was built or run, and the line counts are rough. The full table is in `backend-restructure-map.md`.

| Verdict | Questions | Old backend lines, roughly |
|---|---:|---:|
| Confirmed: the backend answers a question about the program | 34 | 18,800 |
| Refuted: a C# or .NET limit, which is the backend's own job | 7 | 11,000 |
| Not checked | 1 | 900 |

Of the 34 confirmed:

- **10 have no answer anywhere else.** What the old emitter happens to do is the only definition.
- **17 extend an answer analysis has in part.**
- **7 are a second copy of an answer analysis also computes.** The clearest is what ending a value runs: `PurityJudge.Exits` says in its header that it mirrors the backend's `DropInsertion`, and the two already test different things. "Does this wait" has at least three separate answers.

The eleven largest, and where the first piece puts each:

| Question | Old lines | Answered elsewhere | In the new emitter |
|---|---:|---|---|
| Was this storage really constructed, so that ending it runs its release | 2,800 | In part | A true/false local in the steps, from analysis. Built for locals, fields and constructors. |
| Is a property that several switch arms test read once | 2,400 | No (the spec states the rule) | The lowering. Built for properties, lists and tuples. |
| Which body a call runs inside an inherited default | 1,600 | In part | One table of closed members. Built for structs. |
| What a field or `default(T)` holds when the program wrote nothing | 1,100 | In part | The lowering. Partly built. |
| Does a pattern test the struct itself or a copy | 1,000 | In part | `Reads.cs`. Built. |
| What is released when a constructor fails part-way | 1,000 | In part | A flag per field. Built; chains with computed arguments refused. |
| When an inserted release that waits completes | 800 | In part | Steps. Built for the programs it has. |
| Does an operation see a place as it was, or as a later operand left it | 700 | In part | `Reads.cs`. Built. |
| What ending a value runs | 650 | Yes, a second copy | From analysis only. Partly built. |
| Does a borrowed struct share the lender's storage or copy it | 630 | In part | `Reads.cs`. Built. |
| Does this wait | 560 | Yes, three copies | One whole-program pass. Built. |

**What this means for the plan.**

- These 34 questions are the list of what the compiler side has to own. Each needs exactly one home. The first piece already gives one to the eleven largest, at least in part.
- The ten with no other answer need a written rule before the old emitter is deleted, or its behaviour goes with it. They are: switch reads, operand order around a wait, a default that writes its struct receiver, the order of field initializers and constructors, the order of releases and stores, the order of static initializers, release through a base-typed slot, a constant pattern in a generic body, what `Console.Write` prints for a value with numeric conversions, and two refusals (`MIST0009`, `MIST0702`) that are language rules raised only in the backend.
- Two of those ten are inconsistent inside the old emitter today. Whether a default's writes reach the caller's struct depends on unrelated things in the default's body, such as whether it holds a lambda. Field initializers run before the base constructor in an ordinary class and after it in some generic ones.
- The seven refuted groups are real backend work that stays in the emitter: carrying a loan across a wait (3,100 lines), refusals for .NET generics limits (3,000), holding references across a wait (1,900), and what a run-time type test must recheck (1,700).

## What the critics added

- **A check on the lowered form.** Each owned local released once on every way out, every operand evaluated before use, no type left open. It finds the release-after-throw defect that passed the baseline, without running a program.
- **Signatures and hidden parameters as values, before any member is printed.** Today signatures are compared as C# text.
- **A missing construct is a named compile error**, so the remaining gap is a list, and progress is counted in statements, not bodies.
- **Keep the prototype's per-body path only as a measuring tool.** Do not land it as a fallback.

## What no design answered

These are yours, and none blocks the first piece.

- **What the last two weeks of edge-case work protected.** The samples barely see it: of 2,322 backend commits since December 22, 26 touched `samples/`. A green baseline proves roughly the December 10 compiler plus ten samples. This is where your thousand regressions come from.
- **A rule that stops the same growth afterwards.** Edge-case tasks dispatched at the old rate could refill any design.
- **Language work landing meanwhile.** 605 commits touched the program model or analysis since December 22. The frozen emitter still has to compile against them, and a new bound node has to be handled twice or wait.
- **A language question hiding in the emitter.** A loan that C# cannot carry across a wait becomes a `Clone` today. Whether Mist copies there should be settled in the language, not in stage 6.
- **Queries.** A flat body has to be folded back into one expression for a C# expression tree, or the query refused. No sample uses one, so the baseline cannot tell.
- **The 74 or so diagnostics raised while emitting.** Each is a language rule to keep, or a C# limit the new stages could lift.

## Decisions the build needs from you

In the order they come up. The first piece needs none of them.

1. **A new stage in the compiler** between analysis and the backend, owning closed declarations, body order, releases and waits.
2. **Freezing the old emitter** from step 0: no fixes, the 17 confirmed defects included, and new features that need emission wait.
3. **Closed copies only** for every generic with known arguments. This replaces Requirement 12 of `specs/generics-type-arguments` and Requirement 8 of `specs/generic-constraints`, and changes four baseline lines that print .NET type names.
4. **Standard emitted only where reached**, and what a Mist library exposes to a C# project.
5. **How progress is recorded.** The testing rules allow one orchestrator. Last time two were allowed, one per pipeline.
6. **Deleting the emitter-bound tests with the old emitter**, as in October: up to 701 files.
