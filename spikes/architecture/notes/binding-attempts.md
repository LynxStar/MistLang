# Binding attempts

Seven expression binders used to arrange their own trials. There were
13 calls into two model helpers, three scope snapshots across extension
and index selection, and three actions combined by the extension binder.
There is now one result, `BindingAttempt<T>`, and one `Apply` operation.
The model helpers, scope snapshots and combined actions have no callers
and are gone.

## What the result carries

A child `BindingContext` inherits the target, operand, write and callable
context. Its facts read through to the parent and record only changes.
`BodyScope.Changes` keeps scope identity stable for lookups and fact keys.
A read shares the enclosing contents. The first write copies them, keeping
the exact local and function objects. Invalidation and alias rebinding
can reach enclosing scopes, where the effects of separate arguments
must accumulate.

The builder and its resolvers share the model and the diagnostic bag.
During a trial they write into a child `BindingRecords` and a withheld
sequence of diagnostics. The seven registries travel together. A nested
winner contributes to the enclosing attempt, so dropping that attempt
drops the inner reports and records too. Applying twice or outside the
parent binding is an error. Exceptions unwind the active collections.

The interner shares canonical types. It tracks captures per attempt, and
a type depending on a pending capture keeps its place in first-use order
until the enclosing tree is retained. This also handles a type first
interned by a losing probe. Newtype discovery uses an isolated interner
with the same ambient conversion rules.

A request for flags or enum numbers is evidence for retrying the whole
choice, even if the candidate loses. The child returns those requests
separately. A nested lambda cache hit relays them again. Extension and
lambda caches share answers across trials. Index replay uses a private
cursor and the positional trial supplies the sequence directly. There
is no last-trial field. Only the chosen binding advances an inherited
cursor or contributes its own readings.

## Readers

| Reader | Decision and retained effects |
| --- | --- |
| `ExtensionFallback` and `PostfixBinder` | Try the specific group first, then widen if necessary. Keep the first failure if both fail. Retry with enum numbers only at the outer choice. Apply the deciding attempt once. A cache hit binds the selected group in the current scope. |
| `IndexBinder` | Apply the element attempt unless an enum request and a failure require a fresh binding. |
| `IndexTarget` | Inspect trial failures and types in a nested scope. Replay the positional trial's readings only when that interpretation stands. |
| `LambdaTrials` and `LambdaReadings` | Read stated parameter types, trial results, failures and retry requests. Nested meetings reuse the answer. The final lambda binds in its actual context. |
| `ContextualExpressionTrials` | Distinguish a diagnostic from a prior failure before judging the target. Cache only the outcome. |
| `FlagsBinder`, `AttributeFlags` and `FlagsConstruction` | Inspect natural values and failures. The array-first probe withholds flags. The alternative constructor binding can be applied directly if chosen. |
| `TypeParameterConstruction` | Cache the attempted argument with the conversion evidence for each target. Apply the selected conversion without repeating the bind or reporting the original argument again. |
| `ParenthesizedValue` and `PatternBinder` | Probe whether a name denotes a type or a nested enum member. Bind the actual use separately. |
| `PatternBinder.Refinements` | Retain the predicate tree and its identities. Its declaration owns the reports and records. |
| `ScopeResolver.NameLookup` | Use argument types only for the ambiguity message. The active probe identifies recursive requests. |
| `NewtypeSourceDeclarations` | Keep discovery's declaration information while isolating placeholder types. |
| `StorageWriteRoots` | Read roots without publishing trial diagnostics, captures or registrations. Temporary installation of unfinished member bodies belongs to the separate detached-body proposal in model change 6. |

Local target pushes, diagnostic-only deferrals and construct-specific
retry precedence stay with their owners. No language correction was
requested. No owner documents, Storm files or sample baselines changed.

## Trial inventory

Before on `39609d4e2`, sorted for comparison, the command
`rg -n 'ProgramModel\.(Discarding|Attempting)\(' Source/Mist/ProgramModel`
returned 13 lines.

```text
Source/Mist/ProgramModel/Construction/Binding/Expressions/ContextualExpressionTrials.cs:24:            var trial = context.Diagnostics.Withhold(() => bound = context.ProgramModel.Discarding(
Source/Mist/ProgramModel/Construction/Binding/Expressions/ExtensionFallback.cs:81:                context.ProgramModel.Attempting(() => ctx.IndexReadings.Attempting(() => bind(candidates))));
Source/Mist/ProgramModel/Construction/Binding/Expressions/FlagsBinder.cs:385:            var withheld = context.Diagnostics.Withhold(() => bound = context.ProgramModel.Discarding(bind));
Source/Mist/ProgramModel/Construction/Binding/Expressions/IndexBinder.cs:37:        var reported = context.Diagnostics.Withhold(() => ((bound, wantsEnums), keepRecords) = context.ProgramModel.Attempting(
Source/Mist/ProgramModel/Construction/Binding/Expressions/IndexTarget.cs:227:                var trial = context.Diagnostics.Withhold(() => bound = context.ProgramModel.Discarding(
Source/Mist/ProgramModel/Construction/Binding/Expressions/LambdaTrials.cs:229:        var withheld = context.Diagnostics.Withhold(() => bound = context.ProgramModel.Discarding(trial));
Source/Mist/ProgramModel/Construction/Binding/Expressions/ParenthesizedValue.cs:61:        context.Diagnostics.Withhold(() => resolved = context.ProgramModel.Discarding(
Source/Mist/ProgramModel/Construction/Binding/Expressions/PatternBinder.Refinements.cs:56:        context.Diagnostics.Withhold(() => own = context.ProgramModel.Discarding(() => Predicate(refined.Declaration, again, context), keepsTree: true)).Discard();
Source/Mist/ProgramModel/Construction/Binding/Expressions/PatternBinder.cs:305:        context.Diagnostics.Withhold(() => variant = context.ProgramModel.Discarding(() => declared(closing(new SlotValueBinder(ctx, context))))).Discard();
Source/Mist/ProgramModel/Construction/Binding/Expressions/TypeParameterConstruction.cs:228:        var withheld = context.Diagnostics.Withhold(() => bound = keep ? bind() : context.ProgramModel.Discarding(bind));
Source/Mist/ProgramModel/Construction/Binding/StorageWrites/StorageWriteRoots.cs:32:        context.Diagnostics.Withhold(() => context.ProgramModel.Discarding(() =>
Source/Mist/ProgramModel/Construction/Resolution/ScopeResolver.NameLookup.cs:198:            context.Diagnostics.Withhold(() => arguments = context.ProgramModel.Discarding(() =>
Source/Mist/ProgramModel/Construction/Types/NewtypeSourceDeclarations.cs:33:        context.ProgramModel.Discarding(() => context.Diagnostics.Withhold(discover), isolateTypes: true).Discard();
```

After the change, `rg -n 'ProgramModel\.(Discarding|Attempting)\(' Source/Mist/ProgramModel`
returns no matches (exit 1). The concurrent ambient conversion change
moved the former flags call from line 385 to 384 on the rebased base.

## Tests and state

Five new Tier 2 cases cover chosen symbol and fact identity, nested
diagnostic order and one-time registration, independent writes to an
enclosing scope, a rejected attempt's replay cursor and nested capture
visibility in interning order. The seven capture cases now run at Tier 2
because they exercise the attempt and interner together. The existing
nested lambda test checks both kinds of retry request on reuse. The index
reading and decimal fact fixtures use the new inputs at their existing
tiers. No tests were deleted. No new tests at other tiers.

No added field or settable property is assigned after initialization.
`ProbeOwner` is init-only. The existing index replay cursor now holds
an immutable queue. The sole `ThreadStatic|ThreadLocal|AsyncLocal` source
match names the emitted type in `TreeBuilder.Contexts.cs`. No compiler
field uses any of them.

## Verification

The built CLI's `run --quiet` results matched byte for byte on both
streams, with identical exit status for all 470 projects.

| Projects | Count | Exit status distribution on both builds |
| --- | ---: | --- |
| Samples | 125 | 118 succeeded, 3 libraries reported MIST0450 and 4 projects without a standalone entry point reported MIST0108 |
| Staged programs | 293 | 250 exited 0, 41 exited 1, one exited 7 and one exited 134 |
| Staged fact programs | 39 | 14 exited 0 and 25 exited 1 |
| Architecture probes | 13 | 5 exited 0 and 8 exited 1 |

The first 466 comparisons used `39609d4e2` and `7a708cac7`. Three
manifest probes added during the work used `0ce2efc5c` for the before
build. The abstract indexer probe used `09ea1682b` and `b7a8fc65e`.
All 13 architecture probes were checked again on the latter binder
build. The unrelated parser correction on main is present on both sides
of the abstract indexer comparison.

Both `AllFeaturesV2` runs matched the checked-in 112,314-byte baseline.
All three libraries also built successfully with empty stdout and stderr.
Both `mist test` runs on `Testing` passed five cases. The restore time
was the only difference in test runner output (85 ms and 91 ms).

## For the owner

None.
