# Lifted and dependent value interning

Under the [requirements](../requirements.md) and [design](../design.md), this path begins at
`TypeInterner.LiftLiteral`, `LiftPack`, `Relift`, `ReadOf`, `GetOrCreateUnknownValue` and
`GetOrCreateRefinement`. It ends at the canonical entity or the unchanged read argument.
[Structural keys](interner-keys.md) and [trial visibility](interner-lifetime.md) stay separate.
The [dependent](../../dependent-types/requirements.md) and [runtime](../../runtime-dependent-values/requirements.md)
rules distinguish the closing from its typed read. [Variadics](../../variadics/requirements.md)
makes a pack one ordered value.

## Mapping

The static Mist class `DependentValues` borrows its arguments for the call. Here T means
`IMistType`, S means `ITypeParameter`, P means `IDependentValuePool`. There are no source
out parameters, iterator methods, records or record copies. Dictionary lookup is CLR interop
with an optional result. The live sequence retains its lazy walk.

| Source | Mist signature | Identity, lifetime, evaluation and failure |
|---|---|---|
| Literal overloads | `T LiftSigned(P, T, long)`, `T LiftUnsigned(P, T, ulong)`, `T LiftBoolean(P, T, bool)`, `T LiftCharacter(P, T, char)` | Choose one box before lookup. Unsigned through long.MaxValue becomes long. Larger values keep ulong. Bool and char retain their own boxes. |
| LiftedTypeKey | `int Hash(T, object)`, `bool Same(T, object, T, object)` | Cache one hash of domain identity and value hash in the stack key. Compare domain references first, then virtual value equality even on collisions. TypePackValue keeps its immutable snapshot, order, length and spread operand rules. |
| GetOrCreateLifted, LiftPack, Relift | `T Lift(P, T, object)` | Use the supplied domain and existing box or pack. Probe once. On miss only, construct and store one lift, then append it once. Relifting never mutates the closing. |
| ReadOf | `T Read(P, S, T)` | In order require a dependent non-pack slot, a resolved domain, a lift, a domain primitive and a fitting value. Any refusal returns the original argument without publication. Otherwise lift the same value in the primitive. |
| GetOrCreateUnknownValue | `T Unknown(P, T)` | Probe by domain reference alone. Create and store only on miss. |
| GetOrCreateRefinement | `T Refinement(P, T, T, T?, S?)` | Probe the existing domain, refinement, optional contract and optional slot tuple. Create and store only on miss, retaining all four references. |

The construction pool owns dictionaries, canonical entities and the lifted sequence. Forks share
them and isolated interners start empty. Hits return the stored entity. Neither unknowns nor
refinements enter the sequence. No syntax, diagnostics, anchors or emitted representation
change. No new failure is reported and exceptions propagate as before.

## Bridge removal

All C# files below are in `Source/Mist/ProgramModel/Construction/Resolution`.

| File | Removal condition |
|---|---|
| DependentValues.ProgramModelSeed.cs | Bootstrap uses the Mist implementation by default. |
| TypeInterner.cs | Concrete entry points, entity casts and pool ownership move to Mist. |
| TypeInterner.DependentValues.cs | Mist owns typed storage, concrete entity allocation, slot and domain facts and can supply CLR struct equality and hash overrides (see the structural keys mapping). |

## Allocation probe

Apple arm64, Release harness on Debug net10.0 compiler assemblies. After 30,000 warmups,
measure thread allocation over 100,000 hits per operation with prebuilt inputs. At
`086b858d8` lifting 3UL costs 24 B per call. A two-element pack hit, reading 3 in an
Int64 slot, an unknown hit and a refinement hit each cost 0 B. Misses retain a new
entity and dictionary entry, plus a sequence entry for lifts. No walk is materialized.

The seed twin measures the same five costs. To compare the Mist target, run the
same harness against the second checkout with both artifact variables exported.
`DependentValuePoolTests` checks the selected assembly and equal and unequal keys
at Tier 1. Its Tier 2 cases exercise colliding dictionary entries, sequence order,
admitted and refused reads, relifting, slot identity and shared versus isolated pools.
Existing pack, literal, closed slot and refinement tests exercise the same public callers.
