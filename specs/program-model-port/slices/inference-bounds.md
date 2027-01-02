# Generic inference bounds

This slice runs from recording a matched argument's type to returning a closing or a
conflict. It covers ordinary and packed calls, callable input freezing and result
learning, and the exact closings used by extension receivers and method signatures.
Binding still supplies the matched types and the declaration order.

## Mapping

| C# form | Mist signature | Ownership, identity and failures | Evaluation and allocation |
|---|---|---|---|
| `NewBounds`, `Slot`, `Record`, `Add` | `InferenceBounds(int count, IInferenceConversions conversions)`, `IndexOf(IReadOnlyList<ITypeParameter> parameters, ITypeParameter parameter)`, `CanRecord(int slot, bool firstOnly)`, `Record(int slot, IMistType actual, bool firstOnly)` | A trial owns one ordered list per declaration slot. Slot lookup uses parameter reference identity. The first of conversion-identical type objects is borrowed, and an absent slot or an already filled first-only slot ignores later evidence. | One pass in declaration order for a slot lookup and one short-circuit search over the destination slot to record a type. One accumulator, one sized outer list and one list per slot. The C# conversion adapter is allocated once per `Infer` and shared with its callable trials. The exact-closing paths share a stateless adapter. |
| `Learn` and its `ForEach` closure | `LearnFrom(InferenceBounds learned, IList<IMistType?> frozen)` | The destination borrows the original type references from the result match. Frozen slots keep their earlier evidence. | Reads the existing per-slot lists in order. No iterator is materialized. The trial still uses a temporary accumulator while matching the output. |
| `Closed` | `bool CloseInto(IList<IMistType> closing)` | Caller supplies one entry per declaration. The caller discards the buffer on the first slot without exactly one distinct bound. | One pass up to the first hole or conflict. The existing result array doubles as the output buffer. |
| `Fix(..., out conflict)` and `Dominant` | `TypeArgumentConflict? FixInto(IReadOnlyList<ITypeParameter> parameters, IList<IMistType?> closing, TypeArgumentConflict? blocked)` | Caller supplies a fresh output buffer. Every slot with a winner keeps that exact candidate. The first conflict in declaration order is reported only when there are no holes. A conflict blocking a callable takes precedence over that final selection. | Ordered, short-circuit pairwise reachability, first against the candidates themselves and then against their unrefined forms. The fallback returns the original candidate. No new common type is constructed. The final pass allocates a conflict only if it returns one. |
| `Freeze(..., out conflict)` | `InferenceFreeze Freeze(IReadOnlyList<int> needed, IReadOnlyList<ITypeParameter> parameters, IList<IMistType?> frozen)` | The value result has `Ready` and an optional `Conflict`. A hole in the needed subset defers the callable without freezing anything. Otherwise successful slots are frozen in order up to the first conflict. | The caller materializes the needed slot indices, bounded by the number of declared parameters, as it already materializes the needed parameters. The ordered preflight and freeze passes share that list. |
| `TypeArgumentConflict` record | `TypeArgumentConflict(ITypeParameter parameter, IReadOnlyList<IMistType> bounds)` | Explicit class shares the parameter and its live, ordered bounds list. Consumers read its properties. They use neither record equality nor record copies. | One reference object per reported conflict. No copy of the slot list. |
| `Infer(..., out conflict)` | The public inference entry point remains a C# adapter. `FixInto` returns its optional conflict and fills the existing caller-owned array. | Preserves the method signature, slot order and the original objects. | No copy at the Mist boundary. |
| `SlotReading` record and `with` forms | Stays private to the C# shape walk. If that walk moves, its Mist contract needs an explicit constructor and copies for entering a closing or a nested shape. | It carries an internal expression, overload and construction. It preserves their references and the expression's source anchor. | Its copies remain in the shape walk. |

The path has no C# iterator method. The adjacent `ConversionRelation.Bases` iterator
belongs to the existing construction/shape walk and stays lazy. The existing LINQ
materializations for the callable argument walk and the shapes passed to the lambda
trials stay in that walk.

### Needed-slot projection cost

Windows x64, .NET 10, Release harness against the Debug compiler, tiered compilation
disabled. This compares the original materializing projection with `NeededSlots`
for a callable input mentioning the first and last parameters. The harness used
30,000 warm-up calls and 250,000 measured calls per row.

| Declared parameters | Projected slots | Original projection | Index projection |
|---|---:|---:|---:|
| 1 | 1 | 842 ns, 568 B | 439 ns, 368 B |
| 4 | 2 | 2,266 ns, 1,632 B | 2,438 ns, 1,160 B |
| 16 | 2 | 9,305 ns, 5,856 B | 5,746 ns, 4,328 B |

These are per-call timings and thread allocations for projection, including the
existing `TypeParts` walk. They do not measure a whole inference trial.

## Temporary boundaries

| File | Role | Removed when |
|---|---|---|
| `InferenceBounds.ProgramModelSeed.cs` | Default-build twin for the bounds and results. | The default build starts from a Mist compiler. |
| `TypeArgumentInference.cs` | Shared inference entry points and shape walk. It finds evidence using existing binding services, supplies the buffers, and projects needed input slots through `TypeParts`. | Expression binding, callable trials, type shapes and overload entities are available to Mist. |
| `InferenceConversions.cs` | Implements the narrow `IInferenceConversions` contract using identity, implicit classification with the original interner, and refinement erasure. | The conversion services are available to Mist. |

The overload caller and diagnostic renderer continue to own diagnostic positions and
messages. The classifier and ranking relation retain their separate responsibilities.

## Verification

The bounds tests exercise the decisions with borrowed entities and verify helper
assembly selection. The call-fragment tests exercise contextual and nested inference
and refusal precedence without compiling a program. A valid and an invalid compiler
probe compare emission, diagnostics and anchors. Both builds run the existing ledger.
