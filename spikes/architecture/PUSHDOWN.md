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
  expected result are. Port each test as "How to port a test" says, making input as
  "Building the input" says. Where an entry says "hand-built syntax", read "parsed text".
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
binder's tests, and name it in the purpose table next to the tests that lean on it.

That binder test is one of the parts in "How to port a test": write it only where the
test's purpose depends on that fact and no existing binder test covers it. The hand-built
input has the node kinds the bound text has: an operand written as a construction is a
construction in the rule's input, not a local that stands in for it.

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

## How to port a test

Take the old tests of your classes one at a time.

1. **Say what the test is for.** One sentence: the compiler behaviour it exists to
   protect, for example "a cast from a refined alias to its base type is refused when the
   value is not proven". Take it from the test's name, its assertion and the audit entry.
   If you cannot say what a test is for, say so in the report and leave it; do not port
   it blindly.
2. **Break that purpose into the parts that produce it**, each owned by one stage: the
   rule's decision on its input; a binder or declaration-builder step that produces a
   fact the purpose depends on (the alias carries its refinement, the argument binds to
   the alias type); a fact that only the real Standard declarations supply. List only
   the parts the purpose depends on. What the old test merely ran through on its way is
   not a part.
3. **For each part, look first for a test that already covers it**, anywhere in the
   solution. If one exists, name it and write nothing. If none exists, write the test
   where that stage's tests live, at that stage's tier, with its input made as "Building
   the input" says. A part only the real Standard declarations can show keeps a Tier 4
   case; the audit's keep count is not a ceiling for that.
4. **Remove the old test.**

The report has one line per old test: its purpose, its parts, and for each part the test
that covers it, marked "existing" or "new". A reader can pick any old test and see why
it existed and where each piece of it now lives.

**What this is not.** It is not a search for everything the old test could have caught.
An old test that bound a whole program ran about a third of the compiler; it was the
test for one behaviour, not for all of that. Do not change compiler conditions to find
out what else the old test would have noticed, and do not add tests to keep that
accidental reach. "Nothing at all was lost" cannot be proved and is not the goal. The
goal is that each test's purpose is covered, part by part, by the smallest tests at the
right tier, without repeating what another test already covers.

If the audit's entry is wrong (the function it names cannot take the input, or the
decision really is made only inside a walk over a whole program), do not force it: leave
that class's cases as they are, and say so in the report with what you found. That is a
design finding, not a failure.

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
- The report gives, for your classes: Tier 4 cases before and after, cases by tier
  after, and the purpose table from "How to port a test".
- Every handoff to review carries that whole table, after rework too; a reviewer sees
  only your latest report. Put it in the report's evidence list, one entry per old test
  class, each under about 4,000 characters, not in the handoff output, which has a small
  size limit and accepts only the keys the workflow defines. Keep the handoff output to a
  few sentences: the commit range, the totals, and where the table is.

## For the reviewer

Check that each test's purpose is covered, not that nothing at all changed.

- Pick old tests at random from every class, at least one in five, and read each at the
  parent commit. For each: is the stated purpose what the test was for? Are the parts
  the ones that purpose depends on, with none missing? Does each named test really cover
  its part? Read it; where you doubt it, change the one condition that part is about in
  a scratch copy and see the named test fail.
- Check "existing" claims: the named test exists, is not one of the old tests being
  removed, and asserts the part, not merely runs through it.
- Check "new" tests: each asserts a part of some old test's purpose, sits with its
  owner's tests at the owner's tier, and does not repeat an existing test. A new test
  that repeats existing cover, or that exists only to keep something the old test ran
  through by accident, is a finding: it should go.
- Do not look for other compiler changes the old tests would have noticed. That search
  has no end and is not the standard.
- Run the full test suite, the build and the format check on the checkpoint yourself.
- The workflow's handoff shows you the implementer's report first. That cannot be helped;
  say so, and read the old tests at the parent commit yourself.
- Return ChangesRequested for a wrong purpose, a missing part, a part whose named test
  does not cover it, a new test that repeats existing cover, a Tier 4 case kept without a
  reason, or a failing gate. A report without the purpose table is one finding; return
  it at once.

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
and this file, the brief wins on which classes and cases are yours, and "How to port a
test" wins on everything else. A reviewer who finds such a gap returns ChangesRequested
with the one thing to change. Stop only when a repository rule cannot be met without
changing code outside your task; then say exactly which rule and which code.
