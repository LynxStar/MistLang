# Concrete type construction

[Port design](../design.md) · [Requirements](../requirements.md)

`ProgramModelBuilder` sets every class's and struct's modifiers, then completes each type once through
`ConcreteTypeBuilder.BuildWithModifiers`. `NewtypeCloner` enters through `Build`. Generic discipline
requirements 1, 2 and 15, the default keyword, packed types and newtypes specs govern what is built.

## Contract before construction

There are no source `out` parameters and no `yield` iterators. The LINQ range over a clone's source
parameters, the range over the slot's bounds and the two member loops are consumed at once, so indexed
loops replace them and no laziness is observable. The record copies are all of `MemberModifiers`, a C#
value record with value equality. They stay in the adapter, which copies only the named members.

Everything below lives for one call. Entities, nodes, scopes and bounds are borrowed and compared by
reference. Nothing here is a key or part of the finished model.

| C# decision | Mist contract | Order, failure and identity |
|---|---|---|
| `SetModifiers` for a newtype | `NewtypeModifiers(MemberModifiers source, MemberModifiers written, bool declaresReadonly)` | Runs before any type is completed. The written declaration gives the accessibility. Readonly is the source's or a declared one. Every other bit is the source's. |
| `IsWithheld` | `ConcreteDeclaration.Build(TypeBodyDeclarationNode, IConcreteSite)` | Ask whether the holder is projected, then whether the body copies. Only then create or reuse the holder's copied slot and bind it in the nested scope, even when the type is withheld. |
| `BuildDeclaration` | the same call | Bases, then the modifiers are read once, then attributes, then the intrinsic reservation. The Standard assembly and a clone are exempt. |
| Clone constraint targets, a `ToDictionary` | `Rename(string, ITypeParameter)`, `ResolveRenamed()` on the site | Source parameter order. An argument counts only when it is one of the clone's own parameters. A scope without arguments takes the ordinary path. |
| `BindCloneDiscipline` | `ITypeParameter? ConcreteDeclaration.CloneSlot(IMistType element, ITypeParameter? origin, IReadOnlyList<ITypeParameter> own)` | A parameter is its own origin. Absent when the clone does not declare the origin. |
| Projected bounds | `DisciplineProjection.Project(ITypeParameter, MemberModifiers, IProjectionSite)` | Refuse a written discipline. Add `class` for a live view. Replace `relevant` by the projection's reading at the end of the list. Share the bounds that are neither `owned` nor `relevant` with the copied slot, as the same objects. Set the modifiers last, from the ones read after the bases. |
| The reading | `TypeParameterConstraintKind? DisciplineProjection.Reading(SubstructuralDiscipline?, OwnershipKind, bool isOrdinary, bool isUndisciplined)` | Absent keeps the bounds as written. |
| `BuildMembers`, `ResolveMember` | `ConcreteMembers.Build(TypeBodyDeclarationNode, IConcreteMemberSite)` | Written order. The whole-type region opens first. A group's members join the group's region and not the whole one. A region is named by its index in the type's list. The entry point is checked after each method. An associated type is refused and the rest still build. |
| `ResolveField` | `FieldPlan(FieldDeclarationNode, MemberModifiers)`, `OwnershipKind FieldPlan.Written(OwnershipSpecifierNode?)` | The adapter resolves and validates before it reports async, then intrinsic. The initializer node is the written one. |
| `ResolveDefaultBlock`, `ResolveNestedOverrides` | `DefaultEntries.Build(DefaultBlockDeclarationNode, IDefaultEntrySite)` | The first block wins and each later one is refused before its entries are read. Nested overrides precede the resolution of their binding's type. A failed type keeps its entry. |
| Storage conditions, spread stems | `BindStorageConditions()`, `ValidateSpreads()` on the site | After every member, in that order. |

A repeated name in a cloned source's parameter list means its first declaration, as it does in the source.

## Beside the path

Member builders, `CopyingMembers`, clone matching, the constraint algorithms, the packed layout, default
dependencies and Stage 5 rules are called and not changed. `PackedRegionBuilder` still decides which
members take storage, and `MemberTypeBuilder` still judges the entry point's shape, since abstracts use it
too. `MemberTypeBuilder.ResolveOwnership` forwards to `FieldPlan.Written`.

## Bridge lifetime

| File | Role | Removed when |
|---|---|---|
| `ConcreteDeclaration`, `DisciplineProjection`, `ConcreteMembers`, `DefaultEntries` and `FieldPlan`, each `.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `ConcreteTypeBuilder.Site.cs` | Entity reads and writes, diagnostics and calls to the member builders | Those entities, builders and the diagnostic bag are Mist's |
| `ConcreteTypeBuilder.cs` | Modifier copies and the field's resolution, validation and construction | Modifier records, scopes and fields are Mist's |

## Cost

Measured on Apple arm64, .NET 10, Debug assemblies, with `GC.GetAllocatedBytesForCurrentThread` over 50,000
builds of one parsed declaration after 2,000 warm-ups, less the same loop that only creates the `ClassType`.
The base is c62f385b7.

| Declaration | Base | Seed twin | Mist |
|---|---|---|---|
| No members | 743 B | 775 B | 775 B |
| Four fields | 14,416 B | 14,448 B | 14,448 B |
| A packed class with a packed group and a skip | 13,640 B | 13,672 B | 13,984 B |
| One field and a default block with a binding | 7,128 B | 7,160 B | 7,160 B |
| A projected class with `class, relevant` | 2,703 B | 2,663 B | 2,663 B |

The adapter is one object per type. The projected case saves the LINQ range over its bounds. The packed row's
extra 312 B on the Mist build was not separated: that build also reads Storm's Mist syntax, whose children the
packed length reader walks.

## Proof

| Claim | Where |
|---|---|
| The reading, a clone's slot and a field's tier | `ConcreteTypePlanTests`, Tier 1 |
| Slot edits, shared bounds, withheld types, regions, defaults and recovery | `ConcreteTypeBodyConstructionTests`, Tier 2. They also pass on the base |
| Clones of repeated parameter names | `NewtypeDeclarationPairingTests`, Tier 2 |
| Everything else is unchanged | The full suite on both builds |
