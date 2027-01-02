# Contextual index trials

[Design](../design.md) and [requirements](../requirements.md) apply to the single argument
path from `IndexBinder.BindElement` through `IndexTarget.Bind` and the owned receiver
reselection through `IndexTarget.Reselect`. Indexability owns overload selection.
Ranges and indices requirements 8–10 preserve positional Index and Range readings.
Switch arms and flags literals take their context from the chosen reading.

## Contract before translation

Neither owned source file declares a source out parameter, an iterator or a record copy.
The local selection callbacks borrow the enclosing binding for one synchronous call.
The walker and destination enumerations are external iterators. Keep them lazy and
stop at the first destination that needs an extra conversion.

| Source | Mist contract | Ownership, equality, failure and cost |
|---|---|---|
| Bind and positional readings | `IndexTrials.Bind(IIndexSite site)` | One site per argument borrows syntax, receiver, contexts and the original entities. Tuple deferral and flags isolation precede sole parameter lookup. Compare the enclosing type by reference. A known false skips speculation. A successful new positional trial lends only its readings to the real binding. |
| Trial, BindTrial and Select | Site operations invoked by Bind and TryEach | Each attempt owns a nested scope and its pending reports. Failed and previously failed values cannot win. Retry requests still reach the caller. No trial is applied. Inspect the taken parameter and implicit conversion before walking destinations, then probe the sole alternative only if needed. |
| TryEachIndexer, TryReadingFlags and Choose | `IndexTrials.TryEach(IIndexSite site)` | Try untargeted then enclosing before reachable deferred selection. Withhold flags first. A missing constructor with arguments excludes a candidate. Retry only on demand, retaining the previous evidence if the retry fails. A flags probe can fall back to declared indexers. |
| Tried record and Reselect | Site retains deferred expression, choice, parameter and flags mode for one access. Mist chooses the reselection mode. | One immutable carrier per accepted deferred trial. Original references, never compared or copied. Keep the C# signature while the choice and expression are compiler entities. |
| Reading record struct | `IndexReading(ExpressionNode index, IMistType target, bool stands)` | Inline value, borrowed keys compared by reference individually. No structural lookup. |
| IndexReadings | `Made(index,target,stands)`, `bool? Known(index,target)`, `Fork(replay)`, `Replaying(trial)`, `Absorb(child,replay)` | Construction only. Append in encounter order unless disabled. Snapshot the trial at replay, sharing the destination list. Fork with a fresh list and an independent cursor. Only replaying absorption advances the parent. Mismatch discards the remaining answers. Missing differs from false. |

For an unchosen argument keep ambiguity distinct from an actual no-match. Only a
switch needs the selected parameter after a standalone reading. Trial failure leaves
diagnostics and anchors to the final bind.

## Bridge removal

Remove `IndexTrials.ProgramModelSeed.cs` and `IndexReadings.ProgramModelSeed.cs` when
the default bootstrap consumes the Mist library. Remove the ordinary `Expressions/IndexTarget.cs`
adapter when the expression and choice entities, binding scopes, flags operations,
conversion walker and IndexBinder caller are available directly in Mist.

## Allocation probe

On Darwin arm64, .NET 10, a Release harness invokes the Debug Tier 2 nested
index test via a cached delegate. Mean thread allocation over 50 calls after
10 warmups includes fixture setup, parsing, binding and assertions. At depths
1, 6 and 12 the original implementation allocated 85,079, 446,779 and
1,207,171 bytes per call respectively.

The same probe with the seed twins allocated 85,215, 446,635 and 1,204,579 bytes.
The site and successful probes add small objects. Replay copies a list of inline
readings once per successful positional trial instead of allocating immutable queue
nodes. Fork shares the snapshot with an independent cursor in constant space.
The number of positional probes is linear on this path, though each successful
trial can still replay a suffix of the nested input.

## Proof

`IndexTrialsTests` checks destination eligibility directly and counts probes on
both accepted and refused nested readings. `IndexReadingsTests` checks FIFO and
reference mismatch. `BindingAttemptTests` exercises commit and rejection.
`ContextualExpressionIndexContractTests` runs the actual binder through depth 12
and checks type identity, source diagnostics and isolated scope. Flags and member
selection remain covered by `FlagsLiteralBindingTests` and `IndexerSelectionTests`.
