# C# backend: what needs restructuring

Written 2026-12-26 from a read-only mapping of `Source/Mist/Backends` at `040dea3ea`. Sixty-eight agents classified every backend file, every backend commit since December 11 and every thread-static field, and did eighteen focused readings. I read their findings myself.

**How far to trust it.** Everything below came from reading code. Nothing was compiled or run, so every "wrong output" is a lead until the spikes report. A second reader checked the 62 heaviest claims: 43 held, 18 held in part, 1 was wrong. The per-file percentages come from one reader per file and have no second reading. Numbers are for `040dea3ea`; main has moved 74 commits since.

## The short version

The compiler has a frontend, an analysis stage and a printer. It has no step between them that rewrites the program into a simpler one. Every job that step would do is done inside the printer, while it is writing C# text:

- deciding evaluation order and where temporaries go
- turning switches and patterns into tests and branches
- placing releases and awaits
- copying a generic declaration per set of type arguments
- flattening inherited structs and copying default member bodies

Text is the worst place to do that work. A printing routine can only append characters, so it cannot say "run this statement first" or "wrap what you already wrote". The backend works around that with thread-static fields, tables that swap a tree node for replacement text, and a planning pass that has to guess what the printer will do. Each fix then handles one construct in one position, because nothing makes positions alike first.

That is one cause with three faces, and a fourth cause that is ours:

1. **Printing returns text.** Nothing can be handed back to the enclosing statement.
2. **No lowered form of a body.** Order, temporaries, storage locations, releases and suspension points are not written down anywhere, so each consumer works them out again.
3. **Whole-declaration rewrites happen while printing.** Copies per closing, struct flattening and default-member copies are made by printing the same tree again under a different ambient setting, so every printing routine has to know which copy it is in.
4. **The way we worked.** 1,423 of the 1,623 backend commits since December 11 are fixes. 790 are about a construct in one syntactic position. 31 are refactors.

## Your suspicions, checked

| Suspicion | Verdict | What the evidence shows |
|---|---|---|
| A stage is missing | Yes | No lowered form exists. The bound tree is a typed copy of the source. Order of operands is written down four separate times (flow graph builder, hoisting planner, capture sequence, stack suspension flow). |
| Not enough abstraction | Yes, one in particular | About 447 `BodyEmitter` routines take a writer; 288 return nothing and 101 return a yes/no. None can return "what must run before, after or around this". |
| Thread-statics as data passing | A symptom of the two above | 301 fields. See the breakdown below. |
| `BodyEmitter` is 141 files | It does about ten jobs | Of its 34,700 lines, about 6,100 are spelling. The rest decide order, storage locations, awaits, switch shapes, union and generic representation, leases and releases. |
| Too many generics mechanisms | Yes, and they answer five different needs | See "Generics" below. One copy per closing would not remove most of them by itself. |

### The 301 thread-static fields

| Kind | Count | What it is | What it should be |
|---|---|---|---|
| Position context | 97 | "Where is printing now": current member, async or not, enclosing switch, receiver | An explicit context value passed down |
| Up-front tables | 84 | Whole-program answers computed before printing | One plan object, built once, read-only |
| "Was this used" flags | 51 | So support code is emitted later | One collector object |
| Channels | 47 | Carry something between an inner expression and an enclosing statement | Gone, once printing no longer returns bare text |
| Guards, caches, counters | 22 | | Ordinary locals or fields |

214 of the 301 are still being changed after printing has started. `BodyEmitter` owns 75, `ConstructionLowering` 19, `LifetimeLowering` 15, `TypeNameEmitter` 14.

`CSharpEmitterV2.Transpile` opens 48 scopes and runs 28 resets, ordered only by line position. It had about 7 scopes on November 1, 25 on December 20 and 43 on December 24. Reading a scope before it is opened mostly answers "no" or "empty" without an error.

## What you did not list

**Stage 5 and the backend repeat each other, and have drifted.**
- The backend imports Stage 5 in 325 files and mostly calls it again as a library. The pipeline hands over one object.
- A method's lifetime plan is never kept. The backend solves it at least three times per method, with different inputs.
- `DropInsertion` (backend, 1,237 lines) partly decides releases itself. `PurityJudge.Exits` (Stage 5, 631 lines) is a hand-written copy of those rules whose comment says the two must match. They already differ.
- 106 places in Stage 4 and Stage 5 are shaped by how the emitter writes C# or by a C# limit. No code crosses the two-seams rule, but the knowledge does.

**The same question has many answers.** About 45 helpers ask "can this run code or throw", 55 ask "is this a storage location", 60 ask "what does this write", and 9 separate walkers ask "does this suspend". "Which expression does this assignment write" is written out at least 14 times. From the places where two answers differ, I picked the 23 that could change a program's output. A spike is running them now.

**The backend fights C#'s own name lookup.** It emits C# that looks hand-written: overloads, private members, inheritance. C# then resolves every emitted name again, and can choose differently from Mist. A group of mechanisms exists only to stop that: pinning overloads with casts, renaming, qualifying calls, widening accessibility for copies, reaching private members through accessors. I have not sized this group precisely; `C# names` alone is 2,970 lines, half of it workaround.

**`unknown` spelled as `dynamic`.** 1,852 of `UnionSpecialization`'s 3,874 lines serve closings that hold `unknown`. The backend plans the whole program repeatedly, keeps a copy only if a hand-written check predicts C# would bind the copied bodies the same way, and otherwise keeps the shared generic without a diagnostic. The spec records that some of those fallbacks give wrong answers.

**Decisions are made by re-reading generated text.** Hidden generic values are built as C# strings, and later passes decide things by searching that text. Stage 5 and the backend decide "which union members need a factory" separately; the backend's version compares emitted C# text.

**Emission is order-sensitive.** The main generics scopes read each other in cycles, handled by re-running them until nothing changes. Emission interns new types, and the order types are interned in reaches the output.

**Refusals and crashes at the last step.** The backend reports 39 diagnostics while emitting. The internal-error fallback, MIST0424, is called from 45 places. Some unsupported shapes become exceptions in the compiled program.

**The tests are welded to the current shape.** About 11,300 test cases sit in files that use backend internals. By sampling 80 files: roughly a quarter compare emitted text exactly, a third check a fragment of it, and 40% check a decision. Almost none run a compiled program. 60–80% are in files that open thread-static scopes by hand. `AllFeaturesV2` reaches about half of the backend's branches. So half the backend has no check that would notice a behaviour change, and most of the tests that exist would break under any real restructure whether or not behaviour changed.

## Where the lines are

| Family | Lines | Follows from Mist's rules | Chooses a C# representation | Works around a C# limit | Spelling |
|---|---|---|---|---|---|
| Generics: hidden run-time values, witnesses | 27,564 | 10% | 48% | 30% | 12% |
| Other emitter core | 18,004 | 14% | 43% | 24% | 19% |
| Generics: copies per closing, struct inheritance | 17,428 | 6% | 39% | 44% | 10% |
| Ownership, leases, drops | 16,035 | 26% | 30% | 30% | 15% |
| .NET interop | 8,443 | 6% | 78% | 11% | 6% |
| Construction state | 8,233 | 19% | 44% | 21% | 16% |
| Union carriers, optionals | 7,242 | 13% | 42% | 30% | 16% |
| Async | 6,039 | 21% | 35% | 34% | 9% |
| Switches and patterns | 5,734 | 15% | 22% | 46% | 17% |
| Hoisting, evaluation order | 4,919 | 29% | 26% | 36% | 9% |
| Packed, enums, flags | 3,626 | 18% | 38% | 21% | 23% |
| C# names | 2,970 | 2% | 28% | 50% | 20% |
| **All** | **126,237** | **14%** | **42%** | **31%** | **13%** |

Two things to read from it. Files that restructure evaluation while printing hold about 63,400 lines, half the backend. And only 14% was classed as following from Mist's rules alone, which understates what a middle step would take over: readers counted "one copy per closing" and "flatten the struct" as C# representation, although any backend without generics or struct inheritance needs the same rewrites.

### What the fixes were about

| Cause | Commits |
|---|---|
| How generics are represented | 466 |
| A C# compile rule, other | 155 |
| Copy versus reference | 132 |
| Release placement | 110 |
| Async | 109 |
| Union representation | 104 |
| Naming | 102 |
| Struct inheritance | 98 |
| Construction, defaults | 63 |
| .NET behaviour | 61 |
| Evaluation order | 57 |
| Switches | 41 |
| Packed | 30 |
| Other | 95 |

The most common pairs: generics with unions (35), generics with abstracts (33), generics with defaults (21).

## Generics

The mechanisms serve five separate needs. They are tangled because each was added as a printing-time special case that the others then had to know about.

| Need | Would any backend have it? | Mechanisms | Lines, about |
|---|---|---|---|
| A value known only at run time (`Ring<n>`) travels as hidden fields and parameters | Yes | `SlotRoutes`, `SlotReach`, `SlotSensitivity`, `SlotPredicates`, `StaticHolders` and helpers | 5,000 |
| A shared C# generic body needs facts about `T`: its default, its constructors, its identity | Only where one body serves many type arguments | Closing, constructor, default and context-key witnesses; factories that repair zero-filled structs; stamps | 8,000 |
| C# has no spelling for the declaration, so it is copied per closing | Any backend that copies | `UnionSpecialization`, growth checks, placement and visibility of copies | 6,000 |
| `unknown` views of generics | The need, yes; `dynamic`, no | Half of `UnionSpecialization`, `SlotBases`, `BaseMembers`, unknown closings and unions | 4,000 |
| Structs cannot inherit and default members box a struct, so bodies are copied | The copying, yes; the C# naming forms, no | `StructFlattener`, `DefaultMemberDuplication` (142 commits) and about fifteen helpers | 3,000 |

**My earlier claim needs correcting.** I told you one copy per closing "should remove the default, constructor and context-key witnesses". The readers judged that only partly true. Of about 80 mechanisms, they expect eight to go entirely, and most of the rest to shrink or stay, because run-time values still need a route, `unknown` still spans every copy, and each copy brings its own naming and accessibility work. A spike is measuring what actually goes idle.

## What needs restructuring

In order of how much each one removes.

**1. Body emission needs a lowered form.** A step that rewrites each body so that order, temporaries, storage locations, releases and awaits are explicit, with surface forms (compound assignment, `?.`, `??`, interpolation, foreach, switch) expressed through a small core. C# emission of a body then becomes a direct printer, plus a few small rewrites for limits that are truly C#'s. It replaces the hoisting planner, the 47 channels, the two replacement tables, the nine ways to print a switch, the four copies of operand order, and the helper families above. It covers the families that hold about 48,000 lines.

**2. Declaration rewrites belong before printing.** Flattening structs, copying default members, making a copy per closing and turning run-time dependent values into ordinary parameters and fields are all "make new declarations from old ones". Done as a step that produces declarations, the printer never needs to know which copy it is in. Today 103 backend files consult `UnionSpecialization` and 84 consult `SlotRoutes` for that reason.

**3. One plan object and one context value.** The 84 up-front tables become one read-only plan, built by passes with stated inputs. The 97 context fields become a value passed down. This is needed under any option.

**4. One hand-off from Stage 5.** Per-body facts (flow graph, lifetime plan, release points) computed once and passed explicitly. The mirrored drop rules collapse into one.

**5. The emitted C# should not be open to reinterpretation.** A decision about how much emitted C# must look hand-written decides how much of the pinning, renaming and accessibility machinery can go. You ruled on December 13 that generated C# should stay readable, so this is yours.

**6. `unknown` without `dynamic`,** or with far less of it. I have not studied alternatives.

**7. A behaviour check that survives a restructure,** before anything else moves.

## Three ways to go

**A. Tidy in place.** Merge the duplicate helpers, turn thread-statics into passed values, split `BodyEmitter` by job, give switches one planner. Emitted text stays the same, so text assertions keep passing.
- Fixes: the disagreement bugs, readability of the code.
- Does not fix: positions are still not made alike, so the stream of one-position fixes continues and the code grows back.
- Risk: low. Most test files still need rebinding, because they open scopes by hand.

**B. Restructure inside the backend only.** Printing produces a small C# tree, not text; a statement can receive "run this first". Plan object and context value as in 3.
- Fixes: channels, replacement tables, the predict-the-printer planner, most thread-statics.
- Does not fix: order, releases and awaits are still decided in C#-specific code, and Stage 5 still repeats the backend. It deepens the investment in the part you call a crutch.
- Risk: medium. Emitted text changes, so about 60% of the 11,300 backend test cases are exposed.

**C. Add the middle step.** Lowering of bodies, then declaration rewrites, both knowing nothing about C#. The C# backend shrinks toward representation choices, a few C#-only rewrites and a printer. Migrate body by body: a body the new path cannot handle yet is emitted whole by the old emitter.
- Fixes: all of 1 to 4, and gives a later backend the same input.
- Costs and risks:
  - The largest change. Two emitters coexist until the last body moves, so the code gets bigger before it gets smaller.
  - The text-bound tests cannot follow. They are replaced area by area with tests on lowering decisions.
  - Stage 5 keeps many facts keyed by tree node (`LifetimePlan` has about 17 such tables). Lowering has to read them as it goes, or they are lost.
  - Bodies that touch generics machinery may be most bodies. If so, the body-by-body migration stalls until step 2 is done.
  - Fixes keep landing in the old emitter meanwhile: 74 commits reached main tonight.

**My recommendation is C, entered through steps that help under any option:** the behaviour check (7), the plan object (3) and the Stage 5 hand-off (4). I would not start A alone. It spends effort on code that C replaces and leaves the growth mechanism in place.

I am not confident about the order of steps 1 and 2 inside C. The lowered-bodies spike reports which constructs keep bodies out of the new path, and that list decides it.

## Spikes running

All four are on Carbonek, described only as ordinary coding or deep reasoning, on their own branches. Nothing goes to main.

| Task | Branch | Question it answers |
|---|---|---|
| MIST-4557 | `spike/backend-probes` | Are the 23 suspected wrong-output cases real? |
| MIST-4558 | `spike/backend-cost-profile` | Where does emission spend its time, and how often are whole-program plans rebuilt? |
| MIST-4559 | `spike/backend-specialize-all` | With one copy per closing for every generic: what breaks, and which mechanisms go idle? |
| MIST-4560 | `spike/backend-lowered-bodies` | What share of real method bodies can a lowered form with a small printer handle, how many lines does it take, and what blocks the rest? |

## Decisions that are yours

1. Whether backend edge-case fixes keep landing in the old emitter while this is decided.
2. How behaviour is protected during a restructure. Task records hold runnable reproductions with expected output; banking them as samples is the sanctioned route, and it is a large addition.
3. How much emitted C# has to look hand-written.
4. Whether to go A, B or C, once the spikes have reported.

## What this mapping did not cover

- Stage 4 and Stage 5 grew by about 57,000 lines in the same two weeks. Nobody asked why.
- Ownership, construction, unions, .NET interop and packed types (about 61,000 lines) had no focused reading of their own.
- Causes were counted in commits, not in lines added.
- The struct, switch and "what stands in the way of copying everything" readings had no second reader.
- No compile times and no output sizes; the cost-profile spike supplies them.
