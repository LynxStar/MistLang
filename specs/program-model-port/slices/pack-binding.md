# Type argument pack binding

[Port contract](../requirements.md) and [build design](../design.md). The rule is requirements 4, 5 and 9 of
[`specs/variadics`](../../variadics/requirements.md). The path starts with the declared slots and the resolved flat
argument list. It ends with one argument per slot, or with no answer when the fixed slots are short. Resolving the
written arguments, choosing the pack's domain and reporting stay with the callers. Inference, tuple patterns and
interning keys have their own slices.

## Mapping

The path has no source `out` parameter, no record and no record copy. Its one iterator chain is the LINQ splice.

| C# operation | Mist contract in `PackPlacement` | Ownership, identity and failure | Evaluation and allocation |
|---|---|---|---|
| `AbsorbingSlot(parameters)` | `int? AbsorbingSlot(IReadOnlyList<ITypeParameter> parameters, IPackSlots slots)` | Borrows the parameters. Absent when no slot is an unbracketed pack. A bracketed slot is a fixed slot. | Left to right, stops at the first. No allocation |
| `AcceptsSpread(parameters, argumentCount, index)` | `bool AcceptsSpread(IReadOnlyList<ITypeParameter> parameters, int written, int position, IPackSlots slots)` | Pure. False without an absorbing slot, at both fixed ends, and everywhere when the list is short | One slot search. No allocation |
| `SlotAt(parameters, written, position)` | `int? SlotAt(IReadOnlyList<ITypeParameter> parameters, int written, int position, IPackSlots slots)` | Gives the index, and the caller reads its own parameter. Absent for a position the pack absorbs or one past the last slot | One slot search. No allocation |
| `Bind(parameters, arguments, absorbing, interner, domain)` | `IReadOnlyList<IMistType>? Bind(int slots, int absorbing, IReadOnlyList<IMistType> arguments, IPackValues values)` | The caller owns the new list. Fixed arguments keep their references. Absent when `arguments.Count < slots - 1`, before any value is read or lifted | Left to right. One result list and one list of absorbed types |
| `Skip`, `Take`, `SelectMany`, `ToList` | Part of `Bind` | A spread of a bound pack gives its elements in order. Any other spread stays one symbolic element | Eager before and now. Bounded by the written arguments and the spliced elements |
| `absorbed is [LiftedType { Value: TypePackValue }]` | Part of `Bind` | A lone absorbed pack is adopted, also when a splice supplied it. Several packs are elements of a new one | One test, made only for a lone element |

`IPackSlots` has `bool IsUnbracketedPack(ITypeParameter parameter)`. `IPackValues` has:

| Member | Meaning |
|---|---|
| `IMistType? SpreadOperand(IMistType argument)` | What a spread argument spreads. Absent for any other argument |
| `IReadOnlyList<IMistType>? Elements(IMistType candidate)` | The ordered elements of a bound pack. Absent for any other type |
| `IMistType Adopt(IMistType pack)` | Interns the value the pack already holds, in the slot's domain |
| `IMistType Lift(IReadOnlyList<IMistType> elements)` | Interns a new pack value in the slot's domain |

Both lift calls reach `TypeInterner.LiftPack`, so `F<[int, string], bool>` and `F<int, string, bool>` stay one type.
The adapter states facts and interns. It decides nothing about placement.

## Callers

| Caller | What it keeps |
|---|---|
| `ScopeResolver.BindPack` | The `Type[]` default domain, MIST0411 at the written node, and the written arguments as the answer after a refusal |
| `ScopeResolver.ResolveTypeArguments` | MIST0421 at the spread, with the error type in that position only |
| `ScopeResolver.ResolveArguments`, `HasSlot` | Reading a name as a value in a dependent slot |
| `StatedMethodArguments` | Choosing candidates and their reports |
| `AliasTransparency.Expand` | Unbound arguments for a pack without a domain or a short list, with no report |

## Bridge lifetime

| File | Role | Removed when |
|---|---|---|
| `Construction/Resolution/PackPlacement.ProgramModelSeed.cs` | Twin for the default build. The selected build excludes it | The default build starts from a Mist compiler |
| `Construction/Resolution/PackBinding.cs` | States slot kinds and lifted values, and calls `LiftPack` | Type parameters, lifted types and the interner are Mist's |
