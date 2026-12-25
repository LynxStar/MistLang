# Result foundation

This demo exercises target-directed construction, explicit projections and
closed factories, same-type and void alternatives, optional successes, nested
Results, correlated inspection, error unions, explicit error mapping, direct
error return destinations, lambdas, local functions and async Result returns.
Counters expose evaluation count and skipped continuation work. Context output
exposes restoration across propagation. Resource IDs expose ownership transfers
and exactly one drop per acquired token, including fresh and nested carriers
and owned error returns. Fresh and named tokens reach an `owned Result<Token>`
through `AsSuccess()`. A stored projection is converted and its token moved out,
converted and left in its Result, and left unconverted. The `Payloads` section binds an optional or union
payload whole, tests a pattern naming the Result's own type, mixes a payload arm
with a whole-Result arm over one evaluation, and moves an `owned Result<Token>`
through the default-error shorthand. It also moves and lends a token out of a
fresh Result, misses on a fresh failure, binds an optional payload whole where
the error flattens into it, and names the whole Result through a type alias, bare or namespace-qualified.

The `Composition` section runs the features together: `Exception.Catch`, division, optional
access and `!` in one method, with a context and an owned token that must be restored and
released on success and on each failure. It prints operand order for a late and an early exit,
the cleanup of a cancelled async read, and every form of acknowledgement: `_ =`, a conditional
call, an unread local, a stored and an overwritten Result, a discarded owned payload, and a
discarded task beside a discarded awaited outcome.

The output banked in `AllFeaturesV2` is **V2-ONLY**: this feature is implemented
by the standard pipeline after the classic compiler's retirement. The lines
are captured from this demo and checked against its branches, counters, context
scopes and token IDs. Refusals are covered by the direct construction, binding,
analysis, flow and lowering tests under `Test/Mist.Tests`.
