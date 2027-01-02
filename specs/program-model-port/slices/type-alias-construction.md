# Type alias construction and transparent expansion

[Port contract](../requirements.md) and [build design](../design.md). The rules are requirements 4 and 5 of
[`specs/type-aliases`](../../type-aliases/requirements.md) and requirements 4 and 5 of
[`specs/variadics`](../../variadics/requirements.md). This file holds the mapping for MIST-4955.

**Path.** The first half starts when a declaration, or a reference that needs an alias early, asks for the alias's
target. It ends when the alias holds its target or the error type. The second half starts with a resolved type that may
still be a construction over an alias, and ends with what that alias stands for. Resolving names, binding packs,
substituting and interning stay with their own services.

## Mapping

The path has no source `out` parameter, iterator, record or record copy. "Borrowed" means the helper stores the
reference it was given and never copies or changes it.

| C# helper | Mist contract | Ownership and lifetime | Identity and failure | Evaluation and allocation |
|---|---|---|---|---|
| `TypeAliasBuilder.building` | The set inside `TypeAliasConstruction` | One per builder, so one per compile. Aliases are borrowed, and only while they are built | By reference | One set, as before |
| The guards of `Build` | `bool Begin(ITypeAlias alias)` | Changes the set and, for a cycle, the alias | False for an alias with a target, with no effect. False for an alias being built: MIST0300 at its declaration, then the error type, then the failure mark | The target is read before the set, so a cycle reports once however often it is met |
| The `finally` of `Build` | `void End(ITypeAlias alias)` | Takes the alias out of the set | None | The C# caller runs it in a `finally`, because Mist has none |
| `BuildCore`, `SetAliasedType` | `void Build(ITypeAlias alias)` | Gives the alias its target | A target set on the way is a cycle's error type, and it stays | Modifiers, constraints, then the target, once each |
| `TargetName` and its guard | `static SingleTypeRefNode? SubstitutionTarget(RefinableTypeExpressionNode written)` | Borrows the syntax node | The named or nested generic node itself, inside any parentheses. Absent for a union, a refinement, an array, an optional or any other form | Recursion as deep as the parentheses. No allocation |
| `ResolveTarget` | Private to `TypeAliasConstruction` | The constituent list goes to the composite record and to the interner | Constituents keep their references and order | Left to right. One list, for a union only |
| `ResolvePossiblyRefined` | Private to `TypeAliasConstruction` | None | A failed constituent marks the alias before its refinement is made, and the rest still resolves | One resolution for each constituent |
| `AliasTransparency.Expand(type, interner)` | `static IMistType AliasExpansion.Expand(IMistType subject, IAliasExpansionClosing closing)` | Pure, apart from interning | The subject itself when it is no construction over an alias with a target. A qualified type is itself when its referent is | The referent first. One level of alias, as before |
| The pack binding in `Expand` | Private to `AliasExpansion` | Borrows the written arguments | The arguments as written without an absorbing slot, without its domain, or when the list is short | The domain is read only for an absorbing slot |

The target stays lazy. `BindTarget` receives a function, and `ConstructorConstraintClosures` runs it while it records
the applications of the alias's scope. A chain of aliases therefore completes on demand, from the inside out.

### What the contracts do not say

Each member of the two adapters reads one fact or calls one existing service. None decides.

| `ITypeAliasEntities` | Calls |
|---|---|
| `Declaration`, `FailureType` | `TypeAlias.DeclarationNode`, `ErrorType.Instance` |
| `ReportCycle` | `ReportAtNodeTyped` with MIST0300 |
| `Complete`, `MarkFailed` | The setters of `AliasedType` and `IsFailed` |
| `ResolveModifiers`, `ResolveConstraints` | `ModifierBuilder.Build`, `ConstraintResolver.Resolve` |
| `BindTarget` | `ConstructorConstraintClosures.BindSubstitutionTarget` in the alias's scope |
| `Resolve` | `ScopeResolver.ResolveWithFailure` in the alias's scope |
| `Refine` | `TypeInterner.CreateRefinedType` with the alias's name and `PredicateParameters.Of` |
| `Unite` | `CompositeApplications.Record`, then `GetOrCreateUnionType` |

| `IAliasExpansionClosing` | Calls |
|---|---|
| `Qualify` | `GetOrCreateQualifiedType`, or `QualifiedType.Create` without an interner |
| `AbsorbingSlot`, `BindPack` | `PackBinding`. Without an interner, each binding uses a new one |
| `Substitute` | `TypeSubstitution.ForParameters(...).Apply` with the interner it was given, if any |

## Bridge lifetime

Paths are under `Source/Mist/ProgramModel/Construction`.

| File | Role | Removed when |
|---|---|---|
| `Types/TypeAliasConstruction.ProgramModelSeed.cs`, `Resolution/AliasExpansion.ProgramModelSeed.cs` | Twins for the default build. The selected build excludes them | The default build starts from a Mist compiler |
| `Types/TypeAliasBuilder.cs` | Implements `ITypeAliasEntities` and holds the `finally` | Aliases, the resolver, constraints and the interner are Mist's, and Mist can clean up on every exit |
| `Resolution/AliasTransparency.cs` | Implements `IAliasExpansionClosing` | Substitution, pack binding and the interner are Mist's |

## Cost

Apple arm64, .NET 10, Debug compiler assemblies, the old and new path in one process. Best of eight batches of 20,000 to
2,000,000 calls. Allocation is that of the calling thread. Times are indicative.

| Call | C# before | This contract, in Mist | Seed build, before and after |
|---|---:|---:|---:|
| Expand a plain type | 13.4 ns, 0 B | 21.1 ns, 24 B | 12.5 ns, 16.8 ns |
| Expand a qualified type | 22.4 ns, 0 B | 28.0 ns, 24 B | 23.0 ns, 23.0 ns |
| Expand a construction over a class | 12.9 ns, 0 B | 22.7 ns, 24 B | 13.3 ns, 19.2 ns |
| Expand a plain type without an interner | 8.9 ns, 0 B | 12.2 ns, 0 B | 9.6 ns, 12.3 ns |
| Expand a construction over an alias | 317 ns, 576 B | 347 ns, 600 B | 343 ns, 359 ns |
| Expand one that binds a pack of two | 651 ns, 1,344 B | 703 ns, 1,368 B | 690 ns, 732 ns |
| Build an alias of a name | 1,711 ns, 3,304 B | 1,736 ns, 3,312 B | 1,886 ns, 2,230 ns |
| Build an alias of a union of three | 1,196 ns, 1,552 B | 1,186 ns, 1,560 B | 1,451 ns, 1,634 ns |
| Build a refined alias | 9,650 ns, 4,400 B | 9,713 ns, 4,408 B | 1,630 ns, 1,644 ns |

The 24 B are the adapter that carries the interner. The seed twin allocates as much as the Mist slice. The refined row is
slower on the Mist syntax on both sides of the change, so this path is not the cause.

## Proof

| Claim | Where |
|---|---|
| The substitution target of each written form, the order of effects, failure, cycles, the error type kept after a cycle, and a build that can begin again | `TypeAliasConstructionTests`, Tier 1, on recorded effects |
| Unchanged subjects, one-level expansion, ownership and closing order, absorbing-slot domain selection, bound argument identity and fallback | `AliasExpansionTests`, Tier 1, directly through `AliasExpansion.Expand` with a stub `IAliasExpansionClosing`; model inputs are constructed without an interner |
| Constructed, unresolved and qualified aliases, packs with and without a domain, short lists, and both interner cases | `AliasTransparencyTests`, Tier 2, through the adapter, pack binding, substitution and interner |
| Forward chains, self and mutual cycles at their anchor, failure through a chain, and a build after an exception | `TypeAliasResolutionTests`, Tier 2, with the real resolver |
| Constraints before the target | `TypeAliasConstraintRegistrationTests`, Tier 2 |
| The selected assembly decides, and the compiler holds no twin beside it | `TypeAliasConstructionTests`, Tier 1 |
