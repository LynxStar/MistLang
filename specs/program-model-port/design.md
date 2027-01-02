# Design Document

The [requirements](requirements.md) say what a slice owes. This document records the slices.

## How a slice is built

The entities are still C# classes inside `Mist.Core`, so the Mist slice cannot name them. It is typed on the contract
interfaces in `ProgramModel/Contracts` instead, which the C# classes already implement:

```text
MistStormTarget.dll            Storm's syntax, compiled by Mist (tools/storm-target)
MistProgramModelContracts.dll  the C# contract interfaces and their enums
MistProgramModel.dll           Source/Mist.ProgramModel, compiled by Mist
Mist.Core.dll                  the rest of the compiler, without the seed twins or the contracts
```

`tools/program-model-target/build.sh` builds the third, and `ProgramModelMistArtifacts` selects it. The default build
compiles the seed twins, because it has no Mist compiler to start from. Both builds run the same consumers and tests.

For a new slice, put the Mist implementation under `Source/Mist.ProgramModel/`. Give each new C# twin
under `Source/Mist/` a filename ending in `.ProgramModelSeed.cs`. The default build includes it and
`ProgramModelContracts.props` excludes it when the Mist implementation is selected. Keep shared callers
and adapters in ordinary files so both builds use them. Record the contract table, proof and bridge
removal conditions in a separate Markdown file for the slice in `specs/program-model-port/slices/`.

A Mist library emits a generic type only for the closings it uses, so a generic helper is invisible to a C# consumer.
That is why the helpers are typed on contracts and are not generic over the entity.

## Slice 1: what a name resolves to

**Path.** It starts where a lookup has a candidate or has none. It covers choosing between candidates, the result,
the enclosing type a result is read through, the failure state of a type resolution, and the record of the name that
Stage 5 judges. A bound member access carries the result object to Stage 5 and the backend.

### Mapping

Every row is implemented in Mist. "Borrowed" means the helper stores the reference it was given, never copies or
changes it, and lives no longer than the model does.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `SpreadProjectionName.TryGetIndex(stem, name, out index)` | `out` | `int? IndexOf(string stem, string name)` | Pure | Value | Absent for no digits, a leading zero, another character or a value over `int` | No allocation. Reads the digits itself, so no CLR `TryParse` |
| `EnclosingMembers.Outward(type)` | iterator | `IReadOnlyList<IMistType> DeclaringChain.Outward(IMistType? innermost)` | Caller owns the list; types are borrowed | Types by reference, innermost first | Empty for an absent type | Eager. One list per call, as long as the nesting is deep |
| `LookupResult` | abstract record | `class LookupResult` with a protected constructor; `Encloser`, `IsWithinEncloser` | Entities are borrowed | By reference | None | One object, as before |
| `with { Encloser, IsWithinEncloser }` | record copy | `LookupResult IMemberResult.Within(IMistType? encloser, bool isWithinEncloser)` | New result; the original is unchanged | New identity | Only a field, property or method group has it | One object, as before |
| `TypeResult` | record | `class TypeResult`: `Type`, `Path`, `IsFailed`, `ClosedParameter`; constructors for one, two and four arguments | Entities and path are borrowed | By reference | `IsFailed` marks a type already reported | One object |
| `FieldResult` | record | `class FieldResult`: `Declared`, `DeclaringType`, `Path`, `TupleShape`, `TupleIndex`; copies by `Within`, `Along(path)`, `Reading(field)`, `AtTuplePosition(shape, index)` | Entities and path are borrowed | By reference | None | One object per copy |
| `PropertyResult` | record | `class PropertyResult`: `Declared`, `DeclaringType`, `Path`; copies by `Within`, `Along(path)` | Entities and path are borrowed | By reference | None | One object per copy |
| `AmbiguousResult` | record | `class AmbiguousResult`: `Candidates`, `Depth` | Owns its list | By reference | It is the error: two or more answers at the nearest depth | One object and the list |
| `NotFoundResult` | record | `class NotFoundResult` | Nothing held | By reference. Test it by type; two are not equal | It is the error: no answer | One object |
| `CandidateSet.Candidate` and its choice by kind | record struct | `class NearestCandidates`: `Add(result, depth)`, `Count`, `Decide(methods, methodDepth)` | Owns its list for one lookup | Keeps the result objects it was given | `NotFoundResult` for none, `AmbiguousResult` for several | One pass for the depth and one per kind, without a list per kind |
| `TypeResolution` | record struct | `readonly struct TypeResolution`: `Type`, `IsFailed` | Type is borrowed | Not compared | `IsFailed` with the error type or the type a failed alias gave | No allocation |
| `ResolutionFailure` and its save and restore | class | `class ResolutionFrame`: `Fail()`, `Answer(type)`, `Close()` | Lives for one resolution and borrows the enclosing frame | By reference | `Close` fails the enclosing frame only when this one failed, and returns it | One object, as before |
| `TypeNaming` | record | `class TypeNaming`: `NamedType`, `Node`, `WrittenIn`, `WrittenFor` | Entities and the syntax node are borrowed | By reference | None. A name that failed is never recorded | One object |
| `TypeNamingRegistry` | class | `class TypeNamingRegistry`: `Add(naming)`, `Absorb(registry)`, `Namings` | The model owns it. `Absorb` shares the namings of a trial binding | By reference, in the order written | None | `Namings` is a live view |

`ResolutionFrame` holds no exception handling. Its C# caller closes it in a `finally`, as before.

Losing value equality is safe here: no consumer compares two results or two namings, and the dictionaries keyed by a
node that holds a result are filled and read with the same object.

An index past the end of `int`, a leading zero and a partial number are refused as before.

### Beside the path

These are not in the slice. They feed it or follow another path, and stay C# until theirs is chosen.

| Helper | Why it stays |
|---|---|
| `LookupRequest`, `TypeMemberLookup.Reach` | Inputs of the search. They hold a diagnostic bag, a base resolver and C# type classes |
| `CandidateSet.MethodCandidate`, `MethodGroupResult` and overload merging | Overload selection. `MethodGroupResult` already implements `IMemberResult` |
| `VariableResult`, `EnumMemberResult`, `NamespaceResult`, `ReceiverResult`, `StaticReceiverResult`, `ExtensionPropertyResult` | Answers of other scopes. They derive from the slice's `LookupResult`, so they are classes now too |
| `ScopeResolver.ResolveAssociatedType(out foundName)` | Associated types |
| `TypeNamingRegistry.Record` | Walks C# scopes to find where a name is written, then calls `Add` |

### Cost

Measured on an Apple arm64 machine with .NET 10, Release harness over the Debug compiler assemblies, 1,000,000
iterations after warm-up. The seed twin and the Mist slice differ by at most 6 ns.

| Operation | Records and iterator | This contract, in Mist |
|---|---|---|
| First of three enclosing types | 43 ns, 56 B | 115 ns, 128 B |
| All three enclosing types | 86 ns, 56 B | 143 ns, 126 B |
| A lookup with one field candidate | 479 ns, 1,816 B | 139 ns, 376 B |
| A lookup with no candidate | 19 ns, 128 B | 69 ns, 192 B |

The chain is walked only for a member reached from a cloned or constructed body, and is as long as the nesting.

### The bridge

| File | Role | Removed when |
|---|---|---|
| The six files `ProgramModelContracts.props` lists as `ProgramModelSeed` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `Model/Scopes/LookupEntities.cs` | Reads a result's contracts as the C# entity classes | Those classes are Mist's |
| `Construction/Resolution/TypeNamingSites.cs` | The scope walk, and the same reading for a naming | Scopes and declared types are Mist's |
| `tools/program-model-target/Contracts` | Compiles the contracts below the slice | The contracts are Mist's |

`IAssembly.CompilationUnits` returned a C# class that holds the whole model. It returns `ICompilationUnit` now, so the
contracts compile on their own.

### Proof

| Claim | Where |
|---|---|
| The altered contracts | `LookupContractTests`, Tier 1 |
| A failed resolution propagates and stays with its own frame | `ResolutionFailureFrameTests`, Tier 2 |
| Binding, Stage 5 and the backend read one result; a failed name keeps its anchor | `ProgramModelTargetTests`, Tier 4 |
| The Mist path ran | `ProgramModelTargetTests` compares the assembly of each helper with the one the build selected |
| Everything else is unchanged | The full suite on both builds |
