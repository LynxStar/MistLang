# Architecture survey: what the seven reports say

Read at main `d7dee4689` (2026-12-28). Seven read-only surveys, one per area, each by a
separate Codex worker following `spikes/architecture/METHOD.md`. The reports and their
inventories are on branch `spike/architecture` under `spikes/architecture/`. This file is
the coordinator's reading of all seven. No code was changed.

## The short answer

The rest of the compiler is not built from one-offs the way the old emitter was. The
suite is large because the compiler makes many decisions and most of them have several
independent inputs.

- **29,354 test cases guard about 972 distinct decisions**, about 30 cases each.
- The old emitter's tests were 90% spelling. Here, removing every case that asserts
  spelling or construction would leave 27,378.
- The largest single decision has 314 cases. The top 30 together have 5,259. 487
  decisions appear in one test class only.

There are real design weaknesses, and they are of one kind: **a stage works out again
something an earlier stage already knew and did not hand on.** That is the same fault
step 5 fixed for four answers. The surveys found it in five more places, and found six
wrong answers by reading.

## Where the tests are

| Stage exercised | Cases | Distinct decisions | No declared tier |
|---|---:|---:|---:|
| Analysis | 17,906 | 447 | 934 |
| Model and binder | 6,412 | 226 | 918 |
| Parsing | 1,149 | 73 | 558 |
| Storm's own tests | 935 | 31 | 656 |
| Driver | 756 | 48 | 111 |
| CLR import | 590 | 26 | 21 |
| Emission | 434 | 49 | 7 |
| Everything else | 1,172 | 72 | 241 |

## What is well designed, and should be left alone

- **Ownership.** The permission tables are the rule: 5 states, 6 holders, 10 actions,
  no rule about the shape of a program. One place turns syntax into rows. One flow check.
- **The binder's layout.** A file per construct. Overload selection, name lookup, clone
  derivation and substitution each have one centre. Generics run on one substitution
  engine fed by ten sources of bindings.
- **Purity's core.** The rule for whether a promise suffices, and the way promises
  settle across members.
- **Diagnostics.** One admission path, one renderer, one policy table.
- **The new emitter's stages.** The boundaries hold. Three leaks are listed below.

## Wrong answers found by reading

| # | What goes wrong | Area | Executed? |
|---|---|---|---|
| 1 | `P += Need(x)` where `P`'s getter changes `x`: a 9 passes a parameter that admits only 0. The proof about `x` is dropped after the argument is read, but the getter runs before | proofs | yes |
| 2 | A pure method calling a pure method that needs a generic context is refused as impure: the unfilled `T` is compared, not the filled `int` | effects | yes |
| 3 | `stackalloc A<int>.B[1]` is refused as having no size | parser | traced |
| 4 | `stackalloc (int, int)[]` misses the missing-size error | parser | traced |
| 5 | `namespace 42;` passes the name check | parser | traced |
| 6 | A project name with a non-ASCII letter is rejected with an empty list of offending characters | driver | traced |

## The five weaknesses, ranked

Ranked by how many separate places each would bring to one, and by whether it has
already produced a wrong answer. "Cases to review" are the reports' counts of tests that
touch the code; none of the reports promises that those tests would go.

### 1. What happens at a step is still described more than once

Step 5 gave arguments, calls, places and writes one home. Four more answers about a step
are still worked out separately.

| Answer | Separate homes today | Report |
|---|---|---|
| Which reads and calls actually run, and in which direction | 5 rules, 6 to 23 branches each | effects 2, rules 3 |
| What a step might change, for proofs | 10 functions, two schemes (within a step, around a loop) | proofs 1 |
| When a value is produced, held and handed over | 9 selectors in 3 files, 29 follow-up fixes | ownership 2 |
| Which cleanup calls run on exit | purity rebuilds it from 17 producers | effects 3 |
| The inputs of each lowered operation, in the new emitter | the same 15 operations listed in 3 functions | edges 2 |

Wrong answer 1 is this weakness. About 20 tasks. Restructuring only.

### 2. A choice is made, thrown away, and guessed again

| Choice | Who guesses again | Report |
|---|---|---|
| Whether an argument is the whole collection or one element | later binder code, from the shape of the expression | model 1 |
| Which type a value has to meet, and which union member takes it | proofs, ownership and two rules, separately | proofs 4, ownership 3, rules 2 |
| Which member fills an interface slot | purity, context and conformance: 3 paths | effects 5, rules 5 |

About 12 tasks. Restructuring only.

### 3. The binder and ownership predict what the C# compiler will do

Seven binder functions in six files, and twenty ownership helpers, decide what the
emitted C# argument or conversion will be able to do. The project's own rule is that only
two seams know the backend language. The new emitter has the mirror image: it recognizes
regex and task calls a second time while building the C# tree, in 13 places.
Reports: model 5, ownership 3, edges 3 and 5. About 8 tasks. One part may need a
decision: where Mist's own ranking and C#'s limits disagree.

### 4. Work done on shared state and then undone

| Where | What | Report |
|---|---|---|
| Trial binding | each caller decides which side effects to put back, in 7 files | model 2 |
| Lookup | binds unfinished bodies, then undoes the edits | model 6 |
| Flow graphs | an answer depends on who is building another answer at the time | rules 8 |
| New emitter | changes a setter's lifetime plan after analysis produced it | edges 4 |

About 8 tasks. Restructuring only.

### 5. What a pattern accepts is read several times

Six functions in five files interpret a pattern to answer two questions (is this arm
reachable, is the switch complete), and three more walks follow a receiver through a
pattern. This is the largest single group of tests: 315 reachability and 232 completeness
cases, plus 336 touching the receiver walks. Reports: rules 6, effects 4, tests 4.
About 8 tasks. Restructuring only.

## The test suite itself

These need no compiler change and can run beside anything else.

| What | Cases | Size |
|---|---:|---|
| Rows that send a judge the identical call under a different label | 70 to 72 | 1 task |
| One fault tried as a full grid (4 keywords × 5 types × 5 positions, and one like it) | 148 | 2 tasks |
| Cases that vary the form of the input for one question, conservative count | 2,824 | review by class |
| Cases with no declared tier | 3,446 | audit |
| Cases that lex, parse and build a whole program to ask one rule one thing | 273, up to 791 | 3 to 5 tasks |
| Cases labelled Tier 1 that run the parser | 20 | 1 task |
| Purity "round" classes: 181 cases over 23 decisions, built by string-keyed fixtures | 181 | 2 to 4 tasks |

The fifth and sixth rows break the tier rules in the root `AGENTS.md`.

How far the count could fall is not established. The one report that estimated it said a
grid of 100 becomes 12 when each input's effect is proven separately. Applied to the
2,824 shape-varying cases, that is a few thousand at most. Nobody recommends the floor
of one case per decision (972).

## Smaller findings, by area

- **Model:** three places rebuild the same walk over the parts of a type; two failure
  checks list expression inputs separately (four commits added a branch to both); three
  comparisons repeat how to pair type parts.
- **Proofs:** a list of 17 filters and a list of 19 judgements kept in step by hand; a
  slot's origin is kept through a copy, lost at a join and recovered separately on a
  loop; three inventories of the calls that reach a nested body.
- **Ownership:** ordered handling follows other members again to learn what a stored
  function sees (9 single-case fixes); retained storage adds a second set of duties to
  the walk; a task's holder and its escape message both walk up the syntax.
- **Rules:** two loops pick slightly different sets of declared names; property and
  indexer conformance checks run in parallel.
- **Edges:** incoming and outgoing .NET type names have separate tables, 23 pairs
  repeated; the command line keeps its command names in four places.

## What is not established

- The surveys read code. Only wrong answers 1 and 2 were run.
- "Cases to review" is not "cases to delete".
- Storm and its generated parser were outside the survey.
- Each report is one worker's reading of one area. Where two reports touch the same
  code (proofs and rules on value destinations, effects and rules on member uses) they
  agree, which is some check, but nothing was reviewed twice by design.
