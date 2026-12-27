# C# backend: what needs restructuring

Written 2026-12-26. It has four layers of evidence, and they are not equally strong.

- **A read-only mapping** of `Source/Mist/Backends` at `040dea3ea`. Sixty-eight agents classified every backend file, every backend commit since December 11 and every thread-static field, and did eighteen focused readings. A second reader checked the 62 heaviest claims: 43 held, 18 held in part, 1 was wrong. The per-file percentages and the commit labels come from one reader each.
- **Eight spikes** run overnight on Carbonek, each on its own branch from main `f2b0025d6`. These compiled and ran programs. I rebuilt two of the results myself.
- **A check of this document.** Four agents compared its numbers with the sources and three argued against its recommendation. Their corrections are applied, and their strongest objections changed the recommendation. See "The recommendation, after being attacked".
- **A trial of shared answers**, run later the same day on Carbonek. Each of the eight defect groups got one answer on its own branch, and I merged them and reran every program myself. All 17 defects closed, and reading the changes then found 12 new regressions that every check had passed. See "The shared answers round".

## The short version

The compiler has a frontend, an analysis stage and a printer. It has no step between them that rewrites the program into a simpler one. Every job that step would do is done inside the printer, while it is writing C# text:

- deciding evaluation order and where temporaries go
- turning switches and patterns into tests and branches
- placing releases and awaits
- copying a generic declaration per set of type arguments
- flattening inherited structs and copying default member bodies

Text is the worst place to do that work. A printing routine can only append characters, so it has no common way to say "run this statement first" or "wrap what you already wrote". The backend works around that with thread-static fields, tables that swap a tree node for replacement text, and a planning pass that has to guess what the printer will do.

That is one cause with three faces, and a fourth cause that is ours:

1. **Printing returns text.** Nothing can be handed back to the enclosing statement in a common form.
2. **No lowered form of a body.** Order, temporaries, storage locations, releases and suspension points are not written down anywhere, so each consumer works them out again.
3. **Whole-declaration rewrites happen while printing.** Copies per closing, struct flattening and default-member copies are made by printing the same tree again under a different ambient setting, so every printing routine has to know which copy it is in.
4. **The way we worked.** 1,423 of the 1,623 backend commits since December 11 are fixes, and 31 are refactors. 1,260 of them were made on December 22 to 25, 698 on December 23 alone.

What the spikes then showed, in one line each:

- **The duplicated answers cause real defects.** 17 of 23 suspected cases misbehave.
- **A lowered form works for simple bodies.** With a small printer and no knowledge of C#, it covers 42% of bodies but 15% of statements. Nothing in the hard families was tried.
- **Copying every generic is feasible and cheap, and removes no compiler code.** It also conflicts with written requirements.
- **The bound model cannot be rewritten in place.**
- **Speed is not a reason to restructure.**
- **No spike made any old code deletable.**

## Your suspicions, checked

| Suspicion | Verdict | What the evidence shows |
|---|---|---|
| A stage is missing | Yes | No lowered form exists. The bound tree is a typed copy of the source. Order of operands is written down four separate times (flow graph builder, hoisting planner, capture sequence, stack suspension flow). |
| Not enough abstraction | Yes, one in particular | About 447 `BodyEmitter` routines take a writer; 288 return nothing and 101 return a yes/no. They have no common way to return what must run before, after or around an expression. |
| Thread-statics as data passing | A symptom of the two above | 301 fields. See the breakdown below. |
| `BodyEmitter` is 141 files | It does about ten jobs | Of its 34,700 lines, about 6,100 are spelling. The rest decide order, storage locations, awaits, switch shapes, union and generic representation, leases and releases. |
| Too many generics mechanisms | Yes, and they answer five different needs | See "Generics" below. One copy per closing does not remove them by itself. |

### The 301 thread-static fields

| Kind | Count | What it is | What it should be |
|---|---|---|---|
| Position context | 97 | "Where is printing now": current member, async or not, enclosing switch, receiver | An explicit context value passed down |
| Up-front tables | 84 | Whole-program answers computed before printing | One plan object, built once, read-only |
| "Was this used" flags | 51 | So support code is emitted later | One collector object |
| Channels | 47 | Carry something between an inner expression and an enclosing statement | Gone, once printing no longer returns bare text |
| Guards, caches, counters | 22 | | Ordinary locals or fields |

214 of the 301 are still being changed after printing has started. `BodyEmitter` owns 75, `ConstructionLowering` 19, `LifetimeLowering` 15, `TypeNameEmitter` 14.

`CSharpEmitterV2.Transpile` opens 48 scopes and runs 28 resets, ordered mostly by line position. It had about 7 scopes on November 1, 25 on December 20 and 43 on December 24. Reading a scope before it is opened mostly answers "no" or "empty" without an error.

## What you did not list

**Stage 5 and the backend repeat each other.**
- The backend imports Stage 5 in 325 files and mostly calls it again as a library. The pipeline hands over one object.
- A method's lifetime plan is never kept. For an ordinary method with a body the backend solves it at least three times, with different inputs. Measured: 9,579 plans for 3,172 bodies in one compile.
- `DropInsertion` (backend, 1,237 lines) partly decides releases itself. `PurityJudge.Exits` (Stage 5, 631 lines) is a hand-written copy of those rules whose comment says the two must match. Their text already differs in one real input; no changed output has been shown.
- 106 places in Stage 4 and Stage 5 are shaped by how the emitter writes C# or by a C# limit. No code crosses the two-seams rule, but the knowledge does.

**The same question has many answers.** About 45 helpers ask "can this run code or throw", about 55 ask one of four related questions about storage, 60 ask "what does this write", and 9 separate walkers ask "does this suspend". "Which expression does this assignment write" is written out at least 14 times. From the places where two answers differ, I picked the 23 that could change a program's output. A spike ran them: 17 make a valid program misbehave.

**The backend fights C#'s own name lookup.** It emits C# that looks hand-written: overloads, private members, inheritance. C# then resolves every emitted name again, and can choose differently from Mist. A group of mechanisms exists only to stop that: pinning overloads with casts, renaming, qualifying calls, widening accessibility for copies, reaching private members through accessors. I have not sized this group precisely; `C# names` alone is 2,970 lines, half of it workaround.

**`unknown` spelled as `dynamic`.** 1,852 of `UnionSpecialization`'s 3,874 lines serve closings that hold `unknown`. The backend plans the whole program repeatedly, keeps a copy only if a hand-written check predicts C# would bind the copied bodies the same way, and otherwise keeps the shared generic without a diagnostic. The spec records that some of those fallbacks give wrong answers.

**Decisions are made by re-reading generated text.** Hidden generic values are built as C# strings, and later passes decide things by searching that text. Stage 5 and the backend decide "which union members need a factory" separately; the backend's version compares emitted C# text.

**Emission is order-sensitive.** The main generics scopes read each other in cycles, handled by re-running them until nothing changes. Emission interns new types, and the order types are interned in reaches the output.

**Refusals and crashes at the last step.** The backend reports 39 diagnostics while emitting. The internal-error fallback, MIST0424, is called from 45 places. Some unsupported shapes become exceptions in the compiled program.

**The tests are welded to the current shape.** The backend tests hold about 11,300 cases, and most call backend internals. By sampling 80 files: roughly a quarter compare emitted text exactly, a third check a fragment of it, and 40% check a decision. Almost none run a compiled program. 60–80% are in files that open thread-static scopes by hand. One compile of `AllFeaturesV2` runs 59% of the backend's executable lines (measured in MIST-4563). So about four lines in ten have no program that would notice a behaviour change, and most of the tests that exist would break under any real restructure whether or not behaviour changed.

## Where the lines are

One reader per file, no second reading.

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

### What the 1,623 commits were about

Labelled from commit messages by one reader per batch. The share labelled "about one syntactic position" is 790 of 1,623 overall, but it ranges from 30% to 70% between batches, so treat that number as rough.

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

Counting every commit that carries both tags, the most common pairs are generics with abstracts (98), inheritance with structs (91), generics with unions (89) and generics with defaults (88).

## Generics

The mechanisms serve five separate needs. They are tangled because each was added as a printing-time special case that the others then had to know about.

| Need | Would any backend have it? | Mechanisms | Lines, about |
|---|---|---|---|
| A value known only at run time (`Ring<n>`) travels as hidden fields and parameters | Yes | `SlotRoutes`, `SlotReach`, `SlotSensitivity`, `SlotPredicates`, `StaticHolders` and helpers | 5,000 |
| A shared C# generic body needs facts about `T`: its default, its constructors, its identity | Only where one body serves many type arguments | Closing, constructor, default and context-key witnesses; factories that repair zero-filled structs; stamps | 8,000 |
| C# has no spelling for the declaration, so it is copied per closing | Any backend that copies | `UnionSpecialization`, growth checks, placement and visibility of copies | 6,000 |
| `unknown` views of generics | The need, yes; `dynamic`, no | Half of `UnionSpecialization`, `SlotBases`, `BaseMembers`, unknown closings and unions | 4,000 |
| Structs cannot inherit and default members box a struct, so bodies are copied | Partly: the flattened layout and a default body per conformer, yes; copying inherited bodies and the C# naming forms, no | `StructFlattener`, `DefaultMemberDuplication` (142 commits) and about fifteen helpers | 3,000 |

**What the spikes say about my earlier claim.** I told you one copy per closing "should remove the default, constructor and context-key witnesses". Measured: copying alone removes none of them. Copying plus a 36-line change removes three of the four channels from the generated code, for declarations whose copies all have known type arguments. It removes almost nothing from the compiler: the same code still runs, asking questions whose answer is now "nothing needed". The run-time value route, `unknown` views and the work of naming and placing copies all remain. See "Spike results".

## What needs restructuring

**1. Body emission needs a lowered form.** A step that rewrites each body so that order, temporaries, storage locations, releases and awaits are explicit, with surface forms (compound assignment, `?.`, `??`, interpolation, foreach, switch) expressed through a small core. C# emission of a body then becomes a direct printer, plus a few small rewrites for limits that are truly C#'s. It is aimed at the hoisting planner, the 47 channels, the two replacement tables, the nine ways to print a switch, the four copies of operand order, and the helper families above. Those families hold about 48,000 lines, but the prototype has only been shown on the simple third of bodies. It did not touch async, unions, optionals, guarded releases or tracked construction, which is where those families are large.

**2. Declaration rewrites belong before printing.** Flattening structs, copying default members, making a copy per closing and turning run-time dependent values into ordinary parameters and fields are all "make new declarations from old ones". Today 103 backend files consult `UnionSpecialization` and 84 consult `SlotRoutes` because a copy is the same tree printed again. The spikes showed two things about how to do it: rewriting the bound model is not practical, and making the copy while lowering is.

**3. One plan object and one context value.** The 84 up-front tables become one read-only plan, built by passes with stated inputs. The 97 context fields become a value passed down. This is needed under any option.

**4. One hand-off from Stage 5.** Per-body facts (flow graph, lifetime plan, release points) computed once and passed explicitly. The mirrored drop rules collapse into one. The spikes added a reason: the lifetime plan is computed once per generic body and is only an upper bound for a copy.

**5. One answer per question.** "Can this run code", the storage questions, "what does this write", "does this suspend". The proven defects come from here.

**6. The emitted C# should not be open to reinterpretation.** How much emitted C# must look hand-written decides how much of the pinning, renaming and accessibility machinery can go. On December 13 you ruled that emitted C# uses the shortest name that binds, for readability. Whether it must look hand-written in general is still yours.

**7. `unknown` without `dynamic`,** or with far less of it. Your December design already moved some views to a generated interface. I have not studied going further.

**8. A behaviour check that survives a restructure,** before anything else moves.

## Three ways to go

**A. Tidy in place.** Merge the duplicate helpers into one answer per question, turn thread-statics into passed values, split `BodyEmitter` by job, give switches one planner. Emitted text stays the same, so text assertions keep passing.
- Fixes: the disagreement bugs, readability of the code. Each merged helper removes a duplicate at once, so the work is useful wherever it stops.
- Does not fix: positions are still not made alike.
- Risk: low. Most test files still need rebinding, because they open scopes by hand.
- Not tested by any spike.

**B. Restructure inside the backend only.** Printing produces a small C# tree, not text; a statement can receive "run this first". Plan object and context value as in 3.
- Fixes: channels, replacement tables, the predict-the-printer planner, most thread-statics.
- Does not fix: order, releases and awaits are still decided in C#-specific code, and Stage 5 still repeats the backend. It deepens the investment in the part you call a crutch.
- Risk: medium. Emitted text changes, so about 60% of the 11,300 backend test cases are exposed.
- Not tested by any spike.

**C. Add the middle step.** Lowering of bodies, with copies made during lowering. The C# backend shrinks toward representation choices, a few C#-only rewrites and a printer. Migrate body by body: a body the new path cannot handle yet is emitted whole by the old emitter.
- Would fix: 1 to 5, and gives a later backend the same input.
- Costs and risks:
  - The largest change. Two emitters coexist until the last body moves, so the code gets bigger before it gets smaller, and every question gains one more answer in the meantime.
  - Fallback is per whole body. One unsupported construct keeps every old routine that body uses, so nothing may become deletable until near the end.
  - The text-bound tests cannot follow. They are replaced area by area with tests on lowering decisions.
  - Stage 5 keeps many facts keyed by tree node (`LifetimePlan` has about 17 such tables). Lowering reads them through each node's link to its origin.
  - Fixes keep landing in the old emitter meanwhile: 74 commits reached main in one night.
  - It adds a stage. Your two-seams rule says to ask first, and the prototype's lowering already takes one fact from the backend's copy plan.

## The recommendation, after being attacked

My first recommendation was option C in a fixed order: guard behaviour, copy every generic, one answer per type representation, lower bodies, delete. I asked three reviewers to argue against it, one on how the migration fails, one on whether the evidence supports it, one on your written rules. The strongest objections hold, and they change it.

| Objection | Why it holds | What changed |
|---|---|---|
| Nothing old became deletable in any spike | Coverage is 42% of bodies but 15% of statements. 3 of the 110 bodies with 20 or more statements were lowered. Accessors, initializers and constructor chain arguments are not even counted. | C is no longer recommended outright. It needs one deciding trial first. |
| "The generics step pays off alone" was wrong | 226 lines of generics machinery stop running and 262 start. No file or class goes quiet. | The claim is withdrawn. |
| Option A was rejected without being tested | Most of the 17 defects are local: three gaps in one predicate, two statement forms missing from one walk, fixed limits, a name encoder. Shared answers would close them with no restructure. | The shared answers move to the front. |
| The guard already failed once | The first lowered-body prototype matched the baseline exactly while skipping releases when a call threw. | The guard has to be designed and shown to catch that defect before any body moves. |
| Copying every generic breaks written requirements | The generics spec says each generic declaration is emitted with its C# type parameter list. C# callers are promised public generics. It changes four baseline lines owned by another sample, which the sample rules forbid. Your December design keeps `unknown` views off `dynamic` only for declarations that are not copied. | Copying is on hold until you rule on those. |
| My step list dropped two steps I had called entry points | The plan object and the Stage 5 hand-off were in the recommendation and missing from the order. | Both are back, ahead of any lowering. |
| A copy plan fact leaks into the lowering | The prototype's lowering asks which closed types have a declaration, answered from the backend's plan. | A new stage needs a one-page design naming who owns each fact, and your approval. |
| The growth story rests on rough labels | The position label is one reader's, and most of the commits came in a four-day burst. | The map now says so. A burst of edge-case tasks is a rival explanation that no restructure would stop. |

**What I recommend now.**

1. **Do what every option needs.** None of it is wasted whichever way you go.
   - Design the behaviour check and get your approval for it. Under the testing rules it needs your exception. It must catch the release-after-throw defect when that defect is put back, and the 12 regressions from the shared answers round.
   - Give each proven defect group one shared answer: "can this run code", the storage and write questions, and the walk over nested blocks. This is the front of option A. **Done as a trial; see "The shared answers round". It closed all 17 and showed that this step is not safe before the check exists.**
   - One plan object for the up-front tables, and one hand-off from Stage 5 in which a release is decided once.
2. **Run one deciding trial for C, with a stop rule written down first.** Take ten bodies of 20 statements or more chosen at random, plus one body from each hard family: async with a value dropped across an await, a guarded release, a switch that opens an optional and a union, a constructor that needs tracking. Lower them end to end with no fallback. Measure the lines written, how many of the 45 printing-time decisions had to move, and which old routines stop running. Run the 17 defect programs on the new path.
3. **Hold copy-everything** until you have ruled on public generics for C# callers, type names in output, `unknown` views, and programs that are accepted today and would be refused.
4. **Decide between A, B and C after the trial,** on defects closed and old code deleted, not on coverage.

I have not sized any of this in lines or weeks.

**What I would not do** is rewrite the bound model in place. The closed-declarations spike shows that needs typed rewriting of the model, one rebuilt type space, and the binding tables and identity-keyed analysis results rebuilt or remapped.

## Spikes

All are on Carbonek, described only as ordinary coding or deep reasoning, on their own branches. Nothing goes to main.

| Task | Branch | Question it answers |
|---|---|---|
| MIST-4557 | `spike/backend-probes` | Are the 23 suspected wrong-output cases real? |
| MIST-4558 | `spike/backend-cost-profile` | Where does emission spend its time, and how often are whole-program plans rebuilt? |
| MIST-4559 | `spike/backend-specialize-all` | With one copy per closing for every generic: what breaks, and which mechanisms go idle? |
| MIST-4560 | `spike/backend-lowered-bodies` | What share of real method bodies can a lowered form with a small printer handle, how many lines does it take, and what blocks the rest? |
| MIST-4561 | `spike/backend-copy-witnesses` | Follow-up to MIST-4559: can a per-closing copy take no witnesses, and how many routines must change because they ask about the original declaration? |
| MIST-4563 | `spike/backend-copy-complete` | Second follow-up: get the copy-everything build through `AllFeaturesV2`, then measure which generics code never runs. |
| MIST-4564 | `spike/backend-closed-declarations` | Build a per-closing copy as a declaration of its own before emission. Does lowered-body coverage then rise, and what in the program model resists copying? |
| MIST-4566 | `spike/backend-lowered-copies` | Make the copy while lowering: hand the lowering the copy's type arguments and measure how many generic bodies the lowered path then covers. |

## Spike results

### Cost profile (MIST-4558, done)

Measured on an 18-core Apple machine, three runs each, at the spike branch's base. Results are on `spike/backend-cost-profile` in `spikes/backend/cost-profile/RESULTS.md`.

| Program | Emission | C# compile | Emitted C# |
|---|---|---|---|
| `AllFeaturesV2` | 3.14 s | 1.28 s | 248 files, 78,591 lines |
| `HelloMist` | 0.52 s | 0.45 s | 16 files, 2,223 lines |

- **Speed is not the reason to restructure.** The repeated work is real but cheap. Lifetime planning runs 9,579 times for 3,172 bodies (three times for most, 52 times for four of them) and costs 0.3 s. Union specialization is planned three times and costs 0.2 s.
- **On `AllFeaturesV2`, writing the C# takes 2.4 times as long as compiling it** (about 1.2 times on the three smaller samples). Printing source declarations and bodies is 1.2 s of the 3.1 s, and printing pack copies another 0.3 s. The rest is mostly the passes that run before printing.
- **`TypeNameEmitter.Emit` is called 192,756 times** on 18,553 distinct input objects.
- **Generic declarations in `AllFeaturesV2`:** 289 emitted as one shared C# generic, 59 copied per closing (159 copies), 29 per pack width, 103 erased. `Standard.Result` alone has 49 copies, and 18 even in a hello-world program.
- **Passing remark from the worker, not checked by me:** `dotnet format --verify-no-changes` fails on the branch's base as well as on the spike, with the same 1,038 diagnostics, under SDK 10.0.113.

### One copy per closing for every generic (MIST-4559, done)

A small switch (under 100 added lines) made the existing copy machinery choose a copy for every generic Mist declaration whose type arguments are known at compile time. Results are on `spike/backend-specialize-all` in `spikes/backend/specialize-all/RESULTS.md`, with a small program for each obstacle.

- **It mostly runs.** 110 of 119 samples print the same output when compiled one at a time. Eight stop in the C# compile and one prints different type names. The combined `AllFeaturesV2` build stops with 51 C# errors in six groups.
- **It is cheap in output.** Emitted C# grows by 5.5% in lines and 7.4% in bytes. Declarations emitted as one shared generic fall from 392 to 134; copied ones rise from 88 to 375.
- **It does not make the witness machinery go idle.** Hidden witness parameters went up, from 124 to 136. The worker's reason: much of the emitter asks about the original declaration, so a copy still gets everything the shared form needed. The only mechanism clearly displaced was per-width emission of packs (55 forms to 0).

So copying everything is feasible and inexpensive, but by itself it removes almost nothing. The follow-up below shows what a small further change does. That matches point 3 of the short version: a copy is the same tree printed again under a different setting, not a declaration of its own. This experiment does not show what happens if copies are real declarations; MIST-4564 below tried that.

Limits of the idea itself, each with a program on the branch:
- **Endless families.** A method the program never calls can still force copies without end (`Nest<int>` leads to `Nest<int[]>`, and so on). Copying has to follow what is actually used, member by member.
- **Type names show.** `Box<int>` printed as a .NET type name changes from ``Box`1[System.Int32]`` to `Box__Standard_Int32`. `AllFeaturesV2` has four such lines.
- **Run-time values** still need their own route.
- **C# callers** lose the open generic: they cannot name `Box<U>`, use `typeof(Box<>)`, or pick a closing the Mist build did not make.

Limits of today's copy machinery (eight programs, one of them fixed during the spike): a clone interface still named in its open form, a `void` result that turns a function into an action, two constructor factories landing on one name, receiver and method arguments planned independently, an explicit interface implementation that stays generic, a tuple type test that C# rejects once the elements are known, and pack patterns that need the width setting.

### Copies without witnesses (MIST-4561, done)

A follow-up on the same switch. It changes three decision routines so that a declaration whose copies all have known type arguments takes no witness for them. The change is 36 lines added and 3 removed, and no printing routine needed an edit. Results are on `spike/backend-copy-witnesses` in `spikes/backend/copy-witnesses/RESULTS.md`.

| Hidden parameters in `AllFeaturesV2` | Default | Constructor | Context key | Closing | Total |
|---|---|---|---|---|---|
| Today | 30 | 56 | 11 | 27 | 124 |
| Copy everything | 34 | 58 | 19 | 25 | 136 |
| Copy everything, copies take no witnesses | 3 | 3 | 0 | 25 | 31 |

- **All 31 that remain serve values known only at run time.** They sit in one sample file that exercises run-time dependent values.
- **Samples are unchanged:** the same 110 of 119 match when compiled one at a time; the combined build has 49 errors, down from 51.
- **One `unknown` view keeps witnesses on a whole family.** If any closing of a declaration is viewed through `unknown`, this experiment keeps witnesses on its concrete siblings too. Doing better needs the decision per closing: either the exact closing is passed through the signature, storage and call queries, or the copy becomes a declaration with its own parameter list.

So the two generics spikes together say: copying every generic whose arguments are known, plus a small change to who decides, removes three of the four witness channels for those arguments. What stays is the route for run-time values, `unknown` views, and the copy machinery's own defects (the 49 errors).

Two leads surfaced on the way, neither checked by me:
- With sharing (the spike with its switch off; not run on main itself), testing a two-element array against a type parameter closed with `int[3]` answers true. The copy answers false. The worker reproduced it on the spike's base.
- With the switch on, a storage default for a sibling viewed through `unknown` ends in the internal error MIST0424.

### Lowered method bodies with the old emitter as fallback (MIST-4560, done)

A prototype behind a switch: a lowered body form and a lowering in a new `Source/Mist/Lowering/` folder that knows nothing about C#, and a small C# printer for it. A body the new path cannot handle is emitted whole by the existing emitter. With the switch on, `AllFeaturesV2` prints its baseline exactly. Results and design notes are on `spike/backend-lowered-bodies` in `spikes/backend/lowered-bodies/NOTES.md`.

**The claim holds for what the prototype covers.**
- The lowering is 1,851 lines. The printer is about 440, of which about 350 write C#.
- The printer uses no hoisting, no thread-static channel and no knowledge of where an expression sits. Patterns cost it two lines and owned locals one call.
- The lowering needed nothing about C#. The one thing it could not get from the bound tree was the boolean type.
- C# forced the printer to adjust in eight places, each local to one node: definite assignment, reachability of a member's end, unique local names, constant folding that overflows, small-integer promotion, division by a constant zero, a statement for "cannot happen", and three spellings for the text of a value.

**It covers a third of bodies and a tenth of statements.**

| Step | Distinct bodies lowered, of 2,605 | Statements lowered, of 11,544 |
|---|---|---|
| Plain expressions, calls, control flow | 777 (29.8%) | 1,066 (9.2%) |
| Plus switches and patterns | 777 (29.8%) | 1,066 (9.2%) |
| Plus releases of owned locals | 857 (32.9%) | 1,205 (10.4%) |

**What keeps the rest out is types and backend decisions, not statement forms.**

| Blocker | Bodies | Statements in them |
|---|---|---|
| A constructed generic type | 789 | 6,140 |
| A member declared in a generic type | 601 | 1,354 |
| A call to a member of a generic type | 363 | 4,727 |
| A type parameter | 362 | 741 |
| Construction of something not a class or struct | 268 | 3,987 |
| An optional | 240 | 2,466 |
| A built-in operator over a non-primitive | 204 | 1,905 |
| A refined type | 198 | 1,924 |
| An array or span | 173 | 2,772 |

- Generics are the first four rows.
- Switch and pattern lowering added no body in this corpus, although it works on a test program. None of the 235 bodies with a pattern is blocked by patterns alone: the language mostly uses patterns to open optionals, unions, `unknown` and generics.
- The large bodies are almost untouched. 110 bodies of 20 statements or more hold 5,347 statements, and 3 of them were lowered.
- The gate asks about 45 backend routines only in order to refuse. Each marks a decision the existing backend makes while printing: a renamed call, a tracker argument, a factory, an async promotion, a hidden base receiver. The worker's words: "The printer is small because the gate is large", and moving those decisions to before printing "is the real size of the restructure, and this spike did none of it".

**One defect in the prototype that the baseline did not catch.** The existing emitter releases through `try`/`finally`, so a release also runs when a .NET call in between throws, as the drop spec requires. The prototype released on normal exits only, and still printed the baseline exactly. MIST-4566 found and closed it.

### Copy everything, through the whole sample suite (MIST-4563, done)

The copy-everything switch now compiles and runs all of `AllFeaturesV2`. Results are on `spike/backend-copy-complete` in `spikes/backend/copy-complete/RESULTS.md`.

- **Output:** identical to the baseline except the four lines that print a .NET type name. I built the branch myself on a separate machine and got the same: baseline with the switch off, those four lines with it on.
- **Cost to get there:** the six error groups took 109 lines added and 11 removed, and none needed new machinery. Four are patches to today's copy machinery, one follows from the idea itself, and one is part each: a copy can answer a width or tuple test when it is written.
- **Endless families:** a second switch that leaves unused methods out of copies makes the endless-family program print its answer. It is a trial, weaker than following real use.

**No file and no class stops running.** Line coverage of one compile, switch off against on:

| Group | Executable lines | Run today | Run with everything copied | Stop | Start |
|---|---|---|---|---|---|
| Hidden run-time values | 4,587 | 3,189 | 3,190 | 25 | 26 |
| Witnesses | 2,922 | 1,705 | 1,642 | 66 | 3 |
| Copies | 5,143 | 2,740 | 2,902 | 16 | 178 |
| Packs, stamps, pinning | 3,018 | 2,036 | 1,973 | 118 | 55 |
| Struct inheritance | 1,216 | 761 | 760 | 1 | 0 |
| **All five** | **16,886** | **10,431** | **10,467** | **226** | **262** |

So copying everything changes the generated code a great deal (hidden parameters 124 to 31) and the compiler's own running code hardly at all. The worker's reading, which I share: the machinery is still asked at every declaration and call site, and now mostly answers "nothing needed". Of what still runs, 1,540 lines run only because some closing is a run-time value, 647 serve struct inheritance and default methods, and 2,197 make and place the copies.

**What follows from that.** Source lines come out only when the questions stop being asked, which means the shared-generic path for known type arguments is removed, not just bypassed. Nobody has tried removing it. Run-time values are only part of why the code stays alive: without the two samples that use one, 608 of 9,295 lines stop (6.5%) instead of 226.

Two more numbers from the same measurement: the backend has 81,966 executable lines, and one compile of `AllFeaturesV2` runs 48,288 of them (59%). 66 files, 5,392 lines, run in neither mode.

One more defect found in passing, on main: a function type with a void result nested inside another type argument fails to compile.

### Copies as declarations of their own (MIST-4564, done)

A step after analysis that builds a closed copy of a generic declaration as an ordinary declaration in the program model, with its own name and with bodies in which the type parameters are replaced. The ordinary non-generic paths then emit it. Results are on `spike/backend-closed-declarations` in `spikes/backend/closed-declarations/NOTES.md`. All four switch combinations print the `AllFeaturesV2` baseline exactly.

**It works for a small subset, and the program model fights it.**

- **42 of 735 generic definitions** could be converted, giving 51 closed declarations. The step is 978 lines.
- **Lowered-body coverage rose from 32.9% to 34.6% of bodies.** None of the 13 converted bodies that were printed as copies before became eligible: they still need optionals or releases.
- For the converted declarations no copy setting is active and they take the ordinary declaration path. The emitter still asks the copy machinery its questions and gets ordinary answers, so those questions cannot be removed while other declarations use them.

Why 693 definitions were left alone. Most are things the prototype did not attempt. The seven largest reasons, covering 543 of them:

| Reason | Definitions | Closings |
|---|---|---|
| A value parameter such as a length (Standard's sized arrays among them) | 173 | 1,908 |
| Operators and other special methods | 165 | 7 |
| A method outside an ordinary non-generic type | 45 | 117 |
| Some uses closed, some open | 42 | 162 |
| A pack | 41 | 131 |
| Another kind of declaration (the derived `IClonable` applications among them) | 40 | 1,483 |
| A supplied type, inheritance or a conformance | 37 | 109 |

**What resists copying. This is the finding that matters.**

- **The program model has no way to build a changed copy of itself.** Names, result types, owners and most links between nodes can only be set at creation. The prototype had to copy objects field by field by reflection. A real version needs typed construction and rewriting for every node kind, and stable identities for declarations.
- **Analysis results are keyed by object identity, per model.** From reading the code, not measured: a new model identity starts fresh caches, so flow graphs, ownership results and the clone index are computed again, which can mean whole-program work.
- **Tables filled during binding are inputs to printing.** Redirecting one method changed the identity of its siblings; a trial that accepted a method beside pack methods lost pack handling.
- **A copy can be invalid where the generic was valid.** A switch on `T` with a string arm fails to compile once `T` is an integer. Something has to decide which arms survive.

So the middle step cannot be built by rewriting the bound model as it stands. Either the model is made rewritable first, or the copy is made while lowering: the lowering takes a body and the type arguments and produces a closed lowered body directly, so the bound model is never copied. The lowered form is new and was built to be constructed; the bound model was not. The second route was then tried in MIST-4566, below.

A reminder of scale from the same census: values such as lengths are not a corner. 173 of the 735 generic definitions have one.

### Making the copy while lowering (MIST-4566, done)

The route the closed-declarations result pointed to. On a branch that merges copy-everything with lowered bodies, the lowering is handed the type arguments of the copy being emitted and produces a closed lowered body. The bound model is never copied. Results are on `spike/backend-lowered-copies` in `spikes/backend/lowered-copies/NOTES.md`. With both switches on the program prints the same output as before the change.

| | Before | After |
|---|---|---|
| Distinct bodies lowered, of 2,602 | 857 (32.9%) | 1,092 (42.0%) |
| Emissions lowered, of 3,401 | 862 (25.3%) | 1,355 (39.8%) |
| Statements lowered, of 11,541 | 1,205 (10.4%) | 1,703 (14.8%) |

- **Cost:** 606 lines added and 203 removed in the lowering, 43 and 17 in the printer, 160 and 13 in the gate.
- **What the lowering had to be told about a copy:** its type arguments (held as values where the emitter enters a copy) and which closed types have a declaration of their own (from the backend's copy plan). At about ninety other places the emitter closes a type parameter only through ambient state, and those bodies are still refused.
- **Releases depend on the type arguments.** Stage 5's lifetime plan is computed once for the generic body and says "release at exit" for any local typed by a type parameter. That is an upper bound. The lowering keeps the release only when the closed type needs one.
- **A copy can decide a test the generic could not.** The lowering folds tests and branches the type arguments settle. The samples barely exercise it; a test program covers it.
- **The earlier prototype's release defect is closed here:** a statement that releases on every way out, added after missing output lines showed up. No lowered copy in the samples contains a release, so only the test program exercises it.

Among copy bodies, what still keeps them out is the same list as for ordinary bodies: optionals (143 bodies), operators over non-primitives (115), arrays and spans (51), owned values in other positions (40), refinements (39). Then things specific to copies: conversion between closed generics (31), construction through a type parameter (23), the unit type as an argument (20), `unknown` as an argument (16).

So generics with known arguments are no longer the leading blocker, for about 800 added lines and without touching the bound model. Declarations that stay shared are still refused. The next blockers are optionals, operators over non-primitives, refinements and arrays.

### The suspected wrong-output cases (MIST-4557, done)

**17 of the 23 leads make a valid program misbehave:** 13 print wrong output and 4 emit C# that does not compile. Five were correct and one is refused by Stage 5. The programs, expected and observed output, and the emitted C# lines are on `spike/backend-probes` in `spikes/backend/probes/RESULTS.md`. Nothing was fixed. None is filed in Carbonek.

I ran four of them myself on a separate build at `040dea3ea` (L02, L08, L13, L19) and got the same wrong output each time.

| Group | Leads | What goes wrong | Shared cause |
|---|---|---|---|
| Evaluation order | L01, L02, L03, L05, L06, and the earlier conversion case | An operand is evaluated after a later operand has already run | Three hoisting checks keep their own lists of what can run code. Each misses something: `default(T)` with an initializer, a getter run by a pattern, `ToString` run by interpolation, an abstract property, a list pattern |
| A write lands on a copy | L08, L11, L13 | A struct changed through a ref property, a getter in a constructor argument, or a getter through `?.` keeps its old value | Separate answers to "is this a storage location" and "does this write" |
| `await` where the method is not async | L14, L15, L17 | C# compile error | L14, L15: the pass that decides a method becomes async skips `else if` and `for` bodies; the printer does not. L17 is separate: a default restated on a struct awaits inside a lambda that is not async, and it has a second C# error besides |
| A release is lost | L16 | A linear value in a lifted call is never dropped | The lift writes no release for its temporary |
| A property read once per arm | L19 | A switch reads a tested property two or three times and picks the wrong arm | One of the nine switch shapes writes one C# `switch` per arm |
| A declared default replaced by zeros | L20, L21 | No diagnostic; the element is all zeros | Silent limits: 256 closings, 16 rounds, and nesting (wrong from 5 levels deep) |
| The derived struct's answer runs in the base's body | L22 | Prints `-1` where `101` is expected, for a ref struct | A kept default is dropped |
| Two closings, one copy name | L23 | C# compile error | Copy names turn every punctuation character into `_` |

This settles the question the critic raised. The duplicated answers are not only a maintenance cost; they are a source of real defects. Five of the 17, plus the earlier conversion case, are evaluation-order defects from three routines that each keep their own list. One shared answer to "can this run code" should close them; nobody has written it yet. Most of the other twelve are local mistakes with unrelated causes. No spike ran these 17 programs on the lowered path.

"Correct" means the one to three shapes tried were correct, not that the helpers agree everywhere.

## The shared answers round

You chose this after reading the map: write one answer per proven defect group on a branch, and rerun the 17 programs. It is the first test of option A.

**All 17 defects closed. The change is small. And 12 new regressions got through every check.** Those three results together are the finding.

### What was done

- Eight Carbonek tasks, one per defect group, each on its own branch from main `4cccd11ff`, plus two follow-ups. Five ran as deep reasoning and three as ordinary coding, with no provider, model or host set. The brief for each required one answer that the duplicated routines call, not a new special case.
- I read every changed line of every delivery. I sent one back: the first switch change had replaced correct native C# switches with longer code.
- I merged the eight branches into `spike/backend-shared-answers` and resolved two textual conflicts by hand.
- I built the base and the merge on Kyrios and ran every example program on both, then the whole test suite on the merge.
- Four reviewers then read the changes for regressions without building anything, and I ran each program they wrote on both builds.

The full record is `spikes/backend/answers/RERUN.md` on that branch, with one report per group beside it.

### The eight answers

| Group | Programs | The answer | Source lines | Task |
|---|---|---|---|---|
| Evaluation order | L00, L01, L02, L03, L05, L06 | One table in Stage 5, `Evaluations`, with a row for every kind of node. Nine routines ask it; two private lists are deleted. | +216 −54 | MIST-4567 |
| A write lands on a copy | L08, L11, L13 | Two Stage 5 answers: which storage a member returns, and which member a piece of syntax runs. **Partial.** | +201 −119 | MIST-4568 |
| `await` in a method that is not async | L14, L15 | One walk over nested statements in `BodyWalker`. Five routines ask it. | +78 −100 | MIST-4569 |
| The lifted call | L16, L17 | The lifted expression is emitted as an ordinary lambda. The lift-only routines are deleted. | +107 −151 | MIST-4570 |
| A property read once per arm | L19 | One read planner for the switch shapes. Native switches keep their C# patterns. | +174 −156 | MIST-4571, MIST-4576 |
| A declared default replaced by zeros | L20, L21 | A default is registered where its type is written, so no list of closings decides it. | +377 −162 | MIST-4572 |
| The derived ref struct's member runs in the base's body | L22 | Stage 5 answers which member an inherited body calls. The existing ref-struct rule then refuses the program. | +94 −51 | MIST-4573, MIST-4575 |
| Two closings, one copy name | L23 | One naming routine that numbers a name only when two closings read alike. | +139 −45 | MIST-4574 |

Merged, against the base: source is 1,386 lines added and 838 removed in 72 files, and tests are 1,620 added and 395 removed. The backend went from 126,502 lines to 126,546.

### The rerun

I ran this myself on Kyrios. On the merge:

- **16 of the 17 leads print the expected output** in every one of their programs.
- **L22 is refused at compile time** with `MIST0250`. That is what the ref-struct requirements give it, and it is yours to confirm (see the decisions).
- **The 16 programs that were correct or refused before print the same.**
- **The build has zero warnings, format is clean, and 39,434 tests pass.**
- **`AllFeaturesV2` prints its baseline.** Ignoring temporary numbers, 11 emitted lines are gone and 2 are new, out of 78,582.
- **Compile time did not move:** 12.42 s on the base and 12.33 s on the merge, warm.

### The regressions

Four reviewers read the eight changes against the base and wrote a program for each regression they expected. I ran all of them on both builds.

| | Count | Programs |
|---|---|---|
| Behaviour changed | 12 | R01, R02, R03, R06, R07, R09, R10, R11, R13, R14, R15, R16 |
| Emitted C# longer, output unchanged | 4 | R04, R08, R12, R17 |
| Not settled | 2 | one invalid program, one claim with no program |

The 12 are the same kinds of defect as the original 17:

- **Read in the wrong order (R01, R02, R03, R11).** For example, an auto property or a list count passed beside a value that gets an inserted `Clone()` is now read after the `Clone` runs.
- **A declared default becomes zero (R13, R14, R15).** A constructor's chain argument and a `default { }` block get no registration.
- **Emitted C# does not compile (R10).** A `?.` read of a struct getter that returns a union.
- **A program that compiled is refused (R06, R09, R16).**
- **A getter runs twice (R07).**

By branch: declared defaults 4, evaluation order 3, storage and writes 2, and one each for the lift, the switch and the nested walk. The reviewers found none in the L22 rule change, and their one claim against copy names has no program.

The programs and their outputs are in `spikes/backend/answers/review/` on the branch. The causes given there are the reviewers' reading. Each output matched its prediction, and I did not trace the causes myself.

### What this shows

1. **Shared answers do close the known defects, and cheaply.** 17 of 17, for a net 548 source lines. Two of the eight, the nested walk and the lifted call, removed more source than they added.
2. **The check you have cannot protect this work.** 39,434 tests, the baseline and all 17 programs passed with 12 regressions in place. Four reviewers reading in parallel found them in under ten minutes. This is the second time: the first lowered-body prototype also matched the baseline while skipping releases.
3. **A private list was often answering more than one question.** The evaluation-order lists said "runs code" and also, without saying so, "reads something later code can change". The new table answers the first only, and R01, R02 and R03 are the difference. A shared answer is only safe once every question the old list answered has been named.
4. **The missing "run this first" showed up directly.** Declared defaults now need one registration line ahead of each body that writes a type. Bodies have several emitters, and the ones that were missed give zeros. This is the map's diagnosis reproduced in a small change.
5. **One group has no single answer today.** For storage and writes the worker counted 72 backend routines that ask "is this storage" and 112 that ask "does this member write its receiver". 51 and 81 were left. Four separate judgements of the second question disagree about a member with no body.
6. **Changes written in today's style add to what the map counted.** Thread-static fields in the backend went from 305 to 309. One of the new ones hands out names in the order they are asked for.
7. **Uniformity costs readable output.** Making every switch shape use the one planner turned 131 bytes of C# into 518. That was reverted for native switches, and R08, R12 and R17 are the same effect elsewhere.

### What it does not show

- Whether the 12 regressions are cheap to fix. Nobody has tried.
- Whether more regressions exist. The reviewers read once and listed what they did not get to.
- Anything about option B or C.

## The survey of language questions answered in the backend

A fifth layer of evidence, 2026-12-26. Seven readers each took one theme across the old `Emitter` and `Lowering` folders (releases, evaluation order, waits, construction, which body a call runs, patterns, refusals) and listed code that settles what a running program does, as opposed to how it is spelled in C#. A checker grouped the 131 reports into 42 questions and opened the cited code and Stage 5 for each. Nothing was built or run. Line counts are rough, overlap between questions, and include C# mechanism. Some "no answer in analysis" verdicts rest on a search by name.

**34 confirmed, 7 refuted, 1 not checked.** The confirmed ones cover about 18,827 lines of the old backend, the refuted about 10,950.

### Confirmed: the backend answers a question about the program

| Question | Lines | Does analysis answer it | What a program would do differently | What the checker read |
|---|---:|---|---|---|
| **Was this value ever constructed.** Does this storage hold a value that was really constructed, so that ending or overwriting it must run its Drop, or only an empty fill that owes nothing? | 2,800 | In part | Overwriting or leaving a never-constructed relevant struct would print its Drop, or a really constructed one would be skipped. | drop-semantics construction rule 9 states it. ProgramAnalysis/Flow/ReplacementLifetimes.cs TracksConstruction answers per type, and LocalLifetimes.Construction.cs answers only for unexposed locals at assignments; its own comment says the location's runtime state is authoritative otherwise. Which fields, parameters, returns and calls carry the state is decided in ConstructionLowering.cs (Tracks, TracksInstance,… |
| **Switch reads once.** Within one switch, is a property, count or indexer that several arms test read once and remembered, in what order, and does the remembered value survive a guard that changes or awaits something? | 2,400 | No | A getter that prints, tested by two arms, would print twice, or a guard that changes the property would make a later arm match differently. | specs/switch-expressions/requirements.md 8.6 states the rule (each resolved path read once, on first demand). Only the emitter carries it out, through several separate planners: BodyEmitter.SharedReads.cs:14 (keyed by string path), SwitchObservations.cs (keyed by observation), ObservedArms.cs RepeatsRead (another string path), OrderedReads.cs WaitsForTest, and the DeferredSwitchTail and DeferredPatternReads files.… |
| **Which member body answers inside a default.** When a type gets a member from an abstract's default, which body does the call run: the default, the type's own member, a with mapping, or a derived type's answer? | 1,600 | In part | A default that calls this.Name() on a type that maps or redeclares Name would print a different name. | QualifiedAnswers.cs and ConformanceAnswers.cs in analysis answer per receiver and closing, and the backend reads them. The table of restated copies (DefaultMemberDuplication.cs Select), the 'restating' scope that redirects this.X (QualifiedCall.cs:30 onward) and AbstractDispatch.cs:436 Mapped are backend-only. KeptDefaults.cs Refused says outright that the absorbed body runs the struct's own answer where C# cannot… |
| **Starting value of storage with no initializer.** What value does a field, static, array element or default(T) hold when the program wrote none? | 1,100 | In part | A static or array element of a struct with `int Port = 80`, or of an enum whose default variant is not number 0, would print zero or null instead of the declared default. | Defaultability, DeclaredStart and Stampability in the model, and Rules/StorageDefaults.cs in analysis, say whether a default exists. What the value is, and whether zero memory already equals it, is decided in DeclaredZero.cs, StaticDefaults.cs Needs/StartsAtZero, StructStamp.cs and DefaultSynthesis.cs. Constructor fill is asked twice: StorageDefaults.HasConstructorDefault always applies ZeroAdmitted, while… |
| **Pattern tests the original or a copy.** When a pattern runs a struct's getter, does it run on the value itself or on a copy, and when does a pattern binding take its snapshot? | 1,000 | In part | A struct whose getter increments a counter would show 1 or 0 after `value is { P: > 0 }`. | BodyEmitter.LocatedPatterns.cs LocateTestedSource, CopiesScrutinee and TestsLocalItself choose by whether the scrutinee is a by-value local, a guard exists or C# would copy; the comments give C#'s behaviour as the rule. PatternReceivers.cs SwitchPatternReceiver chooses the binding snapshot. StructWrites.cs is a separate whole-body 'does this change the struct' walk beside ReadonlyInference, and its header says why.… |
| **Constructor failure releases.** If a chain argument, field initializer or object-initializer entry fails, which parameters and partly built objects are released? | 1,000 | In part | `C(owned Res r) : base(r2)` with a throwing field initializer would print r's Drop or lose it. | ProgramAnalysis/Flow/ChainLifetimes.cs gives what the chain clause holds before each argument and at the body, and InitializerExits says which entries can leave. The gap where the clause has finished but initializers or a chained body throw is handled only by ChainGuards.cs (Enter, OwnsAheadOfInitializers) and ChainOperands.OwedAtEntry. BodyEmitter.InitializerPaths.cs EmitConstruction places the partly built… |
| **When an async release completes.** When the compiler inserts a release that returns a task, is it finished before the next statement runs, later, or at scope end, and how are the parts of a composite value finished? | 800 | In part | The output of an async Drop would appear before instead of after the statements that follow it. | LifetimePlan says where a value ends, not when its asynchronous Drop is complete. BodyEmitter.OwedReleases.cs states that a release made while a ref local or stack-only value is still to be read is postponed to a later statement, a C# limit that changes program output order. DropInsertion.AsyncDrops.cs AwaitsDrop and AwaitedDrop choose per type shape. For a discarded `x?.WorkAsync()` in sync code,… |
| **Place operands read late.** When an operand names a place and a later operand changes that place, does the operation see the old value or the new one? | 700 | In part | `Show(this.box, Replace())` where Replace assigns this.box would print the old box instead of the new one. | UnitHoisting.PlaceOperands.cs PlaceDeferral, MayStore, Reaches and ReadsCompoundFirst decide it from expression shapes. Separate 'can later code change this' walks sit in PlaceReads.cs MayChange (whole program) and UnitHoisting.EmptySpreads.cs ChangesLater, which BodyEmitter.TupleScrutinees.cs uses. The ownership checker judges uses at the time the operation runs (Ownership/Stands.cs, Takes.cs, citing Requirement… |
| **What ending a value runs.** Does a value of this type owe anything when it ends, and exactly what runs: Drop, Dispose, task completion, each element, each union member, or the value a Drop returned? | 650 | Yes, a second copy | Leaving a scope that holds a Result, union, array or list of droppable values would print a different set of Drop lines. | The header of PurityJudge.Exits.cs says it must match the backend's DropInsertion and mirrors it. The copies differ in text: DropInsertion.DropsAtScopeExit opens Result payloads and excludes unwrapped type parameters, while PurityJudge.DropsAtScopeExit uses CanCarryLinear or Relevant and does neither. The return chain is walked in DropInsertion.Returns.cs and again in PurityJudge.Drops. Elements of a CLR-stored… |
| **Aliasing or copying a borrowed struct.** Does a borrowed or frozen struct local, binding or parameter share the lender's storage or hold its own copy, and is that copy made with Clone()? | 630 | In part | Changing the lender while the borrow is live, or across an await, would or would not show through the borrow, and a printing Clone() would run or not. | LocalTiers gives the tier and Located flag, and LendingConvention gives type-level rules. StructLeases.Of maps them to Location, Clone or FrozenCopy, and WithoutResumableLocation turns a location into a Clone when an await follows. LentCopies.Fresh decides by expression shape which sources skip the clone. AsyncLentLocations.PassesLocation makes async operators, casts and generic borrows take a private copy where… |
| **Suspension: does this wait.** Can evaluating this expression, or calling this member, suspend? | 560 | Yes, a second copy | A call would be accepted by one judgement and treated as suspending by the other, changing which programs compile and when other work interleaves. | At least three separate answers exist. The backend has AsyncCallGraph.cs (whole-program promotion) plus BodyEmitter.Leases.cs ContainsAwait. Analysis has ReferenceReceivers.cs Suspends/Awaits, which reads TaskDropRegistry and re-walks bodies, and Refinements/ObjectMembers.cs:154 Suspends. ReferenceReceivers has no case for an ending value whose Drop waits, while ContainsAwait has AwaitsEndingValue and… |
| **Which holder still owes the release.** At the end of a body or a Drop, which locals, parameters and fields still hold their value, and which have handed it on? | 550 | Yes, a second copy | A relevant value returned or passed on along only one path would have its Drop run on the other path, or be skipped. | LifetimePlan answers for owners it covers. For the rest DropInsertion.cs:376-400, 533-560 and 628 onward use a syntactic 'moved anywhere in the body' walk (Moves, MovesThroughArguments, IsExplicitDrop), and PurityJudge.Exits.cs holds a second copy of the same three methods. They already read different data: the backend uses invocation.Method?.ParametersList, analysis uses invocation.Parameters. The backend comment… |
| **Operand order around an await.** When a later argument awaits, are the earlier operands and locations evaluated before the wait or looked up after it? | 500 | No | `items.Pick().Use(await F())` would run Pick before F, and might act on a different element. | UnitHoisting.cs SuspensionIndex and Spills decide it. The code says an arbitrary ref return cannot be carried through suspension and is acquired at dispatch, so that receiver runs after the awaited argument instead of where it was written. ownership-v3 criterion near line 841 requires storage identity to survive suspension and evaluation order to be preserved. I found no analysis answer; the flow graph orders… |
| **Static members of an inherited struct.** Does a derived struct share its base's statics and static constructor or have its own, and which copy does a static access reach? | 500 | In part | A counter written through Derived and read through Base would print a different number. | TypeEmitter.cs:137 and StaticHolders.InitializerOrder treat ancestors' statics and static constructors as belonging to the flattened struct, and BodyEmitter.StaticCopyDispatch.cs picks a copy by comparing slot values at run time. TypeInitializer.IsPrecise looks only at the type's own static constructor. The only mention of 'static' semantics that my grep of specs/struct-inheritance/requirements.md found concerns… |
| **Default that writes a struct.** When an abstract's default body changes its receiver, does the change reach the caller's struct? | 450 | No | A default that does `this.Count = this.Count + 1` on a struct would leave Count at 0 or 1, and adding a lambda to that default could flip it. | SelfRunDefaults.cs and ReceiverDefaults.cs state the choice: C# runs the interface body on a boxed copy, which loses the writes, so the body is moved onto the struct unless it hands out or captures `this`, is async, uses a rival name or calls such a default. The outcome therefore depends on unrelated body shape. Analysis supplies only ThisReach; RefStructDefaults covers ref structs only. |
| **Field initializer and constructor order.** In what order do field initializers, property initializers, base constructor and constructor body run? | 400 | No | Printing initializers and a printing base constructor would produce their lines in another order. | DefaultWitnesses.Deferred moves initializers of witnessed or value-routed types into the constructor body, which is after the base constructor, while ordinary types keep them in place, so generic and non-generic forms of the same class can differ. StructFieldInitializers.Emit sorts all fields ahead of all properties. DefaultSynthesis.FlattenedAssignments with StructInitEmitter runs all ancestors' initializers… |
| **Shifted tuple elements.** When a pack moves another element into a tuple position, which uses of that position are allowed? | 370 | In part | A program reading such an element into a var or an overloaded call would be accepted by one backend and refused by the other. | ShiftedPackElements.cs reports PackElementOfUnknownType, a program-model diagnostic, while emitting, per closing. Takes allows a declared local or a method with a single candidate and refuses others, and Moved compares emitted C# type names. PackTypePositions.cs raises only the related UnprovenPackIndex. This is type checking placed in the backend, partly phrased in terms of what C# overload resolution would pick. |
| **End of a lent temporary.** When does a temporary made only to be lent or used as a receiver end: at the end of the statement, the condition, the loop round, or before an await? | 350 | In part | The Drop line of a ref struct temporary would print after the awaited work instead of before it. | Flow/LentValues.cs says which values are held and states the general rule. BodyEmitter.RegionsApart.cs ends stack-only temporaries early because C# cannot keep them across a suspension, and LifetimeLowering.Lend adds branch-entry and renewal rules. So the same source ends its temporary at a different point depending on whether the type is a ref struct and something awaits. |
| **Entering a union.** Which member of a union does a value become when more than one could hold it? | 290 | In part | A later switch on the union would take a different arm for the same value. | UnionEntry.Refinements orders the runtime predicate tests by the constituent C# would place the value in, then a numeric Distance. Its comment cites type-unions Requirement 10.5 for 'the first whose predicate it satisfies', but the current 10.5 in requirements.md speaks only of conversion operators and factories. UnionEntry.Entered and NearestBase choose for subtypes, beside a parallel selection in… |
| **Release by a with block.** When a with block ends, is its value released, by whom, and through Drop or Dispose? | 280 | In part | A class deriving from a .NET disposable installed by `with` would print its Dispose line or never. | LifetimePlan.ReleaseAt and LocalTiers.IsView decide the named-holder and view cases, and EmitWithScope reads them. For everything else BodyEmitter.Contexts.cs DisposableContract and DropInsertion.Installed.cs InheritsClrDisposal decide which types are released and through which contract, including a walk of constraints and accessibility. The survey's grep found no analysis counterpart, and I saw none. |
| **Comparing an enum variant.** How is an enum variant compared with a class, struct, union or unknown value: a declared operator, value equality, or no match? | 280 | In part | An enum of class values compared with an equal but separate instance would print false instead of true. | BodyEmitter.OperatorChains.cs ValueTest re-selects candidate operators and otherwise falls back to a converted value, payload or object.Equals test. Its comment names enum-readonly-restriction 5.8 and says C# would find no operator or a reference comparison. No analysis counterpart found. I read the operator half; the pattern half (BooleanPatternConditions.cs:96-107) I took from the survey. |
| **Order of releases and stores.** When several things end together, or an assignment ends an old value, in what order do they run, and do the rest still run if one fails? | 270 | No | Two droppable locals or fields would print their Drop lines in the other order, or a failing Drop would skip the rest. | BodyEmitter.Held and EmitWrapped, plus DropEmitter.EmitReleases, turn list order into nested try/finally. ExchangeLowering's Assign helper ends the old value and then stores in a finally. drop-semantics 4.5, 5.2 and 13.1 and ownership-v3 state scope and field order, so the backend follows a written rule, but LifetimePlan holds unordered per-owner answers and hands over no sequence. |
| **Tasks displaced from a holder.** When a task local is reassigned or lent out, is the earlier task still waited for at scope end? | 250 | In part | A task replaced through a ref argument would be waited for, or its fault seen, or not. | Flow/ReplacedTasks.cs Owed and OwesLast decide which displaced tasks are owed. BodyEmitter.ReplacedTasks.cs adds what is left: tracking around lending calls, whether to block or await, and completing all of them together with WhenAll. |
| **Order of static initializers.** In what order do a type's statics start, when one's implied default reads another? | 220 | No | A static whose default reads another static would print that value or zero. | StaticDefaultOrder.cs moves implied defaults ahead of written initializers except where the default's construction transitively reads one of the type's own statics. Two readers reported it independently. Grep for StaticDefault and InitializerOrder in ProgramAnalysis and ProgramModel returns nothing, and my spec grep found no stated rule. |
| **When an inserted clone runs.** Does a clone the compiler inserts for an argument copy the value before or after the later arguments run? | 190 | Yes, a second copy | `Take(box, Mutate(box))` where the first parameter clones would receive the value from before the mutation instead of after. | UnitHoisting.ArgumentClones.cs ArgumentCloneBoundary and HasOperandEffect delay the clone past later arguments, judging by expression shape. Analysis models the same rule: Stands.First, filled at Ownership/UsesTable.Calls.cs:281 and consumed in Takes.cs, says an inserted Clone() runs when its taker does. It is not exported to the backend, which works it out again. |
| **Blocking or yielding wait.** At which points does a wait hold the thread instead of letting other work run? | 150 | Yes, a second copy | Output of another running task could no longer interleave during the wait. | ProgramAnalysis/BlockingWaits.cs answers for lambdas and synchronous abstract members, and BodyEmitter.Lambdas.cs restates the lambda rule with the same TaskResult.Of test. The access-forced case in UnsafeReach.Suspension.cs I did not open. Caveat: TaskDropRegistry.cs allows another backend to block instead, so this is a duplicated fact more than a fixed language rule. |
| **Virtual Drop.** When a value is released through a slot typed as its base class, does the subclass's Drop run? | 140 | No | A subclass held as its base would leave its own fields unreleased, so their Drop lines would be missing. | DropInsertion.Synthesized.cs DropModifier and Extended state the rule (every droppable field of the runtime type, although other class members dispatch on the declared type) and build it from CloneDemand.SubclassesOf. PurityJudge.Drops walks only the declared type and its bases. The attached refusal MIST0572 is refuted as a language rule: its text says the limit is this backend's. |
| **Constant pattern in a generic body.** Does `x is 1` in a generic body match a long 1 when T is long? | 100 | No | `F<long>(1L)` would return true instead of false. | ClosedPatterns.cs IsOfAnotherType states that the generic body matches a constant only against a value of its own type, whereas C# would convert it in the specialized copy, so it is asked of the boxed value. Any backend that specializes generics must apply the same rule. No counterpart in ProgramAnalysis or ProgramModel by the survey's grep. |
| **Console text of convertible values.** When Console.Write is given a value with implicit numeric conversions, does a user conversion run before it is printed? | 80 | No | Printing a struct with an implicit int conversion and a ToString would show the ToString text instead of the number. | InvariantCulture.cs ImplicitNumeric imitates C#'s overload choice among Console's numeric overloads and applies the chosen conversion operator. The binder records none, and grep finds no Console handling in ProgramAnalysis, so analysis does not see that user code runs. |
| **Refusals of odd declarations.** Is `readonly ref` on a struct method, or [Flags] on a Mist declaration, legal Mist? | 60 | No | Another backend would accept both programs. | MIST0009 (MethodEmitter.cs ReportReadonlyRefReturn) looks only at modifiers and says Mist refuses the ambiguity. MIST0702 (AttributeEmitter.cs RefuseFlags) says the attribute applies to .NET enums only. Neither mentions a backend limit, unlike most of the other backend refusals, and neither descriptor is used outside the backend. They are language rules filed in the wrong stage. |
| **Equality of anonymous and packed values.** What does == compare for anonymous values and for the parts of a packed value? | 55 | Yes, a second copy | `new {A = 1} == new {A = 1}` would print false. | AnonymousEquality.Applies calls it a deliberate divergence from C#; ElementComparisons.OfAnonymous in analysis repeats nearly the same condition to find which Equals methods run. PackedEquality.Expression runs OperatorSelection.Select again with the same inputs as PackedComparisons.Parts, and turns ambiguity into a runtime exception. |
| **Switch with no matching arm.** What happens at run time when no arm of an accepted switch matches? | 50 | In part | A .NET enum holding an undeclared number would fail differently, or skip the fallback arm. | BodyEmitter.cs near line 2538 throws SwitchExpressionException, and FallbackGuard.cs keeps a covered `_` arm reachable so it still catches out-of-range values. ExhaustivenessAnalyzer proves coverage; I did not find a stated runtime outcome in the parts I read. |
| **Ref struct pattern across an await.** May a stack-only pattern binding stay live across a wait? | 42 | Yes, a second copy | A program with a binding live over an implicitly awaited call would be accepted rather than refused. | PatternSuspensionAnalyzer.cs and BodyEmitter.PatternSuspensions.cs report the same RefStructPatternAcrossAwait diagnostic from the same solver, but the backend passes extra waits (LoweredAwait, DeferredAwaits), so emission can refuse what analysis accepted. Reported by four readers; it is one 42-line file. The root cause is the 'does this wait' family. |
| **Number to .NET enum cast.** Does casting a number to a .NET enum give a value when no member has that number? | 10 | In part | Casting 3 to a flags enum with members 1 and 2 would give a value instead of null. | CastLowering.ClrEnumLookup keeps the value only where Enum.IsDefined holds, and otherwise gives null. The optional result type comes from the model, but the membership test, which rejects combined flag values, is only here. |

### Refuted: a C# or .NET limit, which is the backend's own job

| Reported as | Lines | Why it is not a language question |
|---|---:|---|
| **Carrying a loan across an await.** How does a borrowed struct, receiver, ref local or optional keep its storage while a method is suspended? | 3,100 | The language answer is already fixed: ownership-v3 (the criterion at line 841) requires storage identity to survive suspension and allows a backend refusal with a rewrite. StrongBox cells, MistAsyncLoan, replayed ref locals and moved optionals exist because C# cannot hold a reference across an await; a backend that can would need none of it. Two spots may leak into output and deserve a test: Restoring in… |
| **Refusals about .NET and C# generics limits.** Can this generic, dependent, inherited, foreign or oversized type be written in C#? | 3,000 | Not language decisions. The descriptors in BackendDiagnostics.cs for MIST0015, 0016, 0019, 0023, 0026, 0027, 0492, 0721 and 0729 say the limit is the backend's, and 0021, 0028, 0499, 0500, 0502, 0628, 0678 and 0733 explain it by a C# or .NET restriction (delegate arity, erased slots, 65,535-byte elements). MIST0018, 0020 and 0025 give the reason as how this backend copies or erases types. SlotSensitivity.cs is… |
| **Refusals about holding references or stack values across an await.** Can C# keep this location, receiver or stack-only value while the method is suspended, or await in this position? | 1,900 | MIST0581, 0626, 0627 and 0697 each end with 'The limit is this backend's, not the language's', and none is raised outside the backend. They decide acceptance only because of C# state machines. The survey is right that analysis has no answer, but it owes none. The same refusals were reported by four different readers. |
| **What a runtime type test must recheck.** Which extra checks does `x is T` need because the C# object does not carry the full Mist type? | 1,700 | The meaning is already stated: type-unions 8.5 asks the held object, unknown-type 4.2 covers void, and the pattern model carries TestsAbsence and Constituent. HeldUnions.cs, BodyEmitter.ClosingPatterns.cs, ErasedShape.cs and UnknownUnions.cs recover information C# erased: union carriers, lengths, dependent slots, null standing for void. A backend with full runtime types would just perform the test. The per-program… |
| **Culture-independent text.** Does the text, ordering or case mapping of a value depend on the machine's culture? | 520 | purity Requirement 13.2 settles the answer (never) and assigns the work to the C# backend by name. InvariantCulture.cs then chooses which C# overload or helper avoids the current culture at each call, which is spelling. The Console conversion choice in the same file is a separate, confirmed family. |
| **Arms dead in one specialization.** Which switch arms must be left out of one specialized copy? | 400 | ClosedPatterns.cs header: an arm covered only in this copy is right in the generic body and refused by C# in the copy alone. Dropping an arm that can never be reached changes C# acceptance, not output. It does repeat the MatchedValues.Covered containment question on closed types, so a bug there could change output. |
| **Refusals of pattern and unit-call shapes.** Does the emitter have a C# form for this pattern or for this unit call in this position? | 330 | MIST0010, 0011, 0012, 0013, 0014 and 0024 all say the limit is the backend's, not the language's, and several say 'yet' or name an emission shape the backend has not built. They are unfinished emission, not language rules. Checked by descriptor text and by grep showing no use outside the backend. |

### Not checked

- **Value captured by a type argument** (900 lines): Placeholder split: this entry covers the order question reported for CaptureSequence.cs and CaptureLocals.cs, plus the unknown-view field write reported at BodyEmitter.UnknownRelays.cs:170. The CaptureLocals header states the rule (exactly once, where the type is written) and cites the runtime-dependent-values design, and the emitter does plan it. I read only the headers and the Leading method, and I did not search…

### What each reader covered

- **releases** (21 reports): Read fully: all six Lowering/DropInsertion*.cs (AsyncDrops partly from a truncated preview), LentCopies, StructLeases, ExchangeLowering, TaskReleases, CloneDemand, LendingConvention, PurityJudge.Exits.cs. Read in large parts: LifetimeLowering (about lines 80-520), BodyEmitter.Contexts, DropEmitter, UnionDropEmitter, UnitHoisting.ArgumentClones, RegionsApart, DerivedCloneEmitter, AsyncCallGraph (part), LifetimePlan.cs (first 200 lines). Skimmed only: BodyEmitter.cs, Leases, PatternLeases, PatternOwners, ReplacedTasks, Sequencing, Exchange, OwedReleases, CloneCopyEmitter, LentValues,…
- **order** (16 reports): Read mostly fully: UnitHoisting.ArgumentClones, EmptySpreads, PlaceOperands, ReturnedLocations, Initializers, HeldReceivers; PlaceReads; Flow/HeldOperands. Read in large parts: UnitHoisting.cs (first ~460 lines and Lower/Refusal; the Spills/Spill* methods around 460-640 and 720-988 not read), Operands.cs, CaptureLocals, CaptureSequence (first half), Sequencing (185-330, 500-535), RefLocals, ConditionalLowering (head only), SharedReads (head and plan), StructWrites (part), StaticDefaultOrder (top). Skimmed by grep or short excerpts: BoundCalls, ConditionalCalls, LentLocations,…
- **waits** (19 reports): Read fully: AsyncPromotion, AsyncCallGraph, AsyncReceiverLoans, AsyncLoanRuntime, DropInsertion.AsyncDrops, TaskReleases, BodyEmitter.AsyncLoans, OwedReleases, ReplacedTasks, RefSuspension, AsyncStructReceiver, AsyncMemberUses, StackSuspensions, BlockingWaits, AsyncResults, TaskResult. Partly read: AsyncLentLocations (about three quarters), SuspendedOptionals, AsyncAccessorEmitter, UnitHoisting (+Operands), Leases, LentLocations, AsyncReceiverWrites, DropHierarchies, BodyEmitter.cs excerpts, AsyncConstructorEmitter. Seen only through grep or not opened: AsyncReceiverSignatures,…
- **construction** (18 reports): Read mostly or fully: ConstructorEmitter, StructFieldInitializers, DefaultSynthesis, DefaultEmitter, FieldEmitter, StructInitEmitter, ChainGuards (main file), ChainOperands, StaticDefaults, StaticDefaultOrder, ZeroedFactories, StructStamp, DeclaredZero, ConstructorInitializers, InitializerPaths; on the analysis side ReplacementLifetimes, LocalLifetimes.Construction, ChainLifetimes, TypeInitializer, DefaultSlots, ImplicitChains. Skimmed: ConstructionLowering.cs and .Storage.cs, BodyEmitter.Initializers, DefaultWitnesses, StaticHolders(+Emitter), DropInsertion, AsyncConstructorEmitter,…
- **dispatch** (17 reports): Read in full or nearly: OverloadPinning, ExtensionCalls, RestatedCalls, SelfRunDefaults, ReceiverDefaults, OvertakenDefaults, DispatchedMethods (first 120 lines), AnonymousEquality, PackedEquality, ErasedAnswers, OperatorChains (both files), CastLowering, UnionEntry (from line 80). Read in part: QualifiedCall, DefaultMemberDuplication (to about line 460 with gaps), AbstractDispatch.cs and StructRoutes, HiddenSlot, HiddenBaseCall, InvariantCulture, UnionSpecialization (header, Dispatch, one diagnostic site), SlotSensitivity.Reporter, SpecializationGrowth, StaticCopyDispatch, KeptDefaults,…
- **patterns** (16 reports): Read fully: SwitchObservations, ObservedSwitchArms, SwitchArms, DeferredPatternReads, FallbackGuard, SwitchCarrierObservations, SwitchListObservations, SwitchObservationFlow, SharedReads, SwitchLocations, PackTuplePatterns, ClosedArmTests, ClosedPatterns, TupleDeconstruction, ErasedShape, switch-expressions Requirements 6-15. Read in part: BodyEmitter.cs (is-pattern, type test, switch, list, property, comparison), PatternOwners, LocatedPatterns, ObservedArms, OrderedReads, DeferredSwitchTail, SwitchGuardMethod, PatternReceivers, UnionPatterns, UnknownClosingPatterns,…
- **diagnostics** (24 reports): Grepped all of Emitter and Lowering for diagnostic reports, EmissionDiagnostics, BackendDiagnostics and throws. Read fully: EmissionDiagnostics.cs, AsyncMemberUses.cs, AccessorLocalReceiverLimits.cs, PatternSuspensionAnalyzer.cs. Read in substantial part: StackSuspensions.cs, AsyncLentLocations.cs, AsyncAccessorEmitter.cs, ShiftedPackElements.cs and MissingPackElements.cs. Only the report site and nearby lines: the other refusal sites, including SlotReach, SlotSensitivity, SpecializationGrowth, StorageLimits, DelegateCeiling and UnsafeReach. Not opened: most of the roughly 600 files. Stage 5…

## Where the test cases are, and what analysis shares with the backend

A sixth layer of evidence, 2026-12-27, measured at `4cccd11ff` on the 37,950 cases of `Mist.Tests` that could be matched to a file.

| Area | Cases | Share |
|---|---:|---:|
| Analysis (Stage 5) | 17,099 | 45% |
| Old emitter | 10,844 | 29% |
| Program model | 7,026 | 18% |
| Parser | 1,389 | 4% |
| Whole-pipeline driver | 869 | 2% |
| Other | 721 | 2% |

By tier: Tier 2 holds 19,928 cases (52.5%), Tier 1 12,442, unmarked 4,369, Tier 3 971. In analysis alone: 8,394 at Tier 2 and 6,709 at Tier 1. Of the cases outside the emitter, 61.5% build their input by hand with `HandBuiltModel`.

| | 2026-12-12 | 2026-12-26 |
|---|---:|---:|
| Analysis source lines | 42,392 | 81,433 |
| Program model source lines | 36,112 | 53,658 |
| Backend source lines | 34,398 | 126,502 |
| Test attributes, `ProgramAnalysis` folder | 11,446 | 19,430 |
| Test attributes, `Backend` folder | 3,951 | 13,779 |
| Test attributes, all of `Mist.Tests` | 21,575 | 43,534 |

The analysis growth came from 1,574 commits naming 637 tasks. The model has 81 kinds of expression, statement and pattern; 99 analysis files name ten or more of them; `MemberAccessExpression` is named in 146 analysis files and `InvocationExpression` in 142. Counting a file once per kind it names gives 2,753 pairs in analysis against 2,124 in the old backend.

### The survey of analysis

Five readers each took a slice of `Source/Mist/ProgramAnalysis` and its largest test files; a checker merged the reports and opened the code for the ten largest claims. Nothing was built or run. The readers reported 92 body walks: 58 recurse on their own, 27 do both, 7 only read a shared answer. That is not a census.

**The claim tested:** each rule walks the tree and handles each construct itself, so the same facts are worked out many times and each rule is proven over every shape. **The checker's verdict: true in part.**

| Fact about one expression or statement | Separate answers | Verdict | Differences seen in the code |
|---|---:|---|---|
| Which places a node writes, and how (assign, compound, swap/replace, tuple element, ref bind, ref rebind, by-ref argument) | 20 | Confirmed | Seen. FactFlow's step splits tuple assignment with Deconstructions.Pairs, but its own loop summary tests only the raw assignment target. AbstractArgumentValues matches only a single-local target, so (a, b) = ... is neither recorded nor exposed. BodyHolders.Created skips compound assignment, ref rebind and tuple elements; ReturnedStorage skips ref rebind; ReadonlyStorage.Written and ObjectReach.Written take the raw target. The effect on programs was not… |
| Which members a node runs, written or implicit (operators, accessors, constructors, initializer entries, loops, patterns, indexes, clones) | 12 | Confirmed | Seen. Suspends follows only invocations, two property forms, indexers and constructor chaining: no new, operators, conversions, extension properties, initializer entries or patterns. CalledMember.Of and FieldEffects have no clone arm. ReadonlyInference, FieldEffects and CalledMember filter out intrinsic operators; PurityJudge and ContextCalls do not filter at the match. One reader claim is wrong: ReadonlyInference does cover interpolation, through… |
| Which members matching a pattern runs, and on which value | 8 | Confirmed | Seen. PatternCalls counts a getter or indexer only when its subpattern tests or binds; PurityJudge and ContextCalls count it always. ValueWrites.Read has no type-test refinement or tuple arm; ImplicitReceiverCalls has both. RefStructMembers.Matched has tuple but no type-test refinement, and matches the tuple literal without unwrapping conversions, which ImplicitReceiverCalls does. Not descending into nested subpatterns is documented as intended in… |
| Which parameter each argument fills, and whether it is passed as writable storage | 13 | Confirmed | Seen. The first three map through ValuePack.SlotOf; the others pair argument i with parameter i. SlotOf shows the two differ once a value pack fills more or fewer than one argument and fixed parameters follow it. The test for writable also differs: Ref/Out direction; IsRef and not IsReadonly; slot borrow or LendsStorage; PassesLocation. |
| The expression left after removing conversions that do not change the value | 10 | Confirmed | Seen. Operands and OriginSurvey.Stripped are identical (implicit, cast, as). PurityJudge omits as. Deconstructions and OriginSurvey.Unwrapped strip built-in implicit conversions only. Exchanges and SlotReads strip any implicit conversion, user operators included; SlotReads also strips clones. Exchanges and SlotReads probably ask a different question (what was written before conversion). |
| Whether an expression makes a fresh value that nothing else holds | 8 | Confirmed | Seen. Creates covers default, arrays, and operators, getters and slices whose signature returns fresh; it has no replace or propagation. IsTemporary has replace, propagation and void literal, but no default, array, operator or getter. LentValues.fresh adds array literals and some compounds. HeldOperands adds array literal and default by hand. Some differences follow from asking who must end the value; the last two places were seen by name only. |
| Whether running a node can throw or leave the statement | 4 | In part | Seen. Leaves answers no for intrinsic operators, coalesce, switch, array literals and function references; MayThrow answers yes by default. This is documented as intended in HeldOperands.cs:22-27, and Leaves falls back to MayThrow. So it is a layered pair, not careless copies. |
| Who takes an owned value at a step (move, keep, lend) | 6 | In part | Seen inside Flow: Changes and Taken in the same class list overlapping kinds separately; HeldOperands lists its own set but shares the Hands helper. LentValues.Of covers user operators and casts, which Changes has no arm for. Flow does read some ownership results. That the uses table could replace these was not shown: linear and relevant rules differ. |
| The receiver of an access or call | 8 | Confirmed | Seen. PurityJudge and OriginSurvey are identical; the last two are identical to each other. ObjectReach omits extension properties. ReadonlyReceiverPath excludes static members and adds calls. Small functions: easy to merge, little test saving. |
| Whether a callee leaves its receiver unchanged | 5 | In part | Seen. Escape reads declared readonly only, except for extensions, where it asks the ownership signature. FactFlow and FieldEffects also accept inferred readonly. The reader was wrong about UsesTable: CannotChange also reads the member signature (Readonly, Level). FieldEffects asks a wider question (any object's fields). |
| Whether an expression is a place, and which storage it names (root plus path) | 12 | In part | Seen, but mostly different questions: Named takes local, field and this.field; Referenced takes a field through any receiver; Root stops at non-value holders. IsView and IsReference list different ref-returning forms (IsView lacks PropertyReference). One path fact could feed them; the stopping rule would stay with each reader. |
| Which leaves a value can come from (switch arms, both sides of ??) | 10 | In part | Seen. CommonArmType handles switch only, which fits its question. Several others compute something per arm (origin, frame, ending) rather than list leaves, so they are folds, not copies. |
| Whether a node starts a separate nested body | 15 | In part | Seen from a search. Most list lambda, local function and async block. ReferenceReceivers and FreshReceivers add the lifted async expression; Origins and ReadonlyInference omit async block, possibly because they ask about closures. |
| Which values a pattern accepts, and when it matches everything | 8 | Not confirmed | Reported by the readers, not opened by me. 32 files mention the and/or pattern nodes, but the value domains differ, so much of this is a shared skeleton rather than one repeated answer. |

**Already shared, so the picture is fair.** Traversal: BodyWalker's child table (99 files) and one flat node list per analysis, so many rules are a switch over a list, not a recursion. Control flow: one graph per body and one solver, used by ownership, lifetimes, definite assignment, escape and fact flow. Small per-node answers: Operands (96 files), Exchanges, Deconstructions (18 files), PatternCalls (11), StorageLocations, ValueTargets, ValuePack.SlotOf. Type and member answers: OwnedTypes, Requirement, purity/readonly inference, ownership signatures. Ownership's judge already reads ready-made calls from the uses table and never sees a node. CalledMember is close to a call fact, but essentially only Handling reads it. What is missing is one agreed answer for writes, member calls and argument passing; the helpers exist and are used unevenly.

**What the sampled tests show.** By my count of Fact and InlineData rows, 7,908 of 16,755 are in files tagged only Tier 2, and 5,601 in files tagged only Tier 1. MemberData and property cases are not counted. The readers put shape repetition at 5% to 80% per class: 65-80% in the large readonly, held-operand, refined-position and value-write classes; 5-25% in ownership-row, drop-lookup, run-order and prover classes. In rows I read: ReadonlyValueUseTests runs the same 21 shapes twice, and HeldOperandLifetimeTests repeats one decision over takers and wrappers. Against that, many ValueWrites rows test order and aliasing, and most PurityJudge rows vary origin and promise. The sample is thin: about 30 classes of 719 files, picked mostly for size. Shares are guesses from names and rows, so no stage-wide percentage follows. Shape repetition also appears at Tier 1 (ReadonlyLocalReceiverTests, ReferenceReceiverTests), so it does not by itself explain the tier. Repo rules assign Tier 2 to any rule that walks a body. The tests show repetition; they do not show how many cases would go away.

**The case against.** 1. Repeated code is not proven to cause the case count. The testing rule sends every body-walking rule to Tier 2, and shape rows exist at Tier 1 too. 2. Many differences are deliberate or different questions: exits (documented), storage naming, freshness by who must end the value. One merged fact could need so many flags that it hides the same switches. 3. Order matters for much of it: fact flow, held values, lifetimes, aliasing, loops, run order of local functions. A per-node fact feeds these but does not decide them. 4. For ref-safety depth, by-reference receivers and pattern coverage, the shape is the input. A table moves those cases rather than removing them. 5. Some facts depend on rule results: readonly and purity promises, fresh returns and inferred tiers are fixpoints over bodies. The fact must stop at which member is called, not what it promises. 6. Ownership already has the table, and its test folder still holds about 1,457 cases (reader's count). Building the fact needs a row per kind, with its own tests. 7. Merging changes verdicts wherever copies differ today, and a wrong shared fact would break every reader at once.

**The checker's summary.** The code half of the claim holds in part. Writes, members run, pattern calls and argument passing are answered separately in about 8 to 20 places each, and I saw real differences in the code. Clearest case: FactFlow splits tuple assignments in its step but not in its own loop summary. The claim is too strong as worded: traversal, control flow and many small answers are already shared, and many rules are flat switches. Exits, takes, place naming and selection are only partly the same question. The test half is plausible, not proven. Repetition over shapes is heavy in several large readonly, lifetime and refinement classes and light in others; the sample cannot give a stage-wide figure. Best first facts: writes per node, members run per node (implicit ones included), argument-to-parameter with pass mode, and one place path. Flow, aliasing and fixpoint cases would remain at Tier 2. Limits: 91 is the readers' 92 reported walks less one duplicate, not a full census, and includes some that only read shared facts. Place counts are approximate. Nothing was built or run, so no difference is shown to misjudge a program. All paths are relative to /Users/lynxstar/Documents/GitRepos/MistLang/.claude/worktrees/unit-test-explosion-audit-ddf207/Source/Mist/ProgramAnalysis.

Sampled test classes, with each reader's estimate of the share of cases that repeat one decision over different shapes:

| Test class | Cases | Tier | Share repeated over shapes | What varies |
|---|---:|---|---:|---|
| `ConstructorStorageAssignmentTests.cs` | 106 | 2 | 55% | Kind of storage (field, four property forms, inherited, open-typed, tuple leaf) crossed with the assignment path (none, one branch, every branch, initializer, this-chain). The path axis re-proves the shared join for… |
| `FactFlowTests.cs` | 52 | 2 | 20% | Mostly distinct transfer and proof decisions (lend, compound, exactness, loop widening, where clauses), with some looped/unlooped and named-receiver variants. |
| `ClosedContainmentTraversalTests.cs` | 45 | 2 | 45% | Shape of the type graph leading to the same discipline violation (union, tuple, property vs field, base, recursion, method signature vs body). Type shapes, not body syntax. |
| `PatternRefusalTests.cs` | 195 | mostly 1, some 2 | 15% | Mainly the pair of types or the constant and bound (real decision inputs). A smaller block wraps one refusal in negated, conjunction, property, tuple, switch and list positions. |
| `ExhaustivenessRefusalTests.cs` | 97 | 1 | 15% | Scrutinee type and arm set, which are the inputs to coverage; a catch-all theory repeats 13 of the named cases. |
| `DeclarationShapeDecisionTests.cs` | 146 | 3 (header comment; builds from Mist… | 35% | Mist statement or type text: partly different rules (accessibility, constraints, duplicates, predicates), partly one admission repeated across initializer, pattern, index and type-naming positions. |
| `ReadonlyValueUseTests.cs` | 125 | 2 (class trait) | 75% | The route by which one readonly value gets another name or escapes (second name, array, tuple, switch arm, pattern, constructor, struct field). The 21 refusal shapes are repeated as 21 'ordinary parameter is free'… |
| `PositionReceiverRebindingTests.cs` | 70 | 2 (class trait) | 70% | One 'needs writable storage' decision wrapped in reassign / replace / ref local / ref argument / ref return / constructor argument / pattern lease / property subpattern, across receiver kinds. |
| `ReadonlyLocalReceiverTests.cs` | 98 | 1 | 75% | The syntactic form of the write or call (field, property, compound, increment, indexer, nested, tuple element, span element, coalesced operand) times class/struct/constrained. Already Tier 1, yet still one row per… |
| `RefinementDecisionTests.cs` | 180 | 3 by header comment, no Tier trait;… | 55% | Source snippets: how a fact is established (if, early return, while, negation, is pattern, length guard) and how the index is spelled (literal, ^k, field, this.field, stackalloc, slice). Many rows are the same bounds… |
| `RefStructPositionSiteTests.cs` | 53 | 2 (class trait) | 35% | The position a ref struct lands in (composite, literal, deconstruction, context, hole, slot, storage, type test, extension receiver). Many positions really are separate decisions with separate diagnostics. |
| `PurityJudgeTests.cs` | 150 | 2 | 40% | Scope kind (pure, local, local readonly) x whose receiver (own, this, frozen, parameter, static) x action (write, read, call of each promise). The source-looking strings are keys into hand-built trees… |
| `ValueWritesTests.cs` | 115 | 2 | 75% | One boolean (does the member write its value) across the route: setter, getter in a pattern, ref local, ref-returning member, local function, operator, loop. Each route is its own code path in ValueNames/ValueWrites,… |
| `ReadonlyInferenceReachTests.cs` | 92 | 2 | 70% | About one theory per construct (spread, initializer entry, collection Add, slice, foreach, unary operator, extension property, indexer, from-end), each crossed with the same two inputs: callee promise and whether the… |
| `ReferenceReceiverTests.cs` | 119 | 1 | 60% | The receiver's expression shape, which here is the input of the decision (location or value, and whether a wait intervenes). Coalesce/switch/narrowing combinations multiply. |
| `RefLocalReceiverScopeTests.cs` | 105 | 2 | 65% | Source expression of a ref rebind (field, property, indexer, call, alias) x receiver kind x block layout x argument kind. The decision is a depth number computed per expression kind. |
| `HeldOperandLifetimeTests.cs` | 68 | 2 | 80% | The construct around one decision (fresh operand held only if a later operand can leave): call, construction, array, deconstruction; wrapped, selected, propagated; each with propagates true or false. |
| `PatternHandoffPathTests.cs` | 48 | 2 | 80% | Host of a moving pattern (if, while, for condition, for step, foreach, statement, with, return, arm) crossed with in-guard and source kind. |
| `DropStorageLifetimeTests.cs` | 56 | 2 | 70% | Field versus property (bool) crossed with the path: handoff, replace, branch, return, repeat, propagate, drop, pass, pass through switch or coalesce. |
| `UsesTableNestedRowsTests.cs` | 40 | 2 | 15% | Mostly distinct rules of async blocks, lifts, lambdas and method groups: grant duration, capture versus lease, pending tasks. |
| `UsesTableDropsLookupTests.cs` | 44 | 2 | 5% | Inputs to the decision: which types, bounds, disciplines and fields yield which drops and context reads. |
| `OwnershipReportsTests.cs` | 61 | 1 | 10% | Inputs: holder tier, action and state chosen to give different diagnostic codes and arguments. |
| `RefinedPositionProofTests.cs` | 110 | 2 | 75% | One proof decision (violating, unproven, admitted, refined source, unrefined target) repeated per position: lambda result, array element, member initializer, switch arm, foreach variable, deconstruction, coalesce,… |
| `WriteReachDecisionTests.cs` | 121 | 1 (several build and walk whole… | 45% | Both: real inputs to reach (fresh vs shared receiver, struct copy, captured) and wrappers around the same root decision (parameter, extension receiver, recursive call, handed on). |
| `ReadonlyFunctionRunTests.cs` | 93 | 2 | 25% | Order and timing of function runs against links and resets. These are genuine inputs to a flow-sensitive decision. |
| `ChainTests.cs` | 20 | 1 | 5% | Facts and denials handed to the prover; no syntax shapes. Same pattern in BagTests and TermAlgebraTests (TermsTests does vary expression kind). |

## Decisions that are yours

1. **The behaviour check.** What form it takes and how large it is. Task records hold runnable reproductions with expected output, but the testing rules keep system tests sparse and you have twice refused replays of accumulated programs, so any form needs your exception.
2. **Incoming fixes.** Whether backend edge-case fixes keep landing in the old emitter while this is decided.
3. **The 17 confirmed defects.** Whether they are filed now, grouped by shared cause, or held.
4. **Copying generics.** Four rulings: whether a library's public generics stay open C# generics; what a generic type's name prints as; whether `unknown` views may go back to `dynamic` for copied declarations; and what happens to programs accepted today that copying would refuse.
5. **How much emitted C# has to look hand-written.**
6. **A new stage.** Whether one may sit between analysis and emission, and who owns each fact it needs.
7. **A, B or C,** after the deciding trial.
8. **L22's outcome.** A ref struct that inherits a body, where that body calls a default that uses the receiver as an interface value. On the branch this is refused, as the ref-struct requirements say (Requirement 3, criterion 11). Before, it compiled and ran the derived struct's member, and an existing test had that written down as intended. Programs of that shape stop compiling.
9. **A default's own calls.** A base's body calls default `D`, `D` calls default `E`, and a derived struct declares `E`. Today the derived `E` runs, on ordinary structs too. An existing test holds a neighbouring case on purpose.
10. **The 12 regressions on the branch.** Fix them there, or leave the branch as evidence.
11. **How names are told apart.** The copy-name answer numbers names in the order they are asked for. Deciding them from the whole program first would avoid that and needs the plan object.

## What none of this covered

- No spike tested option B. Option A was tried on the 17 defects only, in the shared answers round.
- No spike made any old code deletable, and none measured which old emitter lines stop running when bodies take the lowered path.
- The hard families were not tried on the lowered path: async, unions, optionals, guarded releases, tracked construction.
- Every spike was judged against one program, `AllFeaturesV2`, which is a tour of features and not a real program. The blocker ranking comes from its mix alone.
- Stage 4 and Stage 5 grew by about 57,000 lines in the same two weeks. Nobody asked why.
- Ownership, construction, unions, .NET interop and packed types (about 61,000 lines) had no focused reading of their own.
- Causes were counted in commits, not in lines added, and the commit labels have no second reader.
- Nothing is sized in lines or weeks.

## Defects found along the way, none filed

- The 17 confirmed cases above, and the earlier conversion-order case.
- A function type with a void result nested inside another type argument fails to compile (MIST-4563's report; not checked by me).
- With sharing, a two-element array tests true against a type parameter closed with `int[3]` (MIST-4561's report; not checked by me).
- `dotnet format --verify-no-changes` reported the same 1,038 diagnostics on a spike's base as on the spike, under SDK 10.0.113 (MIST-4558's report). Later spikes report it clean, and it was clean on the merge when I ran it on Kyrios, so this was one machine's setup.

Found on main during the shared answers round. Each is from a worker's report, with a program on its branch, and none was checked by me unless it says so:

- **The compiler's full type name spells type arguments by their short names**, so `Box<X.C>` and `Box<Y.C>` read alike. Five more shapes fail in C# for that reason, two of them outside copy names (MIST-4574). I ran the seven programs: they fail on the base and run on the merge.
- **Seven more wrong lines with the L08, L11 and L13 causes**, in three variant programs (MIST-4568). I ran them: the base prints the wrong values. One is still wrong on the merge: a writing getter inside a pattern in a hosted constructor argument.
- **Five routines keep a list that disagrees with the new answer on returned storage.** The worker calls each a likely L08-style defect and wrote no program (MIST-4568).
- **A default whose body is `this switch { ... }` or `this is var x`** still makes a derived ref struct run its own member in the base's body (MIST-4575).
- **A default reached from an inherited body runs the derived struct's members for its own calls**, on ordinary structs too. This is decision 9.
- **Static storage of a struct that holds a run-time closing** still takes its entries from the lists cut at 256 closings and 16 rounds. Not tried (MIST-4572).
- **30 generic classes that each close the next with `(T, T)` crash the compiler** with `MIST0423`, an overflow while building a tuple's name (MIST-4572).
- **Five book snippet `.cs` tabs are stale**: the snippet emitter rewrites them on main (MIST-4567).
