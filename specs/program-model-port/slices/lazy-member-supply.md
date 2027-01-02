# Slice: lazy member supply and the delegate walk

The [requirements](../requirements.md) say what a slice owes and the [design](../design.md) how one is built.
Requirements 6 and 7 of [C# interop](../../csharp-interop-v2/requirements.md) need projected bases and inherited members
to be there when something reads them. This file holds the mapping for MIST-4995.

**Path.** A member getter of `MemberType`, `ConcreteType` or `AbstractType` asks for one part. The slice combines the
parts a type owes, says whether one is owed, chooses the next and runs the settlement. The same lists then feed
`EnumerateDelegates`, whose group order is the slice's second decision.

The implementation is `Source/Mist.ProgramModel/Model/Types/MemberSettlement.mist` and `DelegateTraversal.mist`.

## Mapping

"Borrowed" has the meaning the design gives it. The path has no source `out` parameter and copies no record. Parts
cross as the integer value of `MemberParts`, whose definition stays in `MemberSupply.cs`.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Failure | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `Owe(parts)` | flag update | `int MemberSettlement.Add(int pending, int parts)` | Pure. The type stores the result | Value | None | No allocation. The provider stays as it was |
| `Owe(source, parts)` | field write, then the same | Adapter, then `Add` | The type borrows its provider | Provider by reference | None | The latest provider supplies every part still owed, including older ones |
| `OwesDeclarations`, and the test before `Settle` | flag test | `bool MemberSettlement.Owes(int pending, int parts)` | Pure | Value | None | No allocation and no supply |
| Choice inside `Settle` | bit arithmetic | `int MemberSettlement.Next(int pending, int parts)` | Pure | Value | Zero when nothing requested is owed | Lowest bit that is both owed and requested |
| `Settle(parts)` | loop over a callback | `void MemberSettlement.Settle(IPendingMembers members, int parts)` | Borrows the type for one call | The type itself, by reference | A supply that throws leaves its own part cleared and later parts owed. The exception passes through | Clears a part, supplies it, then reads the pending parts again. A nested read and an addition are both seen. Parts nobody requested stay owed |
| `EnumerateDelegates`, two iterators, one overriding the other | iterator | `DelegateGroup DelegateTraversal.First()` and `After(DelegateGroup group, IMemberType owner)` | Pure. The C# iterator holds the position | Members by reference, in source order | `None` ends the walk | Methods and operators, then for a concrete owner constructors and cast operators. A group's list is read when the walk arrives at it |

The walk stays a C# iterator instead of a list (requirement 2.2), because Stage 5 stops early and a list would read
every group first. Changing a list during its group still throws, as `foreach` does.

## Cost

Measured on an Apple arm64 machine with .NET 10.0.13: an optimized harness over the Debug compiler assemblies, the best
of seven batches after warm-up, the three builds one after the other. Other work was running, so read the times as
approximate. Bytes are exact.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| Read a settled list | 3.0 ns, 0 B | 3.5 ns, 0 B | 3.3 ns, 0 B |
| Ask whether declarations are owed | 0.8 ns, 0 B | 1.8 ns, 0 B | 1.8 ns, 0 B |
| Owe three parts and supply them | 12 ns, 0 B | 30 ns, 0 B | 30 ns, 0 B |
| Walk a class with four delegates | 205 ns, 224 B | 113 ns, 176 B | 109 ns, 176 B |
| Walk an abstract with three delegates | 56 ns, 104 B | 75 ns, 176 B | 73 ns, 176 B |

A read allocates nothing, because the type is its own callback. It tests `Owes` before `Settle`, so a settled read makes
no interface call. Each type is supplied once per part, so the slower supply is not repeated.
A walk makes one iterator object. The object has room for all four group enumerators, which costs an abstract 72 B more
and saves a class the second iterator.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Model/Types/MemberSettlement.ProgramModelSeed.cs`, `Model/Types/DelegateTraversal.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Contracts/IPendingMembers.cs` | The pending parts and the supply callback of one type | `MemberType` is Mist's |
| `Model/Types/MemberType.cs` | Holds the provider, the pending parts and the lists, and turns a group into its list | The entities and `MemberSupply` are Mist's, and Mist has a lazy sequence to replace the iterator |

## Proof

| Claim | Where |
|---|---|
| Lowest requested part, combination, clearing before supply, additions read after it, a failed supply | `MemberSettlementTests`, Tier 1 |
| Group order for concrete and abstract owners | `MemberSettlementTests`, Tier 1 |
| The selected assembly holds both decisions, and `Mist.Core` holds no twin beside it | `MemberSettlementTests`, Tier 1 |
| Nested and partial supply, names without declarations, provider replacement, types apart from each other | `MemberSettlementTests`, Tier 2 |
| Delegates by identity and source order with bodiless entries, and no supply before the walk moves | `MemberSettlementTests`, Tier 2 |
| Projection does not depend on the order of reads | `AmbientLookupOrderTests`, unchanged |
| Everything else is unchanged | The full suite on both builds |
