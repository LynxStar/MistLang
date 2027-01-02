# Class storage projection selection

This slice follows the [port requirements](../requirements.md) and [design](../design.md). It covers
[generic discipline 1-3](../../generic-discipline-and-borrow-contracts/requirements.md) and the storage
choices of [ownership](../../ownership-v3/requirements.md) where a class is closed over its discipline slot.
It starts at `ClassType.Project`, which `TypeInterner`, `TypeSubstitution` and `ConstraintClosureRegistry`
call before they form a construction, and ends at the chosen definition and arguments. Creating the
projections, interner keys, constraint checking and ownership proofs are outside it.

## Contract map

The path has no source `out` parameter, iterator, record or record copy. Its CLR
`Dictionary.TryGetValue(out ...)` calls are interop and sit behind `Variant`. Every helper is a static
method of `ClassProjections` and takes `IClassProjectionFacts facts` last. Types, parameters and
argument lists are borrowed for the call. Nothing is cached, mutated or compared by structure.

| C# site on `ClassType` | Mist signature, before `facts` | Identity and failure | Order and allocation |
|---|---|---|---|
| `IsOrdinaryProjection` | `bool IsOrdinary(IClassType candidate)` | Pure | Undisciplined, then mode. None |
| `DisciplineSlot` | `ITypeParameter? Slot(IClassType candidate)` | The same parameter object. Absent without a slot | The cloned slot precedes the first declared parameter with a projected ownership. None |
| `DisciplineArgument` | `IMistType? DisciplineArgument(IMistType subject)` | The argument or the open slot by reference. Absent for another type, an ordinary projection, or a list that ends before the slot | None |
| `IsSharedRelevant` | `bool IsSharedRelevant(IMistType subject)` | Pure. An ordinary projection's slot is not shared | Class, other concrete type, then parameter. None |
| `HasUndisciplinedOwner` | `bool HasUndisciplinedOwner(IMistType argument)`, private | Pure | Unrefines once, then class mode, owned declaration, or `owned` constraint. None |
| `ProjectsOrdinary` | `bool ProjectsOrdinary(IClassType source, IMistType subject)`, private | Pure. `source` supplies the clones and the `Result` case | Unwraps at each level. Parameter, union, tuple, qualified, `Result` shared case, slotted class, then discipline and ownership. Stops at the first part that fails. An indexed loop replaces the LINQ enumerator and delegate |
| `Project` | `ClassProjection Project(IMistType requested, IReadOnlyList<IMistType> arguments)` | Returns the definition and list it was given when nothing applies. There is no error result | See below |

`ClassProjection` is a readonly struct of `IMistType Definition` and `IReadOnlyList<IMistType> Arguments`.
`ClassType.Project` turns it back into the tuple its callers destructure.

`Project` keeps this order:

1. An ordinary projection returns to its source when the slot's argument is neither ordinary nor shared.
2. The source needs an owned slot inside the argument list. Otherwise the definition stands.
3. An undisciplined owner selects the undisciplined map when that map has an entry, and storage otherwise.
4. A qualified argument takes the variant of its mode in that map, with its referent in the slot. Without
   a variant, `owned` keeps the source with the referent, and a loan goes on with its qualification.
5. Then the ordinary variant, the undisciplined owner and the shared variant, each with the given list.

The stripped list is a new `List` rather than an array, and is made only once a step returns it. The
original copied before looking for a variant. The input list never changes.

## Bridges

| File | Role | Removed when |
|---|---|---|
| `Source/Mist/ProgramModel/Model/Types/ClassProjections.ProgramModelSeed.cs` | Twin for the default build | The default build starts from a Mist compiler |
| `Source/Mist/ProgramModel/Model/Types/ClassProjectionFacts.cs` | Reads projection entities and both dictionaries, and asks the C# unrefining, unwrapping, `Result`, declared discipline and ownership rules | `ClassType` and `TypeParameter` are Mist's, and those rules have moved |
| The four delegating members of `ClassType.cs` and `Project` | Keep the surface its callers use | The callers move |

`MemberModifiers.Discipline`, `TypeParameters`, `Constraints` and `DeclaringType` are read from the published
contracts, so they need no adapter.

## Cost

Measured with a Release harness over the Debug compiler assemblies on Apple arm64 and .NET 10: 30,000
warm-up calls, then the best of five runs of 300,000. The machine was shared, so read the times as
indicative and the bytes as exact. Most of the time and every byte of the ordinary, owner and tuple rows
belong to the C# ownership rules behind the adapter and the sets they allocate.

| Operation | Before | Twin | Mist |
|---|---:|---:|---:|
| `Project`, not a class | 17 ns, 0 B | 31 ns, 0 B | 44 ns, 0 B |
| `Project`, ordinary class argument | 456 ns, 864 B | 543 ns, 864 B | 577 ns, 864 B |
| `Project`, borrowed argument | 112 ns, 208 B | 155 ns, 240 B | 181 ns, 240 B |
| `Project`, owned class argument | 766 ns, 1,856 B | 845 ns, 1,856 B | 889 ns, 1,856 B |
| `Project`, tuple of two | 814 ns, 1,472 B | 960 ns, 1,376 B | 1,081 ns, 1,376 B |
| `DisciplineSlot` | 8 ns, 0 B | 17 ns, 0 B | 17 ns, 0 B |
| `DisciplineArgument` | 24 ns, 0 B | 39 ns, 0 B | 49 ns, 0 B |
| `IsSharedRelevant` | 11 ns, 0 B | 14 ns, 0 B | 20 ns, 0 B |

The 32 bytes of a stripped list are the `List` around its array. Mist boxes both sides of an enum `==`
(MIST-4901), which cost 96 bytes a call in `IsSharedRelevant`, so the slice compares modes, disciplines and
constraint kinds as integers.

## Proof

| Claim | Where |
|---|---|
| Stripping, missing variants and slots, map choice, list identity, cloned slot, shared classification, and the assembly the rules come from | `ClassProjectionSelectionTests`, Tier 1 |
| Ordinary, owned, open, constrained, nested and qualified arguments | `DisciplineProjectionTests`, Tier 1 |
| `Result` and its cases, refined arguments, and an ordinary projection that selects again | `ResultProjectionTests`, Tier 1 |
| Resolution and constraint checking choose the same projection | `ProjectionArgumentTests`, Tier 2 |
| Projected members over the chosen class | `CopyingMemberTests`, Tier 2 |

Apart from the assembly check, `ClassProjectionSelectionTests` also passes on the C# this slice replaced.
