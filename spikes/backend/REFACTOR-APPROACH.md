# C# emitter: the refactor approach

Written 2026-12-26, after [backend-restructure-map.md](backend-restructure-map.md). The map says what is wrong. This says how to get out.

It comes from a design round run the same day: three readers inventoried the emitter, three designers each made the strongest case for one approach, and two critics opened the code to break each design. Nothing was built for this document. Sizes are estimates unless they say measured.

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
