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

## Cost

macOS arm64, .NET 10, Release harness over the Debug compiler assemblies, 200,000 warm-up calls. Each row is the best of
five rounds of 500,000 calls, with the allocation of the calling thread. Binding uses one fixed slot on each side of the pack and includes
`LiftPack` on a value already interned. The seed twin is within 6 ns of the Mist slice and allocates the same.

| Operation | LINQ, before | This contract, in Mist |
|---|---:|---:|
| Search three slots without a pack | 8.6 ns, 0 B | 18.2 ns, 0 B |
| Bind four flat arguments | 198.6 ns, 560 B | 160.0 ns, 256 B |
| Adopt a bracketed pack | 138.3 ns, 392 B | 118.7 ns, 200 B |
| Splice a bound pack of two | 194.5 ns, 440 B | 170.4 ns, 312 B |
| Refuse a short list | 4.4 ns, 0 B | 12.3 ns, 32 B |

The search pays one interface call for each slot. A refusal pays for the adapter object.

## Proof

| Claim | Where |
|---|---|
| Every pack position, empty, bracketed, spliced, nested and symbolic packs, short lists, and whether a pack is adopted or made | `PackPlacementTests`, Tier 1, on stated facts without an interner |
| The absorbing slot, the fixed slot a written position reads, and the spread positions | `PackPlacementTests`, Tier 1. `SpreadTypeArgumentTests`, Tier 1, covers the spread positions through the adapter |
| Each spelling of a pack is one interned type, and an adopted pack is in the slot's domain | `PackInterningTests`, Tier 2, through the adapter and the real `TypeInterner` |
| An alias binds its pack before it expands | `AliasTransparencyTests`, Tier 1 |
| Type identity, anchors, MIST0411 and MIST0421 through the resolver | `PackBindingTests`, `BracketedPackSlotIdentityTests` and `ScopeResolverSpreadArgumentTests`, Tier 2 |
| The selected assembly holds the rule | `PackPlacementTests` compares it with the one the build selected |
