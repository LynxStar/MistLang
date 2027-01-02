# Contextual trial admission

Argument, postfix, constructor and index binding ask whether a deferred expression works for a
candidate slot. The same search can retry while admitting an earlier failure to avoid a cascade.
This is the applicability check from method-overloading and target-typed-new §3.4, with
array-literals element inference and flags-enums §3 second-choice rules.

## Contract

| Source in `Construction/Binding/Expressions/ContextualExpressionTrials.cs` | Mist signature and lifetime | Equality, failures and order |
|---|---|---|
| `Try`, `Fits` and the admitting view | `ContextualTrialAdmission(IContextualTrialFacts facts)`, `bool Fits(IFailureValue expression, IMistType target, bool admitEarlier)` | One dictionary per search. Default tuple equality preserves the deferred object's identity (even for shared syntax) and the target's existing equality. Both views share outcomes. Only the admitting view accepts FailedEarlier. Reopening that view returns itself. |
| `ctx.Attempt` | `ContextualAttempt Attempt(IFailureValue expression, IMistType target)` | A short-lived value holds the borrowed bound expression and error bit. Bind under the pushed target in a fork, restore on exit and never apply its diagnostics or records. Preserve retry requests and anchors. A new error refuses before checking prior failure. Only cache a completed decision. |
| `AcceptsElements` and local `accepts` | `bool AcceptsElements(IReadOnlyList<IFailureValue> elements)` | For a nonempty array require waiting syntax and no foreign element under second choice. Walk borrowed lists depth first, stopping at the first refused construction. Then check foreign elements under second choice or switch, construction and finally implicit conversion to the trial target. |
| `AcceptsConstruction`, `Converts` | `bool AcceptsConstruction(IFailureValue value)`, `bool Converts(IFailureValue argument, IMistType target)` | Reject explicit errors. Only a selected constructor with a form requires paired arguments. Compare counts before indexing, including expanded forms. Recurse before trying implicit, constant and tuple conversions in order. No element or argument copies. |

There are no source out parameters, iterator methods or record copies. The seed uses CLR
TryGetValue. Mist uses ContainsKey then the indexer (two probes on hits) because the imported
out slot for an enum is optional. CallForm and ArgumentMatch are existing record structs read in place through
facts. Indexed iteration replaces recursive All without materializing lists. Mutable state ends
with the search. The finished model contains neither the cache nor the fork.

## Bridges

* Remove `Construction/Binding/ContextualTrialAdmission.ProgramModelSeed.cs` once
  bootstrap always compiles `Construction/Binding/ContextualTrialAdmission.mist`.
* Remove the ordinary `ContextualExpressionTrials.cs` facade and its facts boundary when Mist owns
  the binding context, concrete expressions, call forms and conversion services. Until then it
  adapts the internal trial interface and scopes BindAgainst for direct callers too.

## Cost and proof

A Release harness on arm64 .NET 10 over Debug assemblies calls the real Fits on `new(1)`
against a hand-built class taking Int32. After 1,000 warmups, 10,000 calls per case measured
with GetAllocatedBytesForCurrentThread gave these rounded bytes per call.

| Build | Cached fit | Cached fit including opening a view | Fresh search and binding |
|---|---:|---:|---:|
| Before the port | 32 | 56 | 11,896 |
| Seed | 0 | 24 | 11,896–11,960 |
| Mist | 48 | 72 | 11,840 |

Keeping the binding callback on the miss path avoids allocating its closure on a hit. The
Mist compiler emits object.Equals for the outcome comparison, boxing both enum operands.
These figures cover a successful fit, which needs only one comparison. A fresh search includes
the admission object. Indexed traversal adds no lists or per-element wrappers.

`ContextualTrialAdmissionTests` (Tier 1) checks the selected assembly, key reuse, failure
precedence and short-circuit order with supplied facts. `ContextualExpressionTrialsDecisionTests`
(Tier 2) exercises both views in the binder, including discarded diagnostics, restored target
state, nested constructors and expanded inputs. The contextual argument, index and lookup
tests exercise the surrounding consumers.
