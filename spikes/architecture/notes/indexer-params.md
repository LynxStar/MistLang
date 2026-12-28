# Indexer arguments and the selected call form

MIST-4725 applies the owner's ruling to reads, writes and read-modify-write
operations. Variadics Requirement 13 supplies the method convention. The
grammar still requires a first expression between the brackets. A fixed
leading argument can be followed by zero collected arguments.

## One decision

Three places supplied a destination for a written index at `5822dbcaa`.
`CallForm` selected a match, `Indexability.WrittenAgainst` substituted the
declared slot again, and `IndexBinder` converted to that slot. Only the
winning form supplies the argument destination now. The two independent
substitutions for that decision are gone. Storage still needs the closed
declaration, including the array even when several values fill it.

| Reader | What it uses |
| --- | --- |
| Bracket syntax and pretty printing | The first expression and each additional argument in order. The comma remains available for the original MIST0123 when there is no variadic candidate. |
| `ArgumentBinder`, `Indexability` and `IndexTarget` | Methods and indexers implement `IOverload`. They share provisional targets, trials, the overload winner and literal settlement. Positional and slice checks read the selected match. |
| `IndexBinder` | `ImplicitConversions.AtParameters` uses each match's conversion target. The bound index keeps the supplied arguments, empty spreads, form, closed storage types and receiver path. The singular target remains available for a single index. |
| `ValueTargets`, `ArgumentClosing`, `ClosingSites` and `RefinementAnalyzer.NeedIndex` | The same argument targets and proof obligations as a method, including the fallback for a lone unchecked candidate. Tuple meetings and checks on stores see the same arguments. |
| Body and flow walks | The receiver and all index operands in evaluation order. Place parts, failure inputs, storage effects, escape and reference checks, and handoffs can see arguments after the first. |
| `FlowContent.Indexed` and `Pack` | The shared input binder receives the closed storage types and form for both accessors. The setter value is a separate input. |
| `BodyLowering.PrepareAccess` and the C# tree | Method argument lowering converts each input and collects the pack once. A compound write reuses the receiver and prepared indices. An array handed whole keeps its identity. Tree construction, forwarding, traversal, temporary folding and printing retain all fixed slots and the collected slot. |

## Programs

Each directory below is under `spikes/architecture/programs`. Outputs in a
cell are successive lines.

| Program | Before | After |
| --- | --- | --- |
| [ParamIndex](../programs/ParamIndex/Program.mist) | MIST0157, `int` to `int[]` | `1` |
| [ParamIndexThree](../programs/ParamIndexThree/Program.mist) | MIST0123 at the comma | `3` |
| [ParamIndexWhole](../programs/ParamIndexWhole/Program.mist) | `2` | `2` |
| [ParamIndexWrite](../programs/ParamIndexWrite/Program.mist) | MIST0123 at the compound index's comma | `11`, `17` |
| [ParamIndexInvalid](../programs/ParamIndexInvalid/Program.mist) | MIST0157, `string` to `int[]` | MIST0157, `Cannot implicitly convert type 'string' to 'int'.`, as for a method |
| [ParamIndexLeading](../programs/ParamIndexLeading/Program.mist) | MIST0123 at the comma | `4`, `7` |
| [ParamIndexTuple](../programs/ParamIndexTuple/Program.mist) | MIST0123 at the comma | `3` |
| [ParamIndexInherited](../programs/ParamIndexInherited/Program.mist) | Two MIST0157 errors, `int` to `int[]` and `string` to `string[]` | `1`, `11` |

The last program reaches `Table<T>` at two closings. With expansion alone
it failed with MIST0736 for an open type. Restoring the parameter identity
keeps each match tied to the original declaration while preserving its
closed targets. The accessor also needs the selected receiver closing.
Passing the flow run's closing to accessor resolution makes each call
reach its selected table. The corresponding non-variadic program from
[the review](fix-model-leftovers.md#inherited-indexers) still reports
MIST0736, as required by the limit on ordinary indexers.

## Checks and limits

The hand-built tests add four Tier 1 cases for the selected conversion,
value targets and argument closing, and ten Tier 2 cases for binding,
refinement and compound flow. No tests were removed. A separate evaluation
order probe printed `1`, `2`, `5`, `4` for two successive keys, a right
operand and the next counter read. A setter changing the supplied array
made `7` and then `11` visible to its caller. A scalar conversion operator
ran once per converted key in both the method and indexer probes.

No new field or settable property has a writer after construction. The
new index storage and empty-spread properties and the C# tree's additional
indices are init-only. There is no thread-static, thread-local or async-local
compiler state. No owner document, sample, baseline or Storm source changed.

## For the owner

Proposed sentence for Variadics Requirement 13.

> The rules for invoking a method with a Value_Level_Params parameter also apply to the arguments of an indexer access, including reads, writes and compound assignments.
