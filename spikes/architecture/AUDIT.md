# Test and sample audit: method

Every audit task in this set reads this file first. Each task is read-only: it delivers
one report and changes nothing else. No test is moved, relabelled or deleted, and no
sample, baseline line or spike program is touched.

## Why

After every test declared its tier, 2,143 cases turned out to be Tier 4: they run earlier
stages to build their input. The pyramid allows a handful per boundary. The owner,
2026-12-28:

> I'm skeptical we need 2k more tier 4 tests, that actually parsing source code was the
> right way to validate the compiler works.

He suspects three causes:

1. "There is a need to validate a certain block of code ultimately does something but the
   ban on altering the samples lead the agent to embedding minisamples in code instead."
2. "There was no good way to exercise the code under test so it used the entry the compiler
   as a mechanism of routing code to it. If so the thing being tested is poorly designed
   and should be refactored."
3. "The test doesn't know what it's trying to prove/validate/ensure it is enforcing."

And on samples: "The goal of the samples was to be a working set of code that exercise
much of the full language and could easily be run once as a tier 6 test ... Samples are
good for proving valid code, not invalid code."

## What he has already ruled (2026-12-28)

- **Lexing and parsing are one module.** A parser test that lexes its own literal string
  and checks the tree is a functional test (Tier 2), not an integration test.
- **Samples get expanded** to cover valid behaviour they do not exercise today. A refusal
  is never a sample; it is proven on the rule that reports it, at Tier 1 or 2.
- **Tests are pushed down one class at a time.** The decision is extracted into a function
  that takes only its inputs, a table over that function replaces the source-driven cases,
  and two to five source-driven cases stay per class as the check on the seam.
- **The target is about 100 Tier 4 cases in total.**

The rules these rest on are `## Tests` in the root `AGENTS.md`, `Test/AGENTS.md`,
`.claude/skills/testing-philosophy/SKILL.md` and `samples/AGENTS.md`.

## Auditing tests

The unit is the test class, not the case. For every class in your area that carries
`[Trait("Tier", "4")]`, on the class or on a method, record:

- **Goal.** One sentence, in the test's own terms: what would be wrong with the compiler
  if this class failed. If you cannot write that sentence from the code, say so.
- **Cases.** Facts, theory rows and property iterations.
- **Input.** The chain it runs to build its input (lexer, parser, binder, rules, emitter,
  the C# compiler, a process), and the helper or base class it goes through.
- **Bucket.** Exactly one:

| Bucket | The class... | Also record |
|---|---|---|
| Module | lexes a literal string, parses it, checks the tree, and goes no further | nothing more; it is Tier 2 under the ruling |
| Seam | proves that two stages agree on something neither can prove alone | the two stages, and how many of its cases the seam needs |
| Function exists | proves one stage's decision, and a function that takes only that decision's inputs exists today | the function, by file and line; what the rows of a table over it would be |
| No function | proves one stage's decision, but the decision can only be reached by building a whole program | where the decision is made now, by file and line; the function that should exist: its inputs and its result |
| Valid behaviour | compiles a program and checks what it prints or what C# comes out | the feature, and the sample that already exercises it, or "none" |
| Unclear | has no goal you can state, or repeats another class | the class it repeats, or why no goal can be stated |

A class whose cases fall in two buckets is recorded once per bucket with its cases split.
Flag any class that generates programs or runs a property over many iterations.

The report ends with:

- classes and cases per bucket;
- every shared helper or base class, with the classes and cases behind it;
- the "No function" list ranked by cases, because that is the design work;
- for "Seam", the boundaries you found and the cases you would keep for each.

## Auditing programs

The unit is the program. For every program in your folders, record:

- whether it runs and prints, or is refused, and with which diagnostic (build a library
  with `mist build`; `mist run` only reports that it has no entry point);
- the feature it is about;
- **if it runs:** the sample that already prints this behaviour, citing the sample file and
  the line, or that nothing in `samples/` does;
- **if it is refused:** the Tier 1 or 2 test on the rule that reports it, by name, or that
  there is none;
- **if it only compares before and after and shows nothing a sample or test lacks:** say so.

The report ends with:

- counts: already covered, new valid behaviour, refusals with a test, refusals without one,
  nothing new;
- a plan for the samples: the new valid behaviour grouped by feature, each group naming the
  existing sample it belongs in or a new sample, with its member programs. One sample per
  feature, not one per program;
- the refusals that have no test on their rule.

Do not write sample code or baseline lines. This task plans; it does not bank.

## Report

One file, `spikes/architecture/audit/<your key>.md`, in plain language a reader can follow
without having read the code. Name the commit of `main` you audited. Separate what you ran
from what you only read. Under "For the owner", list anything only he can decide.

Deliver it as one commit that adds that file, pushed to `main` as a fast-forward
(`git push origin HEAD:main`) after rebasing onto the newest `origin/main`. Other audit
tasks push their own reports while you work. Never force-push, never open a pull request,
never push to another branch or repository. Do not create, change or close Carbonek tasks.
Do not stop to ask a question: make the call a careful engineer would make and list it
under "For the owner".
