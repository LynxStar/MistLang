# Slice: type spelling (MIST-4894)

How a type reads in a diagnostic, and the structural text overload resolution groups candidates by. The rules every
slice follows are in [requirements.md](../requirements.md) and [design.md](../design.md).

**Path.** A caller asks `TypeDisplay` for a spelling. `TypeDisplay` passes the type to `TypeSpelling`, which decides the
text. `TypeSpelling` sees contracts only. What no contract says about a type it asks of `ITypeReading`, which answers
one fact at a time and decides nothing.

## Mapping

"Borrowed" means the helper stores the reference it was given for one call, and never copies or changes it.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `TypeDisplay.Mist`, `QualifiedMist`, `Structural` and the private `Render` | Static methods with `bool qualified`, `bool structural` | `string TypeSpelling.Spell(IMistType type, ITypeReading reading, SpellingMode mode, string? writtenArguments, func<IConstructedType, int, string?>? written)` | Types are borrowed | Text | None. A type with no form of its own is spelled by its name without the arity marker | Eager, left to right. One `TypeSpeller` per call and one list per argument list |
| `Spelling` delegate | Delegate called for parameters and for closings | `func<IConstructedType, int, string?>` for a caller's spelling of a slot; `ShownParameters` for a parameter's label | Borrowed for the call | Text; `void` means "no opinion" | None | Called in the order the text is written, as often as before: an erased span length that the caller spells is asked for twice |
| `Segment`, `Written`, `Slot`, `Rank`, `Qualify`, `Keyword`, `IsSlot`, `IsArray` | Private static methods | Private methods of `TypeSpeller` | Types are borrowed | Text | None | As above |
| `WrittenClosing` | LINQ over a dictionary's keys | Private method of `TypeSpeller` over `ClosedParametersOf` and `ClosingOf` | Caller owns the list | Parameters by reference | Empty when the alias is unknown or a parameter is open | One list, as before |
| `Distinguished` | Two lazy passes, a `HashSet` and a `Dictionary` by reference | `IReadOnlyList<string> TypeSpelling.Distinguished(IReadOnlyList<IMistType> types, ITypeReading reading)` with `ShownParameters` | `ShownParameters` lives for one call and borrows the parameters | Parameters by reference, labels by text | None | The first pass is materialized, as before. The second runs only when two names collide. Parameters are found by a scan, since a message shows a few |
| `Declared`, `DeclaredBy` | Private static methods | Private methods of `ShownParameters` | Borrowed | Text | A parameter with no known declaration keeps its bare name | A full signature is spelled only for labels that still read alike |
| `HoldsSlotRead`, `HoldsValue` | LINQ | `bool TypeSpelling.HoldsSlotRead(IMistType type, ITypeReading reading)` | Borrowed | Value | False for a type with no parts | Stops at the first hit, as before. No list |

No helper here has an `out` parameter, is an iterator method or is a record. The iteration that was lazy is the
argument text inside `string.Join`, which visited every argument anyway.

### `ITypeReading`

| Member | Answers |
|---|---|
| `FormOf` | Which form a type has when its contract does not say: a value, a pack, a capture, a held parameter, a refinement argument, an unknown value, `unknown`, an anonymous type, a method group or a declared type |
| `DomainOf`, `WrittenNameOf`, `ElementsOf` | The type of a value, the name a slot was written with, the types of a pack |
| `NamespaceOf`, `ProjectionSourceOf`, `ProjectionModeOf` | A declared type's namespace and the class an ownership projection stands for |
| `TypeParametersOf` | A definition's parameters. Mist refuses to test an `IMistType` for `IGenericDeclaration`, because neither contract extends the other |
| `IsDependent`, `PackKindOf`, `ProjectedOwnershipOf`, `DeclaringMethodOf`, `ExtensionBlockOf` | A type parameter's facts |
| `SpellsAsBase`, `ClosedParametersOf`, `ClosingOf` | A refinement's facts |
| `DeclaringTypeOf`, `IsExtensionMethod`, `ReceiverTypeOf` | A method's or an extension block's facts |
| `QualifierOf` | `QualifiedType.Spelling`, which also builds the identity of a qualified type and stays there |

## Beside the path

| Helper | Why it stays |
|---|---|
| `TypeIdentity`, `CandidateSet` | Identity. They do not read a spelling |
| `DiagnosticSnapshot` | [Its own slice](diagnostic-model-snapshots.md). It asks for spellings and forms identities |
| `OverloadFailure.PrintAlike` and descriptor rendering | Consumers of the text |
| `MistType.Name` and its builders | The structural name identity uses |

## The bridge

| File | Role | Removed when |
|---|---|---|
| `TypeSpelling`, `TypeSpeller`, `ShownParameters` and `ITypeReading`, each `.ProgramModelSeed.cs` in `Model/Types` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Model/Types/TypeReading.cs` | Reads the facts from the C# entity classes | Those classes are Mist's |
| `Model/Types/TypeDisplay.cs` | Keeps the calls the compiler makes, and gives a caller's callback the C# class | Its callers are Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10, Debug compiler assemblies, best of five runs of 50,000 calls after
warm-up. The C# before this slice was measured in the same process.

| Operation | Before | Seed twin | Mist |
|---|---|---|---|
| A keyword, `int` | 91 ns, 56 B | 117 ns, 72 B | 140 ns, 216 B |
| `Dictionary<string, int[3]>` | 455 ns, 976 B | 424 ns, 416 B | 755 ns, 1,448 B |
| `Distinguished` for two types without a collision | 756 ns, 2,344 B | 587 ns, 1,008 B | 902 ns, 2,088 B |
| `Distinguished` for three types with two parameters named `T` | 1,752 ns, 4,384 B | 1,511 ns, 2,104 B | 2,122 ns, 4,488 B |

The lists that replace the lazy argument text cost less than the iterators did. What the Mist build adds is mostly the
boxing of an enum comparison, which its emitted C# makes with `object.Equals`. A spelling is made for a message, for a
refinement argument's name and where overload resolution groups candidates.

## Proof

| Claim | Where |
|---|---|
| The selected target holds the implementation, and only it | `TypeSpellingTests.TheSelectedTargetDecidesTheSpelling`, Tier 1. The build with `ProgramModelMistArtifacts` compiles no twin |
| Keywords, nested owners, tuples, functions, projections, closed refinements, the order of a caller's spellings, erased lengths, slot reads | `TypeSpellingTests`, Tier 1 |
| Overload groups keep the structural text while messages do not | `TypeSpellingTests`, `DiagnosticTypeSpellingTests`, Tier 1 |
| Packs, captures, unknown values, refinements | `DiagnosticTypeSpellingTests`, `CapturedTypeSpellingTests`, `UnknownDependentDomainDisplayTests`, `RefinementTypeDisplayTests`, Tier 1 |
| Parameters that share a name | `TypeParameterDistinctionTests`, Tier 1 |
| Identity does not follow the spelling | `DiagnosticParameterSnapshotTests`, Tier 1 |
| Everything else is unchanged | The full suite on both builds |
