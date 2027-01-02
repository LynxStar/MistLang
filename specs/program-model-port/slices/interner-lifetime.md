# Interner visibility and union canonical form (MIST-4916)

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Requirement 5 of
[type unions](../../type-unions/requirements.md) gives the canonical union. [Interner keys](interner-keys.md) owns
equality and hashing of the pool keys, which this slice calls and does not change.

**Path.** It starts where a binding trial makes a capture and where a union is asked for. It covers which captures are
pending, who keeps them when a trial is kept, whether an interned type is listed, which entries a walk over the listed
types returns, and the canonical constituents of a union with and without an interner.

## Mapping

"Borrowed" has the meaning the design gives it. `T` is `IMistType`, `L` is `IReadOnlyList<IMistType>`.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `Pool.Pending`, `Pool.IsListed(type)` | set and method | `class CaptureVisibility(ITypeWalkAdapter adapter)`: `bool IsListed(T type)` | One per pool, for the pool's life. Owns the pending set, borrows captures | Captures by reference | None | No walk while nothing is pending. Otherwise one `ParameterOccurrenceQuery.BearsCapture` walk that stops at the first pending capture |
| `IsListed(type) ? null : IsListed` at each `Add` | expression | `func<T, bool>? CaptureVisibility.ConditionFor(T type)` | The condition is one delegate held by the visibility | None | Absent when the type is listed at once, and then it is never asked again | One walk per new construction or union, as before. One delegate per pool, not one per pending entry |
| `TypeInterner.captures` and the private constructor's list | nullable field | `class TrialCaptures`: `TrialCaptures CaptureVisibility.Root()`, `TrialCaptures Fork(IList sink)` | A scope lives as long as its interner. It shares the visibility and borrows the trial's list | By reference | None | One small object per interner |
| `Made(capture)` | method | `void TrialCaptures.Made(ITrialCapture capture)` | Writes to the trial's list and the pending set | By reference | A root scope records nothing | Immediate |
| `Retain(captures)` | method | `void TrialCaptures.Retain(IReadOnlyList<ITrialCapture> captures)` | Borrows the kept trial's list for the call | By reference, in order | None | A trial hands the captures to its own list and they stay pending. A root ends their wait |
| `InternedSequence<T>.GetEnumerator` | iterator | `class InternedWalk(int count, func<int, bool> isVisible)`: `int? Next()` | Lives for one walk. Borrows the question | Position only | Absent at the end, and on every later call | Stays lazy: see below |
| `InternedSequence<T>.Count` | LINQ | `static int InternedWalk.CountOf(int count, func<int, bool> isVisible)` | Nothing kept | Position only | None | One question per entry, as before |
| `UnionType.NormalizeConstituents(constituents)` | static | `static List<IMistType> UnionCanonicalization.Normalize(L constituents, func<T, T, bool> sameButNames)` | Caller owns the new list. Constituents are borrowed | The caller passes `TypeIdentity.DiffersAtMostInTupleNames`, seen entry first | None. An `ErrorType` is a constituent like another | One list, sorted in place. C# made a flattened list and sorted through LINQ |
| `normalized.Count == 1` in both callers | expression | `static IMistType? UnionCanonicalization.Bare(L normalized)` | Borrowed | Returns the constituent itself | Absent when a union must be made | No allocation |

There is no source `out` parameter and no record copy in this path. The pools' `Dictionary.TryGetValue(out ...)` calls
are CLR interop. The public callers keep their signatures: `TypeInterner.Fork`, `Isolated`, `Made`, `Retain` and
`GetOrCreateUnionType`, `InternedSequence<T>` and `UnionType.NormalizeConstituents`. `TypeSubstitution.Apply` keeps its
interface, and its path without an interner asks `Bare` too.

### The walk is not materialized

Reading a listed type's members can intern more types, and a capture can be kept or made while a consumer walks. So
the walk takes its length when it starts and asks for visibility when it reaches an entry. A list built at the start
would answer for the wrong moment. `InternedWalk` therefore decides one step at a time, and the C# iterator only turns
its steps into an `IEnumerator<T>`. The start is the first `MoveNext`, as before.

### The canonical union

1. Flatten nested unions in place, depth first.
2. Compare each constituent with the kept ones in order. The first match absorbs it. If the kept one is a named tuple
   and the other has other names or none, the kept one becomes its structural tuple. Names erased once do not return.
3. Sort by qualified name, ordinal and stable, after names are erased, because erasing them can change the name.

## Temporary boundaries

| File | Role | Removed when |
|---|---|---|
| `Construction/Resolution/CaptureVisibility.ProgramModelSeed.cs`, `Construction/Resolution/InternedWalk.ProgramModelSeed.cs`, `Model/Types/UnionCanonicalization.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Construction/Resolution/TypeInterner.cs` | Pools, entity allocation and typed entry points | Entities and pools are Mist's |
| `Construction/Resolution/InternedSequence.cs` | Typed storage and `IEnumerator<T>` | Mist can emit an open generic library type and a lazy enumerator, or its consumers are Mist's |
| `Model/Types/UnionType.cs` | The entity, and `NormalizeConstituents` passing `TypeIdentity` | The entity and `TypeIdentity` are Mist's |

`SlotCapture` stays a C# entity. Mist does not store a value typed `unknown`, so it implements the empty contract
`ITrialCapture`, which the Mist source declares. Remove the contract when the entity is Mist's. A trial's list keeps its
concrete element type, so Mist appends to it through the CLR's untyped `IList`.

## Cost

Measured on an Apple arm64 machine with .NET 10, a Release harness over the Debug compiler assemblies, through the C#
callers' own methods: the best of five runs after warm-up, one build after another, on a machine with other work on it.
Read the times as indicative. The allocations are exact apart from the pending walk, whose type walk allocates too.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| Normalize two constituents | 184 ns, 744 B | 80 ns, 72 B | 89 ns, 72 B |
| Normalize five in nested unions | 457 ns, 1,208 B | 305 ns, 80 B | 391 ns, 80 B |
| Normalize 32 distinct constituents | 14.5 us, 4,704 B | 17.5 us, 312 B | 22.9 us, 312 B |
| Walk 100 listed types | 783 ns, 64 B | 2,027 ns, 144 B | 1,363 ns, 144 B |
| Count 100 listed types | 293 ns, 0 B | 499 ns, 64 B | 423 ns, 64 B |
| Walk 100 types that wait | 18.1 us, 52,864 B | 17.5 us, 37,744 B | 18.4 us, 47,344 B |
| Fork, make one capture, retain | 56 ns, 168 B | 78 ns, 200 B | 81 ns, 200 B |

Nothing is materialized. A walk pays one call per entry and one object and one delegate per walk. The insertion sort is
quadratic, as finding duplicates already is, and costs more than LINQ only for unions far wider than a program writes.

## Proof

| Claim | Where |
|---|---|
| The walk's length, order, end and the moment of each question; which assembly each decision comes from | `InternedWalkTests`, Tier 1 |
| Flattening, ordinal and stable order, erased names, comparison order, bare result, substitution without an interner | `UnionCanonicalizationTests`, Tier 1 |
| Root and nested trials, several captures in one type, shared and separate pools | `TrialCapturesTests`, Tier 2 |
| Trials through the binder's own attempts, and the interner's canonical identity | `TrialCaptureListingTests`, `InternerKeyPoolTests`, `UnionAndFunctionTypeInterningTests` and `InternedSequenceTests`, unchanged |
| Everything else is unchanged | The full suite on both builds |
