# Slice: which composites and optionals a program writes

MIST-4960, under [the requirements](../requirements.md) and [the design](../design.md). The behavior it keeps is
requirements 4 and 5 of [type-aliases](../../type-aliases/requirements.md), requirement 5 of
[type-unions](../../type-unions/requirements.md) and [value-tuples](../../value-tuples/requirements.md), and
requirement 1 of [optional-types](../../optional-types/requirements.md).

**Path.** It starts where resolution has the parts of a written union, tuple, array or function type, where a tuple
literal has its type, where a `?` has the type under it, and where a generic alias is used with arguments. It decides
which records a use of an alias adds, with which parts and in which order, and how a trial's records join its parent's.
It ends at the records Stage 5 reads.

Resolving the parts, substitution, interning, choosing when a trial is accepted and judging a record are not on it.

## Mapping

The path has no source `out` parameter and no iterator method. "Borrowed" has the meaning the design gives it. Entities
are compared by reference.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation order and allocation |
|---|---|---|---|---|---|---|
| `CompositeKind` | enum | `enum CompositeKind`, same members and values | | Value | None | Mist stores it and never compares it, which would box (MIST-4901) |
| `CompositeApplication` | record | `class CompositeApplication`: `Kind`, `Parts`, `Node`, `WrittenIn`, `ThroughAlias`, `FromLiteral` | The log owns it. Parts, node and scope are borrowed | By reference. No consumer compares or copies two, so the record's equality and `with` are gone | None | One object, as before |
| `OptionalApplication` | record | `class OptionalApplication`: `Inner`, `Node`, `WrittenIn` | As above | As above | None | One object, as before |
| `CompositeApplicationRegistry` state | list | `class CompositeApplicationLog` | One for each `BindingRecords`, so a trial has its own | | None | One more object |
| `OptionalApplicationRegistry` state | list | `class OptionalApplicationLog` | As above | | None | One more object |
| `Applications` | live list | `IReadOnlyList<CompositeApplication> Applications`, and the same for optionals | A live view the log owns | In the order recorded, with repeats | Empty | No copy |
| `Record(kind, parts, node, boundIn, fromLiteral)` | method | `void Record(CompositeKind kind, IReadOnlyList<IMistType> parts, SyntaxNode node, IApplicationScope? writtenIn, bool fromLiteral)` | Stores the list it is given | The same list object comes back | None | Never `ThroughAlias` |
| `Record(inner, node, boundIn)` | method | `void Record(IMistType inner, SyntaxNode node, IApplicationScope? writtenIn)` | Stores the type under the `?`, before it is flattened | | None | |
| `Absorb(attempted)` | method | `void Absorb(CompositeApplicationLog attempted)`, and the same for optionals | Shares the trial's records and leaves the trial unchanged | The same record objects, after the parent's own | None | No copy of a record |
| `RecordClosing(open, bindings, node, boundIn)` | method over a dictionary | `void RecordClosing(IMistType open, IAliasClosing closing, SyntaxNode node, IApplicationScope? writtenIn)` | The closing is borrowed for the call | | Nothing is recorded for a bare parameter, or for a composite that holds no supplied parameter directly | A composite before the ones inside it, its parts left to right. One 24 B closing for each use |
| `Recurse`, `RecordClosed` | private, LINQ | `RecordInside`, `RecordClosed` | The record owns its new part list | An argument keeps its identity, once for each place its parameter stands | A parameter without an argument is left out | One list for each composite, and no LINQ iterator. A function's parts are walked in place |

What a use of an alias records, for a composite in the alias's target:

| Shape | Kind | Direct parts |
|---|---|---|
| Union | `Union` | Its constituents |
| Tuple, with or without element names | `Tuple` | Its elements |
| Array | `Array` | Its element only. A composite inside the length is still reached |
| Another construction with arguments | `TypeArgument` | Every argument |
| A construction without arguments, which is a nested type | none | None. The enclosing type's arguments are not reached |
| Function | none | None. Its parameters, then its result, are searched for composites |
| Anything else, another alias included | none | None |

`ITupleType.ElementTypes` of a named tuple is the list of the tuple under it, so the two need no separate case.

The slice asks for what it cannot read:

| Contract | Answers |
|---|---|
| `IAliasClosing.ArgumentOf(parameter)` | The type an alias use supplies for a parameter, absent for a missing or unrelated one |
| `IApplicationScope` | Nothing. `Scope` implements it, so a record can hold a scope the slice cannot name |

Both state facts. Every decision above is in `Source/Mist.ProgramModel/Construction/Resolution/CompositeApplicationLog.mist`
and `OptionalApplicationLog.mist`.

## A trial

`BindingRecords` stays C#. Each trial gets new logs, and an accepted one is absorbed once into its parent's. A rejected
trial is never absorbed. The logs are construction state: resolution and binding write them, and no node of the finished
model holds one.

## The bridge

| File, in `Construction/Resolution` unless named | Role | Removed when |
|---|---|---|
| `CompositeApplicationLog.ProgramModelSeed.cs`, `OptionalApplicationLog.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `CompositeApplicationRegistry.cs` | Keeps the signatures the resolver, `LiteralBinder` and `BindingRecords` call, answers a closing from the substitution's map, and reads `WrittenIn` as the `Scope` in `BoundIn` | Its callers, the scopes and the substitution are Mist's |
| `OptionalApplicationRegistry.cs` | The same for optionals | Its callers and the scopes are Mist's |
| `IApplicationScope` on `Model/Scopes/Scope.cs` | Lets a record hold a scope | Scopes are Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10, Release harness over the Debug compiler assemblies, best of seven runs
of 200,000 after warm-up. The machine was shared, so the times are rough and the byte counts exact.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| New registries for a trial, both kinds | 21 ns, 112 B | 30 ns, 160 B | 24 ns, 160 B |
| A written composite, with its registry | 25 ns, 160 B | 30 ns, 184 B | 30 ns, 184 B |
| An optional, with its registry | 29 ns, 152 B | 32 ns, 176 B | 25 ns, 176 B |
| A use of an alias for `T \| B` | 117 ns, 480 B | 85 ns, 328 B | 95 ns, 328 B |
| A use of an alias for `T[]` | 136 ns, 504 B | 88 ns, 328 B | 101 ns, 328 B |
| A use of an alias for `(T, List<U \| A>, func<(T, U), U>)` | 563 ns, 1,640 B | 337 ns, 760 B | 344 ns, 760 B |
| A use of an alias whose target holds no parameter | 91 ns, 344 B | 66 ns, 168 B | 70 ns, 168 B |
| Absorb 100 records | 42 ns, 880 B | 50 ns, 904 B | 49 ns, 904 B |
| Read 100 records | 33 ns, 0 B | 36 ns, 0 B | 34 ns, 0 B |

Each registry is one object larger. A use of an alias no longer pays for LINQ or for a list of a function's parts.

## Proof

| Claim | Where |
|---|---|
| A record keeps the part list, node, scope and flags it was given; repeats stay; an enclosing composite comes first; an array's length is no part; a bare parameter and an enclosing type's arguments record nothing; a live view; a trial apart from its parent | `CompositeApplicationRegistryTests`, Tier 1 |
| The same for optionals, with the type as written | `OptionalApplicationRegistryTests`, Tier 1 |
| The selected assembly holds the logs and the records | `CompositeApplicationRegistryTests` compares it with the one the build selected |
| Kinds, missing and unrelated parameters, named tuples, and what a function hands on | `CompositeApplicationClosingTests`, `CompositeClosingOrdinalTests` and `CompositeClosingRecordTests`, Tier 1, unchanged |
| Resolution and binding record what was written, and only from a kept trial | `CompositeApplicationRecordingTests`, `ParenthesizedOptionalTypeResolutionTests`, `ClosingSiteRecordingTests` and `BindingAttemptTests`, unchanged |
| Everything else is unchanged | The full suite on both builds |
