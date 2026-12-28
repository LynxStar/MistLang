# Folding spike programs into samples: method

Every sample task in this set reads this file first, then all of `samples/AGENTS.md`, then
its own brief.

## Why

The owner decided on 2026-12-28 to expand the samples so that valid behaviour now shown only
by small programs under `spikes/` is exercised by `samples/AllFeaturesV2`. Two audits sorted
those programs and planned where each belongs:

- `spikes/architecture/audit/audit-programs-staged.md`, section "Sample plan" (programs
  under `spikes/backend/staged/programs`);
- `spikes/architecture/audit/audit-programs-architecture.md`, section "Counts and sample
  plan" (programs under `spikes/architecture/programs` and `spikes/backend/staged/facts`).

Each task owns a list of destination samples. For each destination, the plan's row or entry
says what the output should distinguish and names the member programs; the inventory tables
in the same report say what each member observes.

## What to build

- One coherent new section per destination sample, not a copy of each program. Carry over
  every distinct observation the member programs make.
- Add the new lines to `samples/__baselines__/AllFeaturesV2.out` in that sample's own place,
  and extend the sample's row in the provenance table of `samples/AGENTS.md`, adding a row
  where a sample has none.
- Follow any note the audit gives for a member program (for example, replace a huge
  allocation with a deterministic failing initializer; restore a changed culture).
- If a member's behaviour cannot be shown inside a sample (it needs a process exit code, or
  a failure nothing handles), leave it out and say so in the report. Do not bend a sample to
  fit it.

## What Rule 6 asks of you

Your report carries a banking statement: every line added to the baseline, the source that
prints it, why the program prints that, and what the compiler did with that source before
the change that made it work. Work each expected line out from the program first; the run is
the check.

- Where a note under `spikes/` names the change that made a member program work, build the
  compiler at the commit before it, once, and record what each new line's source did there.
- Where no earlier compiler on `main` lacks the behaviour, say so for that line. Say plainly
  what the line would catch if the behaviour broke; a line that could not fail is left out.

Prefer adding. If an existing banked line, an existing line of a sample or the orchestrator's
existing entries would have to change, Rule 6 says what you owe for it: the old line, the new
line, why the old one was wrong or which decision retired it, and why the new one is right.

## What the first batch taught

- **Run the full test suite, not only the samples.** `tools/test-ledger/run.sh` with no
  filter, in the foreground. The first batch ran only the Tier 6 test, and two checks in
  `Test/Mist.Tests/Integration/SpecProofCodeMatchesSampleTest.cs` failed on `main`.
- **A spec may quote the sample.** That test holds every `#### Proof Code` block in `specs/`
  to its sample, verbatim, and every `**Expected output:**` block to a slice of the baseline.
  Put new sample lines outside a quoted block where you can. Where you cannot, mirror the
  quoted proof code and expected output in the spec in the same change, and nothing else in
  the spec; list that under the banking statement as a mirrored quote.
- **The generated programs may ask for a .NET runtime the host lacks.** Earlier workers set
  `DOTNET_ROLL_FORWARD=Major`; say in the report which runtime your runs used.

## Limits

- Do not delete or edit anything under `spikes/`.
- Do not change the compiler. If a sample exposes a defect, stop adding that observation,
  describe the defect in the report with the smallest program that shows it, and finish the
  rest.
- Do not change any test.
- Samples build with zero warnings and zero informational diagnostics (Rule 5).
- Touch only your own destination samples, the baseline, the provenance table and, for a
  mirrored quote, the spec that quotes your sample. Other tasks hold the other samples.

## For the reviewer

Your duty is the "Review it" part of Rule 6. Try to show the change is not a net gain, and
pass it only if you cannot.

- Work out each expected line from the program yourself, before you read the captured
  output. The workflow's handoff shows you the implementer's banking statement first; that
  cannot be helped and is not a reason to stop. Say in your review that it was disclosed, do
  not take its reasons as your derivation, and decide on the merits.
- Run the full test suite on the checkpoint yourself and report the totals. Do not reuse the
  implementer's run.
- Check that removing exactly the listed lines from the baseline gives back the parent
  baseline, and that every difference under `samples/` and `specs/` is in the statement.
- For each added line, say what breaking the behaviour would do to it. Return
  ChangesRequested for a line that could not fail, for anything the statement does not list
  or justify, and for a failing test.

## Delivery

The run follows the project workflow: the implementer commits locally and does not push; the
checkpoint goes to review; delivery to `main` happens only after review passes, as a
fast-forward after rebasing onto the newest `origin/main` and running the build and the full
test suite again. Other sample tasks add to the same baseline file and the same provenance
table in other places: keep both sides when rebasing. Never force-push, never open a pull
request, never push to another branch or repository. Do not create, change or close Carbonek
tasks. Do not stop to ask a question: make the call a careful engineer would make and list
it in the report under "For the owner".
