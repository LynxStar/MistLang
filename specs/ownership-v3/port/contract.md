# Contract for every ownership-v3 port task

Read `README.md` in this folder first, then this file, then your task.

## Rules

1. **One check.** Ownership inside a body is judged by the one check in
   `Source/Mist/ProgramAnalysis/Ownership/`. No port adds an analyzer or a rule file that judges
   a use of an owned value in a body, and no port brings an old body rule across. If your task
   seems to need one, stop and report.
2. **Nothing reads another member's body.** A called member reaches any rule as its declaration
   or its signature. A member proves facts from its own body only.
3. **Port what your task names, and nothing that reads an old judgment.** A member that reads
   `LocalOwnership`, an instance member of `ThisTiers`, `OwnershipFlow`, `HandOuts`,
   `FreshLeaves`, `FlowGraphs.Shared.Reads`, a `CloneExpression`'s pending fields or
   `TupleDeconstructionStatement.LeaseSplit` stays behind unless your task says which answer of
   the new check replaces it. Leave such a member out and say so. Never stub something to make a
   file compile.
4. **Never weaken a port, and never silence a rule.** Do not change what a ported rule decides so
   that a test or a sample passes. Do not make one rule stay quiet so that another can report:
   two correct reports of one mistake are acceptable, a missing report is not.
5. **Do not touch** `Source/Mist/ProgramAnalysis/Ownership/`, the old ownership rule files
   (`Rules/OwnershipFlow*.cs`, `Rules/OwnershipAnalyzer.cs`, `Rules/TierAnalyzer.cs`,
   `Rules/OwnedDestinations.cs`, `LocalOwnership*.cs`, `ThisTiers*.cs`), `samples/`, the baseline
   or `book/`, unless your task names the file.
6. **Tests.** Follow the root `AGENTS.md` "Tests" section. Port the tests that go with what you
   port, each checked against the testing philosophy before you keep it: a test that calls
   `CompilerDriver` or compiles a program is Tier 4 or above and is not a helper's or a rule's
   test. Every new or ported test carries `[Trait("Tier", "N")]`. No generated programs.
7. **Repository rules.** Zero warnings. `dotnet format Mist.slnx --verify-no-changes` clean. At
   most one comment added per file, usually none, and no history in comments: this binds ported
   files too, so port a comment only where it earns its place. No final newline in files under
   `Source/` or `Test/`. Files stay under about 700 lines: put new emission or new rules in a
   file of their own, as the old branch did.
8. **A diagnostic's text is frozen by tests** and listed in the book's catalogue. Change one only
   where your task says so, update the tables the tests name, and regenerate nothing by hand that
   a generator owns (`book/AGENTS.md`).

## One commit for each item, each tried against the samples

Your task lists its items in order. Make ONE commit for each, so that each can be kept or left
out alone. After EACH commit:

```bash
dotnet build Mist.slnx
```

```bash
dotnet run --project Source/Mist.CLI --no-build -- run samples/AllFeaturesV2 --quiet > TestResults/ov3-trial.out 2> TestResults/ov3-trial.err
```

```bash
diff TestResults/ov3-trial.out samples/__baselines__/AllFeaturesV2.out
```

and the tests of what you touched. Run every command from your own worktree's root, and keep the
trial's output under its `TestResults/` (create the folder; git ignores it): other sessions share
the host, so nothing of yours goes in a shared temporary folder.

- If the output is identical and the sample compiles: say so for that commit.
- If the sample no longer compiles, or its output differs: do NOT edit a sample, do NOT touch the
  baseline, and do NOT change the port to make the difference go away. Record the exact
  diagnostic or differing lines, the sample file and line behind each, and the requirement of
  `specs/ownership-v3/requirements.md` (or of the spec your task cites) that forces it. Leave the
  commit in place and go on to the next item. The coordinator decides which commits land when.
- Standard is compiled with every program: a new refusal in `Source/Standard` shows as a compile
  error of every sample, and is recorded the same way.

A red sample is an expected and acceptable result of a port task. A weakened port is not.

Do not run the whole test suite unless your task asks: run the tests of what you touched, with
`dotnet test Test/Mist.Tests/Mist.Tests.csproj --filter "..."`. Where your task does ask for the
suite, run it through `tools/test-ledger/run.sh` as `Test/AGENTS.md` says.

## Your report

In the completion report's evidence, for each commit: its sha; what was ported; what was left out
and why, member by member; the tests and their tiers; and the sample result (identical, or the
exact difference with its cause). Then: every existing reader whose answer changes, found by
reading callers; every member left out because it needs an answer of the new check, with the
answer it needs; and anything outside your task that looks wrong, not fixed.
