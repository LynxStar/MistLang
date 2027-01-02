# Diagnostic type and member snapshots

[Port contract](../requirements.md) and [build design](../design.md). The snapshot rules are those of
[`specs/diagnostic-descriptor-system`](../../diagnostic-descriptor-system/requirements.md). Spelling itself is the
[type spelling](type-spelling.md) slice. This file holds the mapping for MIST-5002.

**Path.** A rule that reports a type or a member asks `DiagnosticSnapshot` for a value. `SnapshotIdentity` forms the
identity text and `SnapshotSpelling` chooses the text a reader sees. The two never read each other's answer.
`DiagnosticSnapshot` puts both strings in a `TypeValue` or `SymbolValue`, which holds no entity.

## Mapping

The path has no source `out` parameter, iterator method or record copy. Types, members and parameters are borrowed for
one call. Nothing is cached, there is no mutable state and no helper reports or fails.

| C# helper | Mist contract | Identity and result | Evaluation |
|---|---|---|---|
| `TypeIdentity(type)` | `static string SnapshotIdentity.Of(IMistType subject, ISnapshotFacts facts)` | The forms below | Eager and complete |
| `TypeIdentity(type, signatureOwner)` | Private `Within` and `Parameter`, with `IMethod? signatureOwner` | The owner is compared by reference, so a twin method with an equal signature is written out | The owner passes to every nested part except a method's declaring type, which starts without one |
| `Symbol(IOverload, spelling)` | `static string SnapshotIdentity.Method(IMethod method, ISnapshotFacts facts)` and `static string SnapshotIdentity.Indexer(IIndexer indexer, IMistType? owner, ISnapshotFacts facts)` | Owner, name, arity and each parameter's modifier and type. A cast adds its target. An indexer is named `Indexer` with arity 0. The parameters have no signature owner here | Owner, name, then parameters in order |
| `Symbol(Field, spelling)`, `Symbol(Property, spelling)` | `static string SnapshotIdentity.Field(IField member, IMistType? owner, ISnapshotFacts facts)` and `Property` with `IProperty` | `field:` and `property:` keep two members of one name apart | Owner, then name |
| `Type(type)`, `Type(type, spelling)` | `static string SnapshotSpelling.Of(IMistType subject, string? supplied, ITypeReading reading)` | The supplied text, unless the type holds a capture or a slot read. Absent text means the source spelling | The capture test runs first and stops at the first hit, then the slot read test. Neither runs without supplied text, since both answers are then the source spelling |
| `HoldsCapture` | Private method of `SnapshotSpelling` | A capture or a held parameter in an argument, an enclosing closing, a union, a tuple or a function. A qualified or refined type is not searched | Arguments before the enclosing closing, parameters before the result |
| `QualifiedType(type, writtenArguments)` | `static string SnapshotSpelling.Qualified(IMistType subject, string? writtenArguments, ITypeReading reading)` | The qualified spelling with the arguments as written, whatever the type holds | One spelling |

### Identity text

| Form | Text |
|---|---|
| Any type with no form of its own, a qualified type included | `assembly:qualified name`, where the assembly is its project path, or its name without one |
| Constructed | `enclosing.definition<arguments>`, without the first part for a top-level closing |
| Union, tuple | `union(...)`, `tuple(...)`, in order. Tuple names are left out |
| Function | `function(parameters)->result:pure=True` or `False` |
| Pack element | `pack[index]` |
| Method parameter | ``owner.method`arity(signature):!!ordinal:name``, or `!!ordinal` inside its own signature. A method without a declaring type has the owner `assembly:<local>` |
| Type parameter of a type | `owner:!ordinal:name` |
| Member without a declaring type | The owner is `<local>` |

### `ISnapshotFacts`

| Member | Answers |
|---|---|
| `PackOf` | The pack a pack element belongs to. The element's `Ordinal` is its index |
| `MethodOf` | The method that declares a type parameter |
| `OwnerOf` | The type that declares a method |

The owners of a field, a property and an indexer are arguments, because only the entry point needs them.

## Bridge lifetime

Paths are under `Source/Mist/ProgramModel/Model`.

| File | Role | Removed when |
|---|---|---|
| `SnapshotIdentity.ProgramModelSeed.cs`, `SnapshotSpelling.ProgramModelSeed.cs` | Twins for the default build. The selected build excludes them | The default build starts from a Mist compiler |
| `DiagnosticSnapshot.cs` | The entry points callers use, the `TypeValue` and `SymbolValue` records, and `ISnapshotFacts` | The entities, the slot values and the callers are Mist's |

## Cost

Apple arm64, .NET 10, Debug compiler assemblies, one process for each build. Best of five batches of 50,000 calls after
20,000 warm-up calls, with other builds on the machine. Allocation is that of the calling thread.

| Call | C# before | This contract, in Mist | Seed build |
|---|---:|---:|---:|
| `Type` of a class | 269 ns, 208 B | 205 ns, 296 B | 325 ns, 152 B |
| `Type` of `Map<int, int[3]>` | 1,793 ns, 2,008 B | 2,022 ns, 3,480 B | 1,004 ns, 1,600 B |
| The same with a supplied spelling | 922 ns, 1,672 B | 1,270 ns, 2,888 B | 732 ns, 1,368 B |
| `(int, int[n])` with a supplied spelling | 847 ns, 2,000 B | 1,307 ns, 3,256 B | 740 ns, 1,632 B |
| `Type` of a method's parameter | 755 ns, 2,512 B | 964 ns, 3,656 B | 654 ns, 2,312 B |
| `Symbol` of a method | 1,276 ns, 6,192 B | 1,638 ns, 8,136 B | 1,094 ns, 5,760 B |
| `Symbol` of a field | 61 ns, 232 B | 57 ns, 200 B | 55 ns, 200 B |

One list for each argument list replaces the LINQ iterators. The Mist build adds the intermediate strings of an
interpolation, which its emitted C# joins one at a time, and the boxing in `TypeSpelling`. A snapshot is made for a
report.

## Proof

| Claim | Where |
|---|---|
| The selected target holds the implementation, and only it | `SnapshotIdentityTests.TheSelectedTargetDecidesTheSnapshot`, Tier 1 |
| The exact text of every type form and member kind, the shortened own parameters and the twin method that is not shortened | `SnapshotIdentityTests`, Tier 1. Its expected texts passed on the C# before this slice |
| Which texts are replaced, at each nested position, and which are kept | `SnapshotSpellingTests`, `CapturedTypeSpellingTests`, Tier 1 |
| Passing modes, arity, ordinals, assemblies, and snapshots that outlive a change to the model | `DiagnosticSnapshotTests`, `DiagnosticParameterSnapshotTests`, Tier 1 |
| Everything else is unchanged | The full suite on both builds |
