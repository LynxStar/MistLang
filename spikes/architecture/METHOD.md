# Architecture survey: what to look for and how to report it

## Why this survey

The C# emitter was replaced and analysis was given one home for four answers it used to
work out in 413 places. The suite is still about 29,000 test cases. The owner does not
want to accept that number until he knows the rest of the compiler is well designed. His
words, 2026-12-28: look for "more poorly architected parts of the compiler that need
more thought out things instead of a million one off things."

This survey reads the compiler area by area and reports where that is true, with
evidence, and what a thought-out mechanism would be in its place. It changes no code.

## What we found in the emitter, so you know the pattern

- Each kind of syntax node was handled in a median of 22 files.
- 301 thread-static fields carried data between unrelated code.
- About 900 past tasks each fixed one case of one construct.
- 10,587 test cases guarded about 100 distinct things. 9,461 of them asserted how the
  old code spelled its output.
- In analysis, "which parameter gets this argument" was worked out in 49 places, and 14
  of them were wrong in the same way.

## What counts as poorly architected

1. **One concept, many homes.** The same question answered separately in several
   places, so an edge case has to be fixed in each.
2. **A decision made by a list of shapes.** Code that enumerates kinds of node,
   combinations of modifiers, or particular names, where one definition over the type,
   the flow graph or the declaration would decide every case. Chains of "if it looks
   like this". Lists that grew one case at a time.
3. **Data passed by a side channel.** A field set by one step and read by a later one;
   a value saved and put back; a static table; a later stage handing a decision back
   into an earlier one.
4. **Tests that enumerate shapes of one decision.** Many cases that vary the spelling of
   the input while the decision stays the same. Test classes named for rounds of fixes.
5. **A stage doing another stage's work.** A rule about the language living in the
   backend or the binder; a stage working out again what an earlier stage knew.

## What does not count

- Size by itself. A big area can be well designed.
- Many files, where each file has one responsibility. A file per construct is the
  owner's intended layout in `ProgramModel` and in the emitter.
- A long table, where the table is the decision.

## What good looks like in this repository

- The ownership check: a table of the states a value can be in against the actions on
  it, with no rule about the shape of a program.
- `Mist.ProgramAnalysis.Content`: what a step does, described once, read by everyone.
- `ProgramModel/Construction/ClosingComparison`: one place decides when two closings
  are the same copy.
- The emitter under `Backends/CSharpTranspiler`: one stage per folder, one
  responsibility per file, values passed as arguments.

## The areas

| Key | Source | Tests |
|---|---|---|
| `effects` | In `Source/Mist/ProgramAnalysis`: purity (`Purity*`), readonly (`Readonly*`, `Rules/Readonly*`), context obligations (`Context*`), field effects | `Test/Mist.Tests/ProgramAnalysis` files starting `Purity`, `Readonly`, `Context`, `Field` |
| `ownership` | `ProgramAnalysis/Ownership`, `ProgramAnalysis/Handling`, and files starting `Held`, `Owned`, `Lifetime`, `Local`, `Task`, `Drop`, `Lent`, `Frame`, `Origin`, `Escape` | `ProgramAnalysis/Ownership`, and files starting `Uses`, `Owned`, `Ownership`, `Held`, `Lifetime`, `Drop`, `Frame`, `Escape` |
| `proofs` | `ProgramAnalysis/Refinements`, `ProgramAnalysis/Facts`, `Rules/FactFlow*`, and files starting `Refinement`, `Constraint`, `Range`, `Dependent`, `Value`, `Abstract` | files starting `Refinement`, `Refined`, `Constraint`, `Fact`, `Range`, `Dependent`, `Value`; `Test/Mist.Tests/RuntimeDependentValues` |
| `rules` | Every other analyzer under `ProgramAnalysis/Rules`, plus `ProgramAnalysis/Flow` and `ProgramAnalysis/Content` | the remaining files under `Test/Mist.Tests/ProgramAnalysis` |
| `model` | `Source/Mist/ProgramModel` (binding, overload resolution, conversions, clone derivation, closings, resolution, the model itself) | `Test/Mist.Tests/Semantics`, `Test/Mist.Tests/Construction` |
| `edges` | `Source/Mist/Driver`, `Common`, `Parsing`, `Lexing`, `Source/Mist.CLI`, and a second look at `Backends` | `Test/Mist.Tests/Driver`, `Common`, `Parsing`, `Lexing`, `Backend`, `Integration`, `Helpers`; `Test/Mist.CLI.Tests` |
| `tests` | The whole suite, as tests | everything under `Test` |

If a file plainly belongs to another area, leave it to that area and say so in one line.

## What to do in your area

1. **List the decisions.** Each diagnostic the area reports and each answer it produces
   for other code is a decision. For each give its home or homes (`file:function`), what
   it reads, and its tests (classes, number of cases, tier).
2. **Say how each is decided:** by one general mechanism, by a list of shapes, or a mix.
   Quote the evidence as `file:line`. For a list of shapes, count the entries.
3. **Read the history.** `git log --format='%h %s' -- <files>`. For each decision count
   the commits that added one case to it, and quote three. Note runs of follow-ups.
4. **Group the tests by decision.** Give the largest groups. Mark the groups where the
   cases vary the shape of the input and not the decision. Estimate how many distinct
   decisions the area's tests guard. Count the cases with no declared tier.
5. **List state and data passing** that fits point 3 above.
6. **Wrong answers.** If reading turns up an input the code decides wrongly, write the
   smallest Mist program for it and give what the compiler does. Do not go hunting.
7. **Propose, ranked by what each would retire.** For each cluster of one-offs: the
   mechanism that would replace it, in plain words with one worked example; what it
   replaces, as counts of functions, files and test cases; what could go wrong; whether
   it needs a decision about the language from the owner or is restructuring only; and
   a rough size in tasks.
8. **Say what is well designed** and should be left alone, and why.

For the `tests` area, steps 1 to 3 are replaced by this: sort every test class by what
its cases assert (a rule's decision; a fact; behaviour of a compiled program; how
something is spelled or built; plumbing), by the stage it exercises and its declared
tier, into a table `spikes/architecture/tests.tsv` with one row per class: class, area,
tier, methods, cases, what it asserts, and the decision it guards. Then report how many
distinct decisions the suite guards, the thirty decisions with the most cases, the
classes whose cases vary shape and not decision, and what the suite would be if each
decision were proven once where it is made.

## Rules for the report

- Read only. Change no file under `Source`, `Test`, `specs`, `samples`, `book` or `tools`.
- Plain words. Say what the code does with an example. No mathematical vocabulary.
- Every count is reproducible: give the command or the list behind it.
- A finding without evidence is left out. Do not pad, and do not rank by size.
- Start with a table of findings: what, where, how many, what would replace it.
- At most 500 lines. Put long inventories in a `.tsv` beside the report.
- Write `spikes/architecture/<key>.md` (and `<key>.tsv` if you need one).
