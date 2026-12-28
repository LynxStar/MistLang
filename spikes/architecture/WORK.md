# Acting on the survey: rules for every task

## Why this work

The owner read the survey and said, on 2026-12-28: "I don't actually care about the
number of tests, that was just a code smell. I do sincerely care about having a well
designed piece of software for the compiler." He then went away for the night and asked
for as much forward progress as can be made without him.

The survey (`SUMMARY.md` beside this file, and one report per area) found that the
compiler is not built from one-offs, and that it has one recurring weakness: **a stage
works out again something an earlier stage already knew and did not hand on.** Each task
here takes one or more of the survey's proposals and gives that answer one home.

Read `SUMMARY.md`, then the report and proposal numbers your task names. The reports give
the functions, files and lines. Read them from this branch without checking it out:

```sh
git fetch origin spike/architecture
git show origin/spike/architecture:spikes/architecture/SUMMARY.md
git show origin/spike/architecture:spikes/architecture/proofs.md
```

The reports were written at main `d7dee4689`. Main has moved since: the C# emitter's
folder is now `Source/Mist/Backends/CSharpTranspiler/Emitter` (it was `Staged`), and other
tasks from this list land while you work. Check every file and line against the code as
it is before you rely on it.

## How the work is judged

1. **One home for each concept.** The same question is not answered separately in several
   places, and no case is written for one shape of program, one type or one name.
2. **Data passed by good design.** No thread-static, thread-local, async-local or static
   state that changes. A field that one step sets for a later step to read is a smell;
   pass the value, or return it.
3. **A general mechanism or nothing.** If the proposal cannot be done as one mechanism
   that covers every case, do not approximate it with a list of cases. Do the part that
   is general, leave the rest as it was, and say in your report what a general mechanism
   would need.

The number of tests is not a goal. Do not delete a test to make a number smaller. A test
that exists only to check a copy you removed goes with the copy. The answer is then
tested once, where it is produced, and each reader keeps the tests of its own decision.

## Size and order

A task here is large. Deliver it in steps when that helps: each push leaves main meeting
"What must not change" and passing the build, the format check and the tests. If your task
names a correction, make it first, prove it, and push it before the restructuring.

Other tasks give other answers a home at the same time, some in the same folders. Before
you add a description of something, read main for one that already exists and extend it.
When a rebase conflicts with another task's change, keep the intent of both. Never drop
another task's work. If the two of you built two homes for one answer, keep one, move the
other's readers onto it, and say so in your report.

## Layers

The front end does not name a backend. No file under `Source/Mist/ProgramModel` or
`Source/Mist/ProgramAnalysis` names the namespace `Mist.Backends`. What the front end
needs to know about the target language comes through a contract under
`Source/Mist/ProgramModel/Contracts` (`IEmittedConversions` is the existing one), which
the backend implements and the model carries. Analysis never calls the emitter.

## What must not change

- **What rules decide.** Every rule decides the same on every input, except the wrong
  answers your task names. If moving a reader onto the shared answer would change any
  other decision, leave that reader as it is and list it with the input that would differ.
- **What valid programs print.** `samples/AllFeaturesV2` prints
  `samples/__baselines__/AllFeaturesV2.out`; never edit that file. Every sample, and every
  program under `spikes/backend/staged/programs`, `spikes/backend/staged/facts/programs`
  and `spikes/architecture/programs`, gives the same exit status, stdout and stderr,
  except the programs your task's corrections name.
- **The text of every diagnostic,** unless your task says otherwise.
- **The owner's documents.** Do not edit `AGENTS.md` files, the skills under `.claude`,
  the book, or anything under `specs`, except a path or type name that your change makes
  stale. List every such line.
- **Storm.** Nothing under `Source/Storm.SourceGenerator` changes.

## Questions

The owner is away. Do not stop to ask.

- What your brief, the survey or the specs settle, decide and note in one line.
- If something needs the owner (the specs do not say what the language should do), do
  not choose for him and do not wait. Leave that one part as the code has it today, finish
  everything that does not depend on it, and write the question under "For the owner" in
  your report, with the spec text on either side and a small program that shows it.

## Proof

- Tests follow the tier rules in the root `AGENTS.md` and
  `.claude/skills/testing-philosophy/SKILL.md`: tier from the stage that owns the
  decision, inputs built by hand, each new test declares its tier. No new test compiles a
  program.
- A correction is shown by the smallest Mist program for it, added under
  `spikes/architecture/programs/<Name>/`, with what the compiler did before and after.
- Before and after, run every sample and every program in the folders named above with
  the built CLI and compare exit status, stdout and stderr.

## Done means

- The proposals your task names are done as "How the work is judged" says, or your report
  says which part was left and why.
- Nothing under "What must not change" changed.
- No thread-static, thread-local or async-local field exists in checked-in source under
  `Source/Mist`. Your report lists every field or settable property you added that is
  assigned outside its declaration or constructor, with its one writer. The expected
  list is empty.
- `dotnet build Mist.slnx` has zero warnings, `dotnet format Mist.slnx --verify-no-changes`
  is clean, and `dotnet test Mist.slnx` passes.
- Your report is on main as `spikes/architecture/notes/<key>.md`, with the key your task
  gives. It says: what had several homes and has one now, with counts before and after;
  each reader and what it reads now; each correction with its program, before and after;
  what was left and why; tests removed and added by tier; the list of fields; and "For
  the owner", which may be empty.

## Delivery

Work in your isolated worktree on a branch cut from `origin/main`. Other tasks from this
list push to main while you work. When your checks pass: fetch; if `origin/main` moved,
rebase onto it and run the build and the tests again; then push your commits to main as a
fast-forward (`git push origin HEAD:main`), and repeat if the push is refused. Never
force-push. Never open a pull request. Never push to any other branch or repository.

Do not create, change or close Carbonek tasks.

Use a .NET 10 SDK. On macOS, run builds, tests and program runs at background priority
with `taskpolicy -a`. Run the full test suite in the foreground, or start it in the
background and wait for it in the same turn.

Your final report to Carbonek gives the head of main after your push, what now has one
home, and anything under "For the owner".
