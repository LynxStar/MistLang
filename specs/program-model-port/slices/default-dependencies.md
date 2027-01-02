# Slice: which defaults a declaration's default needs

The [requirements](../requirements.md) say what a slice owes and the [design](../design.md) how one is built. The
[defaultability](../../defaultability/requirements.md) requirements 3, 5.5, 8 and 9 govern the answers. This file holds
the mapping for MIST-4913.

**Path.** It starts from the types whose zero a declaration's default reads. It decides which type parameters in scope
must have a zero, and whether the default needs the declaration's own default again. It ends at a parameter list and a
yes or no. Which storage has an answer, and every diagnostic, stay with `Defaultability` and the analyzers.

The implementation is `Source/Mist.ProgramModel/Construction/DefaultDependencies.mist`.

## Mapping

"Borrowed" has the meaning the design gives it. No helper on the path has an `out` parameter, and no record is copied.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `Dependencies`, `Synthesis.Acyclic` | private state classes | `class DefaultDependencies(IDefaultSources sources)` | Lives for one question and the ones nested in it. Borrows every entity | Declarations and parameters by reference, which their default equality is | None | The sets are made with the object, as before |
| `ZeroNeeded(declaration)` with `ZeroesOf` and `InScope` | `SelectMany` over two iterators | `IReadOnlyList<ITypeParameter> ZeroNeeded(IConcreteType declaration)` | Caller owns the list | The parameters themselves. Outermost scope first, then declaration order. A pack that storage spreads gives itself and stands for all its elements, whose number each closing decides; otherwise the elements storage names, in index order | Empty when nothing is needed | Eager, as before. One list, without the intermediate ones |
| `Needed(declaration)` | memo with an active path | Private `Needed` | A complete set is kept and never changed again | By reference, in the order found | A declaration on the active path gives an empty set and counts a cut | An answer is kept only when no cut happened below it |
| `NeededBy(type)` | lists from `SelectMany` | Private `Collect(type, needed)` | Adds to its caller's set | By reference | A type that needs nothing adds nothing | Same order. No list per tuple, pack or construction |
| `Reaches(from, target, visited)` and the `Acyclic` test before it | recursion over a lazy sequence | `bool ReachesItself(IConcreteType declaration)` over private `From`, `Through` and `Enter` | The visited set lives for one call | By reference | True is the refusal: the default is infinitely deep | Stops at the first path back. A declaration is kept as acyclic only when all it needs is |
| `DeclarationsNeededBy(type)` | nested lazy sequences | Folded into `Through`, which enters each declaration when it finds it | Holds nothing | By reference. A construction's definition, then the arguments its default zeroes | A type without a declaration leads nowhere | Still lazy, without a sequence. A definition is tested before its parameters are computed, where C# computed them first |

A cut answer belongs to the declaration the walk started from, so the next question computes it again. `ZeroNeeded`
and `ReachesItself` share the complete answers.

The chosen arguments matter, not all of them: `Collect` and `Through` follow only the arguments that fill a parameter
the definition needs. `Box<Box<int>>` therefore ends, and `Node<T>` holding a `Tag<Node<T>>` that never zeroes its
argument is no cycle.

### What the contracts do not say

`IDefaultSources` is a Mist abstract that a C# class implements. Each member reads one fact or calls one existing
service. None decides.

| Member | Reads |
|---|---|
| `ZeroSources(declaration)` | `Defaultability.StorageZeroSources`: the slots a default block or an initializer does not answer, without failed storage, then the base. Still a lazy sequence |
| `NewtypeShape(type)` | `Defaultability.NewtypeShape`: a tuple newtype's shape under its arguments |
| `PackElements(type)` | The elements of a closed pack |
| `SpreadOperand(type)` | `SpreadType.Operand` |
| `PackOf(parameter)` | `PackElementType.Pack`. An element's `Ordinal` is its index |
| `Closing(construction)` | `TypeSubstitution.ForReceiver`, built once for each construction and read through `IDefaultClosing.ArgumentFor(parameter)` |

## Beside the path

| Helper | Why it stays |
|---|---|
| `Synthesis.Successful` | Remembers closings that have a default. It is part of judging storage, which reads predicates, packed regions and enum variants |
| `StorageZeroSources`, `ZeroSource`, `InstanceStorage` | Storage facts. The storage-write collector and `StorageDefaults` read them too |
| `NewtypeShape`, `DeclarationOf` | The emitter and the analyzers call them |
| `StorageRecursion` | Value storage and stampability, which MIST-4897 and others own |

## Cost

Measured on an Apple arm64 machine with .NET 10 and Debug assemblies, the best of seven batches after warm-up, with
the C# before and the new code in one process. The two builds ran one after the other, so the times of the two columns
compare only with the C# before of their own run, given as a ratio. Bytes are exact.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| `ZeroNeeded`, one generic field | 1,504 B | 0.81, 1,240 B | 0.75, 1,208 B |
| `ZeroNeeded`, a construction nested 3 deep | 6,328 B | 0.79, 4,728 B | 0.85, 4,696 B |
| `ZeroNeeded`, a construction nested 10 deep | 17,440 B | 0.84, 12,816 B | 0.83, 12,784 B |
| `ZeroNeeded`, declared three deep with eight pack elements | 4,464 B | 0.80, 3,280 B | 0.74, 2,368 B |
| `ZeroNeeded`, a cycle of two | 2,408 B | 1.06, 2,552 B | 1.06, 2,520 B |
| `ReachesItself`, ten plain fields | 1,672 B | 0.86, 1,120 B | 1.08, 2,176 B |
| `ReachesItself`, a construction nested 10 deep | 28,040 B | 0.77, 20,816 B | 0.86, 23,088 B |
| `ReachesItself`, 30 structs that each hold the next twice | 167,432 B | 0.78, 114,672 B | 0.90, 125,904 B |
| `ReachesItself`, a cycle of two | 8,048 B | 0.18, 1,112 B | 0.21, 1,640 B |

Nothing is newly materialized: the zero sources stay a lazy sequence, and the lists per tuple, pack and construction
are gone. The cycle is cheaper because a definition is tested before its parameters are computed. The Mist build adds
about 100 B for each type the cycle walk follows, since the C# backend compares two enum values with `object.Equals`.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Construction/DefaultDependencies.ProgramModelSeed.cs` | Seed twin for the default build | The default build starts from a Mist compiler |
| `Construction/DefaultSources.cs` | Implements `IDefaultSources` and `IDefaultClosing` over the C# classes | Storage, packs and `TypeSubstitution` are Mist's |
| `Construction/Defaultability.cs` | Judges storage and asks this slice whether a default returns to itself | Storage facts, predicates and default blocks are Mist's |

## Proof

| Claim | Where |
|---|---|
| Required and unused parameters by identity, a cut answer read again, a complete one read once | `DefaultDependenciesTests`, Tier 1 |
| Scope and pack element order through storage and spread expansion | `DefaultDependenciesTests`, Tier 2 |
| Paths through storage, substitution and newtype shapes, including failed, initialized and unneeded fields | `DefaultDependenciesTests`, Tier 2 |
| A tail leaves the cycle undecided, the walk stops at the first path back and shared acyclic declarations are cached | `DefaultDependenciesTests`, Tier 1 |
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | `DefaultDependenciesTests`, Tier 1 |
| Nested finite constructions, inheritance, tuple newtypes, packs and refinements through `Defaultability` | `ConstructedDefaultabilityTests`, `DefaultabilityTests`, `PackElementDefaultabilityTests` and `PackedDefaultabilityTests`, unchanged |
| The refusals built on the answers | `DefaultabilityRefusalTests`, unchanged |
| Everything else is unchanged | The full suite on both builds |