# Pushing tests down: method

Every push-down task in this set reads this file first, then `## Tests` in the root
`AGENTS.md`, `Test/AGENTS.md` and `.claude/skills/testing-philosophy/SKILL.md`, then its own
brief.

## Why

2,340 test cases run earlier stages of the compiler to build their input, which makes them
Tier 4. The pyramid allows a handful per boundary. Four audits read every one of those
classes and sorted them:

- `spikes/architecture/audit/audit-tests-parsing.md`
- `spikes/architecture/audit/audit-tests-semantics.md`
- `spikes/architecture/audit/audit-tests-analysis.md`
- `spikes/architecture/audit/audit-tests-backend.md`

Two thirds of the cases build a whole program to reach a decision that can be called
directly today. The owner, 2026-12-28, agreed to push them down one class at a time: the
decision is exercised through a function that takes only its inputs, a table over that
function replaces the source-driven cases, and a few source-driven cases stay as the check
on the seam. He set the target at about 100 Tier 4 cases in the whole suite, and ruled that
the lexer, the parser and the pretty printer are one module, so a test that lexes its own
literal string and checks the tree, or prints a tree and parses it again, is Tier 2.

On 2026-12-29 he ruled on test input, after the first two tasks under this method: a test
at any tier may turn Mist text into syntax nodes with the parser alone, in memory, through
the one shared helper; a test may not run the binder over a whole program to check one
decision. The rule is in `## Tests` in the root `AGENTS.md`, under "Text may make syntax,
and only syntax". "Building the input" below is how this set applies it.

## What to do with a class

Your brief names your classes by their number in one audit report. The audit entry for each
says what the class proves, how it builds its input today, and which bucket it is in:

- **Module.** Change the tier trait to 2. Nothing else.
- **Function exists.** The entry names the function and says what the direct input and the
  expected result are. Make that input as "Building the input" says and assert the same
  decision. Where an entry says "hand-built syntax", read "parsed text".
- **Seam.** The report's "Boundaries and cases to keep" table says which cases stay as
  Tier 4 and how many. Keep those, stopping each at the boundary it names. The rest of the
  class's seam cases are retargeted like "Function exists", or removed where the table says
  the boundary is covered elsewhere.
- **Unclear.** The entry names the lower-tier test it repeats. Remove the repeat.
- **No function** and **Valid behaviour** classes are not yours unless your brief says so.

Put each new test where the tests of the stage that owns the decision live, in a namespace
that matches its folder, with its tier declared by trait.

## Building the input

A function under test takes two kinds of input, and they are made differently.

**Syntax is parsed text.** Where the function takes a syntax node (a statement, an
expression, a type reference, a pattern, a declaration), write the Mist text in the test
and get the node from `Test/Mist.Tests/Helpers/ParsedSyntax.cs`: `Statement`, `Expression`
and `Postfix`, or `ParsedSyntax.Parse(text, rule)` with any other entry point of
`MistParser.WithPositions`. It runs the lexer and the parser only, in memory, and fails the
test with the parser's message when the text does not parse.

- Do not build a syntax node by hand when its shape has a Mist spelling.
- Do not add a second text-to-syntax helper, or a private copy of this one in a test class.
- Hand-build syntax only for a tree the parser cannot produce, when that tree is the point
  of the test, and say so in the report.

**Program model is built by hand.** The types, members, locals and facts the function
reads are model values. Build them with `HandBuiltModel`, `DeclarationFragments`,
`BindingFragments`, `HandBuiltRefinements` and their neighbours under
`Test/Mist.Tests/Helpers`. Text never becomes a bound program: no `ProgramModelProbe`, no
`StandardModelProbe`, and no `ProgramModelBuilder.Build` over parsed declarations to get a
model for another function's test.

**A rule's input is model.** The owner chose this on 2026-12-30 over binding a parsed
fragment: a test of an analysis rule builds the bound switch, pattern, statement or
declaration it judges by hand, and runs the rule only. Where the rule's answer depends on a
shape or a fact the binder records, a binder test on parsed text shows that the binder
produces what the rule test builds by hand. Use the one that exists, or add it beside the
binder's tests, and name it in the replacement table next to the rows that lean on it.

Do that pairing for every distinct Mist text among your classes' old cases, before the
first review and not only where a review points. Reviews of these tasks kept finding one
more binder fact that only the old whole-program case had checked. For each such text:
parse it, bind it with the binder function, and assert what the rule test builds by hand
(node kinds, types including refined and alias-backed ones, constants and literals with
their types, operand order, the selected member or operator). A fact that comes from the
real Standard declarations and cannot be shown on hand-built types keeps a Tier 4 case,
as "What must not be lost" says.

The pairing covers the old class's fixture declarations as well as its statements. A
hand-built type, alias, method, parameter, property or accessor repeats facts that a
declaration builder used to produce from the fixture text: a refinement on a parameter or
an alias, an accessor being `init`, a modifier, a base type. For each such fact, parse the
fixture declaration and run it through the builder step that owns it (the alias, method,
property or accessor builder), and assert the fact the hand-built value carries. And the
hand-built input has the node kinds the bound text has: an operand written as a
construction is a construction in the rule's input, not a local that stands in for it.

A binder step that turns a declaration's syntax into model is a function with syntax
input like any other: its tests parse the declaration text and call that step. A test that
needs an earlier local in scope may bind that local's parsed statement through the same
binder function it is testing.

`Test/Mist.Tests/Semantics/OwnedProvenanceParsedTests.cs` on `main` is the worked example:
parsed statements and call expressions, with the classes `Config`, `Sink` and `Vault` built
by hand.

**Tier.** Parsing the text does not set the tier; what then runs on the nodes does. One
decision function on plain values or one node is Tier 1. A binder's dispatch chain over a
statement or an expression, or a rule over a small model fragment, is Tier 2.

## What must not be lost

**Every decision a removed case proved is still proved.** A table row replaces a
source-driven case only if it asserts the same outcome for the same situation: the same
diagnostic at the same place, or its absence; the same chosen member; the same resulting
type or fact. A row that only checks "no error" where the old case checked which rule
spoke is not a replacement.

Your report carries a replacement table, one line per old case or theory row: the old test
and case, and what now proves it (the new test and row), or "removed: repeats <test>", or
"kept as Tier 4: <boundary>". A reader must be able to pick any old case and find its line.

This section wins over any count. When a decision can be protected only by a
source-driven case the keep table does not name, keep that case as Tier 4 and give the
reason in the report. Do not stop for it.

If the audit's entry is wrong (the function it names cannot take the input, or the
decision really is made only inside a walk over a whole program), do not force it: leave
that class's cases as they are, and say so in the report with what you found. That is a
design finding, not a failure.

## The sweep, before you hand to review

The old cases bound whole programs, so on the way to the decision they were written for
they also checked binder and analysis decisions that have no test of their own. Reviews
found those a few per round, by changing a condition and seeing only the old cases fail,
and on the analysis tasks fifteen rounds of that did not reach the end. Sampling finds
some; it cannot say how many are left. So the implementer measures the whole set once,
and the scope comes from a measurement, not from judgment about which functions matter:

1. **Scope.** Run your classes' old cases, as they were at the parent commit, under the
   coverage collector the test projects already reference (`coverlet.collector`). Every
   line they execute under `Source/Mist/ProgramModel` and `Source/Mist/ProgramAnalysis` is
   in scope. Put the size at the top of your report: files, lines, and conditions (each
   `if`, each `switch` arm, each guard, each comparison that picks an answer).
2. **Change each condition once**, in a scratch copy of the repository (never the
   worktree you commit from): negate it, or make the arm unreachable. Build. Run the old
   cases.
3. **Where the old cases fail, ask the whole suite.** Run every current test except the
   old cases: your new tests and everything else in the solution. If any of them fails,
   that decision is protected; record one test that fails. If none fails, it is a lost
   decision.
4. **Give each lost decision a test where its owner's tests live.** A binder or
   declaration-builder decision gets a binder test on parsed text; a rule's decision gets
   a rule test on hand-built model; a fact only the real Standard declarations supply
   keeps a Tier 4 case. Then run that change again.
5. **Report the whole table**: every condition in scope, by file and line, what you
   changed, and the result on each side. At handoff the list of conditions that only the
   old cases catch is empty. A condition neither side catches is listed and left; it is
   not yours to fix.

Restore the scratch copy from a saved copy of the file, never with `git checkout`. Script
the loop and run it across cores: it is one build and one short test run per condition,
and a suite run only where the old cases fail. This is a few thousand conditions for a
large set of classes; that is the size of the job, and it is done once.

## Limits

- Change tests and test helpers only. No file under `Source/` changes, unless your brief
  names an extraction.
- Do not change `Test/Mist.Tests/Helpers/ProgramModelProbe.cs` or `StandardModelProbe.cs`:
  other classes still use them.
- Do not weaken an assertion to make a retargeted test pass. If your direct input gives a
  different answer from the source-driven case, one of them shows something real: stop on
  that case, keep the old test, and report both results.
- Do not touch a sample, the baseline, a spec or anything under `spikes/`.
- Do not add a thread-static, thread-local or async-local field.
- A warning in code you wrote for this task is yours to remove by fixing that code (a
  helper that uses no instance state becomes static, an unused value goes). The root
  `AGENTS.md` rule to stop and wait applies only to a warning you cannot remove without
  suppressing it or changing code outside your task. Do not stop for the first kind.

## Done means

- `dotnet build Mist.slnx` with zero warnings.
- The full test suite passes: `tools/test-ledger/run.sh` with no filter, in the foreground.
- `dotnet format Mist.slnx --verify-no-changes` passes.
- The report gives, for your classes: Tier 4 cases before and after against the audit's
  keep count, cases by tier after, and the replacement table.
- Every handoff to review carries the complete report, after rework too: the whole
  replacement table and the whole sweep table, not only what the last round changed. A
  reviewer sees only your latest report. The tables go in the report's evidence list,
  not in the handoff output, which has a small size limit and accepts only the keys the
  workflow defines: one evidence entry per old test class for the replacement table and
  one per source file for the sweep, each under about 4,000 characters. Keep the handoff
  output to a few sentences: the commit range, the totals, and "use the report's
  replacement table and sweep for sampling". Keep the full tables as files under
  `TestResults/` too, listed as artifacts.

## For the reviewer

Try to show that something was lost, and pass the change only if you cannot.

- Pick old cases at random from every class, at least one in five, and follow each through
  the replacement table to the row that now proves it. Check the row asserts the same
  outcome, not a weaker one.
- Check the implementer's sweep. Its scope is measured, so check the measurement: run
  the old cases under coverage yourself, pick twenty conditions on lines they execute,
  and confirm each is in the table. Then repeat at least one row in ten in a scratch copy
  of the production code and compare results. Restore from your copy, never with
  `git checkout`. A report with no measured sweep is one finding: return ChangesRequested
  for it at once, without probing by hand.
- If a condition in scope is missing from the table, or a row's result is wrong, say
  which; that makes the sweep incomplete, and the finding is "complete the sweep", not
  the single condition. Do not hunt for further gaps by hand outside the table: a gap
  the old cases could catch is on a line they execute, so it is in the table or the
  table is wrong.
- For a task whose classes test analysis rules: check that the replacement table pairs
  every hand-built rule input with a binder test, for every distinct Mist text among the
  old cases, as "A rule's input is model" says. If it does not, return ChangesRequested
  with that as one finding ("pair every old case's text, not only the ones named so
  far"), alongside any lost decision you found. Naming gaps a few at a time did not
  converge on these tasks.
- A handoff that lacks the complete replacement table or sweep is a finding: return
  ChangesRequested asking for the complete report. Do not stop the run for it. The
  tables are in the report's evidence list, as "Done means" says, not in the handoff
  output; read them there.
- Run the full test suite, the build and the format check on the checkpoint yourself.
- The workflow's handoff shows you the implementer's report first. That cannot be helped;
  say so, and do your own tracing from the old test files at the parent commit.
- Return ChangesRequested for a lost or weakened decision, a missing line in the
  replacement table, a Tier 4 count above the audit's keep count with no reason given, or a
  failing gate.

## Delivery

The run follows the project workflow: the implementer commits locally and does not push; the
checkpoint goes to review; delivery to `main` happens only after review passes, as a
fast-forward after rebasing onto the newest `origin/main` and running the build, the full
test suite and the format check again. Other push-down tasks change other test classes at
the same time: keep both sides when rebasing. Never force-push, never open a pull request,
never push to another branch or repository. Do not create, change or close Carbonek tasks.
Do not stop to ask a question: make the call a careful engineer would make and list it in
the report under "For the owner".

When two instructions seem to pull against each other, this is how to go on without
stopping. A repository rule about what the code must be (zero warnings, the tier rules,
`Test/AGENTS.md` rules such as the wall-clock collection) always holds: meet it by
changing your own change, even where your brief says "nothing else". Between your brief
and this file, the brief wins on which classes and cases are yours, and "What must not be
lost" wins on everything else. A reviewer who finds such a gap returns ChangesRequested
with the one thing to change. Stop only when a repository rule cannot be met without
changing code outside your task; then say exactly which rule and which code.
