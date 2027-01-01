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
  expected result are. Replace each test as "What a replacement is" says, making input as
  "Building the input" says. Where an entry says "hand-built syntax", read "parsed text".
- **Seam.** The report's "Boundaries and cases to keep" table says which cases stay as
  Tier 4 and how many. Keep those, stopping each at the boundary it names. The rest of the
  class's seam cases are retargeted like "Function exists", or removed where the table says
  the boundary is covered elsewhere.
- **Unclear.** The entry names the lower-tier test it repeats. Remove the repeat.
- **No function** and **Valid behaviour** classes are not yours unless your brief says so.

Put each new test where the tests of the stage that owns the decision live, in a namespace
that matches its folder, with its tier declared by trait.

## The second set: tests below Tier 4

An audit on 2026-12-31 (MIST-4846 to MIST-4848) read the tests tagged Tier 1 to 3 that
still bind a whole program from text, and found 198 methods that do it to check one
decision. A brief for this set names its files and says how many methods in each are
yours. For these tasks:

- "Why" and "What to do with a class" above describe the first set and do not apply.
  Treat every method of yours as "Function exists": find the binder step that makes the
  decision and call it on a fragment.
- A decision on a statement or an expression: parse that text and bind it with
  `BindingFragments` and `ParsedBinding`, against declarations given to the binder
  directly.
- A decision on a declaration (the modifiers it records, a diagnostic it earns): parse
  that one declaration and run the binder step that owns the decision on it, for example
  `BindingFragments.BuildClass`, `BuildStruct`, `BuildEnum` or `BuildAlias`.
- Look first at the lower-tier tests the first set wrote for the same class and at the
  topic helpers under `Test/Mist.Tests/Helpers`; the old method may already be covered.
- Where no step can be called on a fragment and the decision is reached only by binding
  the whole program, or the test is about what the real Standard sources declare, keep
  the method as it is and say why and which entry point is missing. Do not change
  `Source/` to make one.
- Leave every method that is not yours exactly as it is.
- In the replacement table write "kept as it is: <reason>" where the first set wrote
  "kept as Tier 4". The reviewer checks that each kept method has a reason.
- The report also gives, for each file, its lines before and after, and the lines added
  to helpers: the owner asked what this conversion costs.

## The third set: syntax assembled by hand

"Building the input" below says syntax is parsed text. Tests written before that ruling
still assemble syntax in C#: `new ...Node { ... }` trees, the builders in
`BindingFragments` (`Identifier`, `Expression`, `Arguments`, `TypeArguments`, `Name`,
`TypeName`, `Lambda`), `BitwiseSyntax` and `FlagsFragments`, and private builder methods
inside test classes. The owner approved converting them on 2026-12-31. A brief for this
set names its files. For these tasks:

- "Why", "What to do with a class", the second set and "What a replacement is" do not
  apply. No test moves tier, none is added and none is removed. The function a test calls
  and what it asserts stay as they are. Only the way the test makes its syntax changes.
- Where a test hands the function it calls a syntax node whose shape has a Mist spelling,
  write that text in the test and parse it through `ParsedSyntax`, or through
  `ParsedBinding` where the test binds the node with the binder function it already
  called.
- The text spells the tree the test built: the same operators, nesting, parentheses,
  literal kinds, modifiers and type arguments. Read the old construction to the end
  before writing the text; a builder may add or leave out a node the short spelling has.
- Keep by hand, and write "kept by hand: <reason>" for the test: a tree the parser cannot
  produce, when that tree is the point of the test (a missing child, a node in a position
  the grammar forbids, a recovery shape).
- Leave alone, with no line in the report: an empty node that only gives a hand-built
  model value its declaration or its position and that the function under test never
  reads; trees made by an FsCheck generator; every model value.
- An assertion may change in one way only: where it named a position or a source the
  hand-built node did not have and the parsed text now has. List each such change.
- If a converted test changes its result, the text and the old tree differ in something
  the function reads. Fix the text. If no text gives the old tree, the test is "kept by
  hand".
- Delete a private builder method in a test class once it has no caller. Do not remove or
  change a shared builder under `Test/Mist.Tests/Helpers` or `Test/Mist.Tests/Common`:
  other tasks run beside yours and still call them, and a last task removes the ones
  nobody calls. Add an entry point to `ParsedSyntax.cs` or `ParsedBinding.cs` only where
  the one you need is missing; keep both sides if a rebase meets another task's addition.
- The report gives, for each file: tests converted, tests kept by hand with their
  reasons, assertions changed for a position, and the file's lines before and after.

The reviewer of a third-set task reviews against this section and nothing more: pick
converted tests at random from every file, at least one in five, read each at the parent
commit, and check that the text spells the tree the old code built and that the call and
the assertions are unchanged; check that each "kept by hand" reason holds; run the build,
the full test suite and the format check on the checkpoint. Return ChangesRequested only
for a text that spells a different tree, a changed call or assertion beyond the position
case, a changed tier, a test added or removed, a "kept by hand" with no reason, or a
failing gate. Do not ask for more conversions than the files hold.

## The fourth set: repeats

The first set replaced each Tier 4 test with lower-tier tests. Its early briefs did not
say to look first for a test that already covered the same thing, so some of the tests it
added may repeat tests that were there before. The owner approved finding and removing
them on 2026-12-31. A brief for this set names commit ranges and files; your methods are
the test methods a file has at the end of its range and did not have at the start, where
they still exist on `main`. For these tasks:

- A test T is a repeat of a test U when U calls the same function, on input that takes
  the same path through it, and asserts everything T asserts. Inputs that differ only in
  names, or in values the function does not tell apart, take the same path.
- U exists on `main`, is at the same tier as T or a lower one, and is not itself removed
  by this task. Where two of your methods repeat each other, one stays.
- For each of your methods, look for U among the tests that call the same function:
  search the test tree for the function's name. Look no further than that.
- Where U exists, remove T and write the line "T: repeat of U". A row of a theory that
  repeats another row or another test is removed alone, with the same line. Where no U
  exists, T stays and needs no line.
- The analysis deliveries paired each rule test with a binder test on parsed text that
  shows the binder records what the rule test builds by hand. Those pairing tests are the
  likeliest repeats: check each against the binder tests that existed at the start of the
  range.
- Change nothing else. Do not rewrite, merge or move a test. Delete a helper only when
  your removals took its last caller and it is private to that test class.
- "Why", "What to do with a class", the second and third sets, and "What a replacement
  is" do not apply.
- The report gives the number of methods examined, the number removed, and the table of
  removals. It does not need to show that no repeat is left.

The reviewer of a fourth-set task reads every removal: T at the parent commit, and U.
Return ChangesRequested only for a removal where T asserted something U does not, or took
a path U does not take (that T is restored), for a change to anything other than a
removal, or for a failing gate. Do not ask for more removals.

## The fifth set: copies folded into theories

The owner's standard for the form of a test, 2026-12-31: one test that tries many inputs
is fine; many separate tests that differ only in their input are not. A scan of `main`
found 313 tests in 105 groups where, within one class, the tests have the same body and
differ only in literal values. Reading a few showed that not every member of a group
checks something of its own. On 2027-01-01 the owner chose to fold each group into one
theory and to drop the members that check nothing new. A brief for this set lists its
groups: the file and the member methods. The scan and the whole list are under
`spikes/architecture/audit/test-copies/` on this branch.

The scan compared text, so a group is a candidate, not a verdict. Read each one.

**Decide what each member checks.** The subject of a group is the construct or decision
its class and its names say it tests: how a `with` statement prints, which type an
inherited field resolves to. Read the code for that subject, then sort the members:

- A member is kept when its input makes the subject's code do something no other kept
  member's input does: another form of the construct, another branch or table entry, a
  boundary, or an expected answer that can be wrong on its own.
- A member is dropped when it differs from a kept member only in something the subject's
  code does not look at: a name, a literal value, or a part of the input that the code
  hands on to other code unread. A printer for a `with` statement prints its initializer
  by calling the expression printer, whatever the expression is, so `with var x = 42;`
  and `with var ctx = new MyContext();` are one check of the `with` statement. The other
  code has tests of its own; this class is not the test for it.
- When you cannot tell, keep the member.

**Fold what is kept.** The kept members of a group become one method marked `[Theory]`,
one row each, with the values that differed as its parameters: `[InlineData]` where the
values can be attribute arguments, `[MemberData]` or `TheoryData` where they cannot.

- The body and the assertions are the group's, reading the parameters where the literals
  were. Nothing is asserted more weakly than before.
- The theory stands where the first member stood, keeps the members' tier, and is named
  for what every row checks.
- Every parameter is used by the test. Do not add one that only labels a row.
- A group with one member kept stays a `[Fact]`.
- Two groups in one class stay two theories.

**Leave the rest alone.** Do not fold tests the brief does not list, do not change a
helper or a fixture, and do not drop a row from a theory that was already a theory. A
private helper in the class that your change leaves with no caller is deleted.

**The report** holds one entry per group: the theory's name, each row kept with a few
words on what it checks that the others do not, and each member dropped with the row
that covers it and what in the code shows the difference is not looked at. Then the
totals: test methods and test cases before and after, by tier. It does not need to show
that everything else a dropped member could have noticed is covered.

"Why", "What to do with a class", the other sets, "Building the input" and "What a
replacement is" do not apply. "Limits" and "Delivery" apply. Of "Done means", the build,
the test suite and the format check apply, and this section's report replaces the counts
and the table it asks for.

The reviewer of a fifth-set task reads every dropped member at the parent commit, the row
named for it, and the code the reason cites; and for every group reads the folded theory
against its members at the parent commit. Return ChangesRequested only for a dropped
member whose input the subject's code treats differently from the row named for it (that
member comes back as a row), a kept row whose stated difference is only a name or a value
the code does not tell apart (that row goes), an assertion changed in folding, a listed
group left unfolded with no reason, a change to anything the brief does not list, or a
failing gate.

## The sixth set: one shared way to parse a whole file

On `main` at `e51cec7a1`, 82 test classes outside `Test/Mist.Tests/Helpers` hold 115
private methods, 1,581 lines, that do the same few things: build a `SourceText`, run it
through `Mist.Lexing.MistLexer` and `Mist.Parsing.MistParser`, and then return the result,
fail the test when there are errors, print the tree back, or return the tokens. Ten bodies
account for 70 of the 115, and one is copied 25 times. The owner cares most about one
concept being implemented in many places, and approved moving these onto one shared helper
on 2027-01-01. The scan and its list are under `spikes/architecture/audit/test-helpers/`
on this branch.

This set changes how the text reaches the lexer and the parser, and nothing else. What
each test parses, which entry point it goes through and what it asserts stay as they are.

**Add the shared entry points.** They go in `Test/Mist.Tests/Helpers/ParsedSyntax.cs`,
which is the one shared helper the testing rules name, beside the entry points it has:

- the parser stage's result for a whole file, with its diagnostics, for a test that
  expects errors;
- the compilation unit for a whole file, failing the test with the errors and the text
  when there is an error;
- a whole file printed back by `MistPrettyPrinter`.

The tokens of a text on the default channel, without the end-of-file token, go in one small
class beside it in the same folder, because tokens are not syntax nodes.

These run the same stage classes the private methods run, `Mist.Lexing.MistLexer` and
`Mist.Parsing.MistParser` through `ILexer` and `IParser`. They do not go through the rule
entry `ParsedSyntax.Parse` already has: the subject of most of these tests is those two
stages. Add as few methods as the callers need, and no two that do the same thing under
different names.

**Convert the callers.** In each class, replace every call to a private method of this
kind with the shared entry point that does the same thing, then delete the private method
and the lexer and parser fields only it used.

- A test that parsed a whole file still parses a whole file. Do not move a test onto
  `ParsedSyntax.Statement`, `Expression` or another fragment entry, and do not change its
  text or its assertions.
- A private method that does more than this (parses, then picks a node out of the tree or
  checks a round trip) keeps its own part and calls the shared entry point for the rest.
- Where two private methods differ in a way a test can see (a file name a test asserts
  on, failing on any diagnostic where another fails on errors only, answering nothing
  where another fails), keep the difference with a parameter or one more method, and say
  which. Where they differ only in how they report a failure, the shared one fails the
  test with the errors and the text.
- A test body that repeats the same lines inline is converted the same way.

**Leave alone** a test that hands the lexer or the parser object to other code (the
driver, a pipeline, a cache) or needs its own object for what it checks (its reuse across
calls, its timing); and `ProgramModelProbe.cs`, `StandardModelProbe.cs`,
`StdlibTestHelper.cs` and `VariadicsCompilerFixture.cs` under `Helpers`.

**The report** holds the shared entry points with their signatures; one line per class:
the private methods removed and the entry point each call now uses; each private method
kept, with the reason; and the number of classes outside `Helpers` that construct a lexer
or a parser, before and after. No test is added, removed or moved to another tier, so the
test counts by tier do not change.

"Why", "What to do with a class", the other sets and "What a replacement is" do not
apply. "Limits" and "Delivery" apply; where "Building the input" says not to add a second
text-to-syntax helper, this set extends the one that exists. Of "Done means", the build,
the test suite and the format check apply, and this section's report replaces the counts
and the table it asks for.

The reviewer of a sixth-set task reads every removed private method at the parent commit
against the shared entry point its calls now use. Return ChangesRequested only for a call
whose replacement differs in a way a test can see (other stages, another condition for
failing, a file name a test asserts on), a change to a test's text or assertions, two
shared entry points that do the same thing, a private copy kept with no reason, a change
to anything this section does not cover, or a failing gate.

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
binder's tests, and name it in the replacement table next to the tests that lean on it.

Write that binder test where no existing binder test already shows the fact. The hand-built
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

## What a replacement is

Each old test is replaced by one or more tests at a lower tier that check what it
checked: the same diagnostic at the same place, or its absence; the same chosen member;
the same resulting type or fact. A replacement that only checks "no error" where the old
test checked which rule spoke is weaker and does not count. Look first for a test that
already covers it; if one exists, name it instead of writing another.

Your report carries a replacement table, one line per old test: the test or tests that
now cover it, or "repeat of: <test>", or "kept as Tier 4: <reason>". A reader can pick
any old test and find its line.

That is the whole standard. An old test that bound a whole program also ran a large part
of the compiler on its way to the behaviour it was written for. It was not the test for
all of that, and this work does not try to show that nothing else it could have noticed
has changed.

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
- The full test suite passes: start it as `Test/AGENTS.md` Rule 0 says, with no filter, and
  do not end your turn before it has finished and you have read `summary.txt` and
  `failures.txt`.
- `dotnet format Mist.slnx --verify-no-changes` passes.
- The report gives, for your classes: Tier 4 cases before and after, cases by tier
  after, and the replacement table.
- Every handoff to review carries the whole replacement table, after rework too; a
  reviewer sees only your latest report. Put it in the report's evidence list, one entry
  per old test class, each under about 4,000 characters, not in the handoff output, which
  has a small size limit and accepts only the keys the workflow defines. Keep the handoff
  output to a few sentences: the commit range, the totals, and where the table is.

## For the reviewer

Review against this standard and nothing more.

- Pick old tests at random from every class, at least one in five, and read each at the
  parent commit. Check that the test or tests named for it in the replacement table check
  what the old test checked, with no assertion weaker than the old one.
- Check that each new test carries the tier that fits what it runs.
- Check that each Tier 4 case kept has a reason.
- Run the build, the full test suite and the format check on the checkpoint yourself.
- Do not change compiler conditions to look for anything else the old tests would have
  noticed. Do not ask for more tests than the table needs, and do not ask for tests to
  be removed.
- The workflow's handoff shows you the implementer's report first. That cannot be helped;
  say so, and read the old tests at the parent commit yourself.
- Return ChangesRequested only for a wrong or missing line in the replacement table, a
  weakened assertion, a wrong tier, a kept Tier 4 case with no reason, or a failing gate.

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
and this file, the brief wins on which classes and cases are yours, and "What a
replacement is" wins on everything else. A reviewer who finds such a gap returns
ChangesRequested with the one thing to change. Stop only when a repository rule cannot be
met without changing code outside your task; then say exactly which rule and which code.
