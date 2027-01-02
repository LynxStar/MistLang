# Type registration and top-level programs

[Port design](../design.md) · [Requirements](../requirements.md)

`CompilationUnitBuilder` calls `TypeBuilder.Build` once per unit, in unit order, with one builder per
compilation. [Generics requirements 6 and 7](../../generics-type-arguments/requirements.md),
[inferred namespaces](../../inferred-namespaces/requirements.md),
[top-level statements](../../top-level-statements/requirements.md) and
[generic discipline](../../generic-discipline-and-borrow-contracts/requirements.md) govern what is registered.

## Contract before construction

There are no source `out` parameters, `yield` iterators or `with` copies of plans. The statement range, the
bounds range and the prepended modes were LINQ sequences consumed inside the call, so loops replace them and
no laziness is observable. `MemberModifiers` is a C# value record: its one copy, for `intrinsic`, stays in the
adapter. `TypeBuilderResult` keeps its shape and its value equality.

Nodes, scopes and entities are borrowed and compared by reference. Names compare ordinally. A level, a variant
and the site live for one `Build`. Only the program count outlives it, and nothing here enters the finished model.

| C# decision | Mist contract | Order, failure and identity |
|---|---|---|
| The item walk, `ProcessBlockNamespace`, `ProcessNamespaceBody` | `TypeRegistration.Run(CompilationUnitNode, INamespaceLevel file, INamespaceLevel own, IRegistrationSite)` | Written order. A block's level is a child of the level it is written in, and a top-level block's is a child of the file, never of the file's own namespace. Repeated blocks get a level each. |
| `PublishTopLevel` | `Publish(IMistType)` on the site | After the type's nested types. Only the file's own types, a file-scoped body included. A repeated name publishes the later type. A variant is not published. |
| `StashExtension`, `StashConformance` | `EnsureNamespace(string)`, `DeferExtension(...)`, `DeferConformance(...)` | The namespace exists before the declaration is deferred. The pending record holds the level's scope. |
| `CreateMistType`, `RegisterNestedBodyType` and the three nested kinds | One private function per kind, over `Class`, `Struct`, `Abstract`, `Enum`, `Newtype` and `Alias` | Create, populate parameters, complete, project, then nest. An unknown declaration is MIST0289. An unknown keyword throws at the top level and is skipped when nested. |
| `BuildGenericName` | `string TypeRegistration.GenericName(string, TypeParameterListNode?)` | One comma fewer than the parameters. |
| `FinalizeRegistration` | private `Complete(...)` | Stamp the assembly, mark a class or struct intrinsic, register, refuse a duplicate, ensure the namespace, then attach or collect. A duplicate is still attached or collected. It is refused at its syntax, or at its assembly when it has none. |
| `TypeParameterPopulator.NamedLike` | `ITypeParameter? TypeRegistration.NamedLike(IMistType nested, IMistType owner, IParameterKinds)` | First match in parameter order. An alias never conflicts, nor does a dependent parameter that is not a pack. |
| Projection eligibility | `ITypeParameter? ProjectionVariants.Slot(IMistType, IProjectionRegistry)` | Absent unless a class with no declaring type has exactly one owned slot. The refusal leaves the ordinary type and its nested types in place. |
| Modes | `IReadOnlyList<ProjectionVariant> ProjectionVariants.Plan(TypeBodyDeclarationNode, string slot)` | Undisciplined variants first. `affine`, `linear` and `owned` remove them and the shared mode. `relevant` removes only the undisciplined ones. |
| Variant names | `string ProjectionVariant.NameOf(string source)` | The marker precedes the arity. |
| `SynthesizeTopLevelProgram` and its counter | `IMethod? TopLevelPrograms.Synthesize(CompilationUnitNode, INamespaceLevel, IProgramSite)` | After the item walk. Absent without statements, which does not advance the count. The type is created before `void`, `string` and the array are looked up, in that order, which fixes what is interned. |

Each variant has its own parameters, nested types and entry in the result, after its source. A nested projection
is refused again in every variant of its holder, because each variant registers the body anew.

`RegisterType` outside `Build` used the synthetic assembly. The site takes the assembly when it is created, so
that state no longer exists, and a new site per call replaces clearing the result list.

Mist cannot assign the init-only properties of `MemberModifiers` from an object initializer, so the program site
takes the accessibility and `static` as values.

## Beside the path

Parameter population, namespace names and imports, pending records, `CompilationUnitBuilder`,
`ExtensionBuilder`, later member construction, `ClassType.Project` and the driver's entry point checks are called
or left alone.

## Bridge lifetime

| File | Role | Removed when |
|---|---|---|
| `TypeRegistration`, `ProjectionVariants` and `TopLevelPrograms`, each `.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `TypeBuilder.Site.cs` | Entity and syntax allocation, scopes, registry writes, interning and diagnostics | Those entities, scopes, the interner and the diagnostic bag are Mist's |
| `TypeBuilder.cs` | The public entry, and the cast back to `TypeBuilderResult` | `CompilationUnitBuilder` is Mist's |

## Cost

Measured on Apple arm64, .NET 10, Debug assemblies, with `GC.GetAllocatedBytesForCurrentThread` around
`TypeBuilder.Build` alone, over 20,000 fresh models after 2,000 warm-ups. The base is bd15740c0.

| Unit | Base | Seed twin | Mist |
|---|---|---|---|
| One class | 2,296 B | 2,400 B | 2,400 B |
| A generic class with a nested class, enum and alias | 6,344 B | 6,272 B | 6,344 B |
| Two nested blocks and an extension | 4,120 B | 4,232 B | 4,232 B |
| A projected class with one nested class | 43,547 B | 43,595 B | 45,587 B |
| Two top-level statements | 2,888 B | 3,048 B | 3,048 B |

A unit pays for the site, its levels and the statement builder. The Mist build's extra 2 KB for the nine variants was
not separated.

## Proof

| Claim | Where |
|---|---|
| Variant names, arity names, and both duplicate locations with the order of completion | `TypeRegistrationPlanTests`, Tier 1 |
| Parameter conflicts | `TypeParameterNameTests`, Tier 1 |
| Order, publication, deferral, nesting, recovery, variants and numbered programs | `TypeRegistrationConstructionTests`, Tier 2. They also pass on the base |
| Everything else is unchanged | The full suite on both builds |
