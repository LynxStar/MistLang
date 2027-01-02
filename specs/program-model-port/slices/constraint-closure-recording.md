# Slice: which closings a program writes, and the constructors they must supply

MIST-4961, under [the requirements](../requirements.md) and [the design](../design.md). Requirements 3 and 5 of
[generic-constraints](../../generic-constraints/requirements.md), requirement 5 of
[type-aliases](../../type-aliases/requirements.md) and [associated-types](../../associated-types/requirements.md) are the
behavior it keeps.

**Path.** It starts where resolution or a binder has settled a type use, a method or a member access. It decides which
closings that use records, at which site, and under which substitution of the declarations around it. It also decides
which parameterized constructors the arguments must supply, and how a trial's records join its parent's. It ends at the
records Stage 5 reads and at the witnesses.

Judging a constraint, resolving a clause, the generic call log and the composite application recorder are not on it.

## Mapping

"Borrowed" has the meaning the design gives it. Every row is implemented in Mist.

| C# helper | Form | Mist contract | Ownership and identity | Failures | Evaluation order and allocation |
|---|---|---|---|---|---|
| `ConstraintClosureRegistry` state | six lists and dictionaries | `class ClosingLog` | One for each `BindingRecords`, so a trial has its own. Nodes, aliases and scopes are keys by reference | None | One log and one witness table for each registry |
| `MarkSite`, `SiteAt` | tuple, `TryGetValue` | `void MarkSite(SyntaxNode, ClosingSite, IMistType)`, `readonly struct SiteMark` | The last mark of a node wins, also from a trial | `Written` without a subject for a qualifier and an unmarked node | No object for a mark |
| `RecordType` | method | `void RecordType(definition, arguments, node, enclosing, boundIn, isQualifier)` | Stores the projected definition and the argument list projection returns | Not kept when no argument resolved and nothing encloses it. An argument closing is kept even for an argument that failed | Projection, site, capture, application, then the arguments and witnesses. An alias records no witness here |
| `ClassType.Project` result | tuple | `readonly struct TypeApplication` | Borrowed | None | No allocation |
| `BindSubstitutionTarget` | callback and `finally` | `OpenCapture`, `Captured`, `CloseCapture` | The log owns the list until the capture closes, and the declaration keeps it | A scope that is already open throws. A target that fails to bind leaves the declaration unchanged | The C# caller holds the `finally` |
| `RecordMethod`, `Filling` | methods, record | `void RecordMethod(...)`, `ISlotFilling?` | New filling, its conformer borrowed | No filling without a body, an abstract owner, an applied slot in a constraint or a conformer, asked in that order | Adapted storage, the member, then the arguments and witnesses |
| `RecordStorageMember`, `RecordMember`, `Contains` | switch, walk | `void RecordStorageMember(...)`, `void RecordMember(...)` | Target scope, node and scope borrowed | Nothing for an absent scope, another kind of member, or a closing without a resolved argument | Scopes from the inside out. The use's own closing wins over what is forwarded |
| `RecordArguments` | method | Part of `ClosingLog` | One record for each pair | Stops at the shorter list | A type parameter goes to the open closings, anything else to the closed |
| `ConstructorClosures` | iterator | `class ApplicationWitnesses`: `ConstructorWitness? Next()` | Argument, signature and node are borrowed | An open or failed argument supplies nothing | One witness for each call, by parameter and then by constraint |
| `TargetClosures` | recursive iterator | `class WitnessWalk`: `ConstructorWitness? Next()` | As above | Nothing for a type without parts | An application, its arguments, then its encloser. A later part is read only when its turn comes. One stack replaces an iterator for each level |
| `ConstraintClosure` with `with { Parameters }` | record copy | `class ConstructorWitness`, `class WitnessTable` | Keyed by the argument by reference and the signature's text by value. The first node, signature and bounds are kept | None | `Record` adds a parameter once. `Join` keeps every repeat |
| `Closures`, `AliasTargetClosures` | `GroupBy` and iterator | `IReadOnlyList<ConstructorWitness> Witnesses()` | New witnesses for each reading | An alias without a target supplies nothing | Recorded witnesses, generic and nested alias uses, then named aliases. The C# property runs it when enumerated |
| `TypeClosing.Resolve` | switch | `IMistType? TypeApplications.Target(closing, reading)` | Interned when the caller has an interner | Absent for an alias without a target and for a slot | As before |
| `StampableOpenClosings` | LINQ | `bool TypeApplications.IsStampable(ITypeParameter)` | Borrowed | False | Asked when enumerated, so a constraint that arrives later counts. Mist boxes the constraint kind |
| `Absorb` | method | `void Absorb(ClosingLog attempted)` | Shares the records and leaves the trial unchanged | None | Witnesses, sites, aliases, then the four lists. The first node of an alias is kept |

The path has no source `out` parameter. The records `TypeClosing`, `MemberClosing`, `TypeArgumentClosing`,
`ConstraintClosure`, `SlotFilling` and `SubstitutionTypeApplication` keep their signatures. C# makes them when the log
asks, and the log keeps those objects, so a reader that holds a record by reference still finds it. `ClosingSite` is the
slice's. The helpers `Declared`, `Parameterized` and `TargetClosures` had no caller outside the registry and are not on the
facade.

`IApplicationReading` and `IClosingReading` state facts about types, substitutions, scopes and methods.
`IClosingRecords` makes the C# records. `SlotResolution`, from an earlier slice, tells an applied slot and its bound.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `ClosingEntities`, `ClosingLog`, `ConstructorWitnesses` and `TypeApplications`, each `.ProgramModelSeed.cs`, in `Construction/Resolution` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Construction/Resolution/ClosingEntities.cs` | States the facts and makes the records | Types, scopes, members and `TypeSubstitution` are Mist's |
| `Construction/Resolution/ConstraintClosureRegistry.cs` | Keeps the interface of the binders, Stage 5 and the tests, and the records | Its callers use the log |
| `IClosingScope` on `Scope`, `IClosingSubstitution` on `TypeSubstitution`, `IBlockStorage` on `ExtensionPropertyResult`, `IRecordedApplication` on `SubstitutionTypeApplication` | Let the log hold what it cannot name | Those classes are Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10, an optimized harness over the Debug assemblies, best of five rounds after
warm-up. The machine was under heavy load, so the times are rough and the byte counts exact.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| A registry for a trial | 528 B | 88 ns, 632 B | 103 ns, 632 B |
| A type use without a constructor constraint, with its registry | 391 ns, 1,408 B | 487 ns, 1,392 B | 513 ns, 1,392 B |
| A type use that supplies a witness, with its registry | 1,318 ns, 2,448 B | 980 ns, 2,480 B | 864 ns, 2,696 B |
| A member access, with its registry | 363 ns, 1,496 B | 415 ns, 1,600 B | 422 ns, 1,600 B |
| Absorb 100 uses that each supply a witness | 6,902 ns, 15,088 B | 14,687 ns, 34,152 B | 11,145 ns, 34,152 B |
| Read their 100 witnesses | 29,276 ns, 64,048 B | 32,844 ns, 87,736 B | 31,789 ns, 102,136 B |
| Read 100 argument closings | 509 ns, 40 B | 991 ns, 112 B | 785 ns, 112 B |

An absorbed witness costs a group of its own, so the parent can add parameters without changing the trial. Only a
parameterized constructor constraint pays it.

## Proof

| Claim | Where |
|---|---|
| The order of every shape, laziness, arity, several constraints, open and failed arguments, filled and bounded slots, merging and each part of the key | `ConstructorWitnessTests`, Tier 1 |
| Sites against qualifiers, error filtering, enclosers, projection, captures and their cleanup, lexical forwarding, each kind of storage, methods, fillings, aliases, trials and late stampable constraints | `ClosingRecordTests`, Tier 1 |
| The Mist path ran | `ConstructorWitnessTests` compares the assembly of each type with the one the build selected |
| The binders and resolvers record as before | `ConstraintClosureForwardingTests`, `TypeClosingResolveTests`, Tier 1, and `AliasConstructorClosingTests`, `StampableClosingTests`, `ClosingSiteRecordingTests`, `MemberClosingRecordingTests`, `BindingAttemptTests`, Tier 2, unchanged |
| Everything else is unchanged | The full suite on both builds |
