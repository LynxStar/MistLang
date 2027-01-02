# Compilation unit routing and extension registration

[Port design](../design.md) · [Requirements](../requirements.md)

`ProgramModelBuilder` builds every parsed unit through `CompilationUnitBuilder.Build`. Much later, once all types
are resolved, `ExtensionBuilder.BuildAll` registers the extension blocks those units stashed. This slice decides
which assembly a unit belongs to, what its model unit records, which pending blocks are its own, how a block is
registered and what its carrier is called. [Project references](../../project-references/requirements.md) 3 and 5,
[inferred namespaces](../../inferred-namespaces/requirements.md) and
[extension methods](../../extension-methods/requirements.md) 8 to 10 govern the results.

## Contract before construction

There are no source `out` parameters, `yield` iterators or record copies on this path. `PendingExtension` is a C#
record used as a mutable object: nothing copies or compares one, and it stays in the adapter. `TypeBuilderResult`
is read and not changed. The spread that copied the imports becomes an immutable builder.

Sites live for one unit or one block. Nodes, assemblies, types and scopes are borrowed and compared by reference.
Names and paths are values. Nothing here is a key, and only the immutable plan's values enter the finished model.

| C# decision | Mist contract | Order, failure and identity |
|---|---|---|
| `CompilationUnitBuilder.Build` | `bool UnitConstruction.Build(IUnitSite site, ISourcePaths paths)` | Root, then assembly, then file scope, then namespaces. False when the namespaces are refused, before types, the unit, extension ownership or publication. Publication is last. |
| Missing root | `Root()`, `MissingRoot()` on the site | The adapter throws the same ICE before any assembly is looked up. |
| `ResolveAssembly` | `IAssembly UnitConstruction.Route(IAssemblyRoutes routes)` | A stdlib flag wins over an origin project. No origin means self. Each boundary asks for one assembly only. `Missing(UnitBoundary)` throws the ICE for an absent one. |
| Model unit metadata | `UnitPlan(string relativePath, IReadOnlyList<string> imports, bool hasTopLevelStatements, ImmutableArray<string> blockNamespaces)` | Read after the type walk. Imports are a snapshot in written order with repeats. |
| The pending range | `PendingCount()`, `Own(int index)` on the site | The count is taken just before the type walk. Every later index is this unit's and gets this unit and assembly. |
| `ComputeRelativePath` | `string SourcePaths.RelativeFolder(string? sourcePath, string? projectFolder, ISourcePaths paths)` | Empty for an absent path or folder, a path without a folder, and the project folder itself. Otherwise the platform's answer as it stands, parents and separators included. |
| `ExtensionBuilder.BuildAll` | `void ExtensionRegistration.BuildAll(Standard.IEnumerable<IExtensionBlockSite> sites, ISourcePaths paths)` | Source order. Each site is created when its turn comes, as the C# loop did. |
| `ExtensionBuilder.Build` | `void ExtensionRegistration.Build(IExtensionBlockSite site, ISourcePaths paths)` | Block, type parameters, receiver type, receiver local, carrier, the unit's list, members in written order, then the namespace registry. |
| Carrier ordinal and the absent unit | `ICompilationUnit? Unit()`, `UnitExtensions()`, `AddToUnit()` on the site | The ordinal is the unit's count before the block joins it. Without a unit the path is absent, the ordinal is zero and only the namespace learns the block. |
| The receiver registry | `OpenNamespace()`, `HasReceiver`, `AddReceiver`, `Register` on the site | The namespace is created after the members. Blocks accumulate per receiver object in source order. |
| `CarrierNames.For`, `Sanitize` | `string CarrierName.For(IMistType receiver, string? sourcePath, int ordinal, ISourcePaths paths)` | Strip the arity, take the file's stem, keep letters, digits and underscores by UTF-16 unit. An empty part is `X`. A leading digit gains `_`. |

An unrecognized member still throws through the adapter with the node's type name.

## Beside the path

`TypeBuilder`, `NamespaceBuilder`, the member builders, `ProgramModelBuilder`, extension ranking and the backend are
called or read and not changed. `BlockNamespaceName` is already Mist's.

## Bridge lifetime

Under `Source/Mist/ProgramModel`:

| File | Role | Removed when |
|---|---|---|
| `Construction/Scaffolding/UnitConstruction`, `Construction/Scaffolding/ExtensionRegistration`, `Model/SourcePaths` and `Model/CarrierName`, each `.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Construction/Scaffolding/CompilationUnitBuilder.cs` | File scope, model unit, pending records, lookups and ICEs | Scopes, the program model and `TypeBuilder` are Mist's |
| `Construction/Scaffolding/ExtensionBuilder.cs` | Extension scope and block, member builders and the namespace dictionary | Those entities and builders are Mist's |
| `Model/PlatformPaths.cs` | `System.IO.Path` for the running platform | Mist's library supplies paths |
| `Model/CarrierNames.cs` | The signature existing callers use | Its callers name `CarrierName` |

## Cost

Bytes allocated on the current thread per call, Apple arm64, .NET 10, a Release harness over Debug assemblies, 20,000
calls after 4,000 warm-ups (200,000 after 40,000 for the name). Each unit row builds a parsed unit into a new model, so it
includes the 5,616 B of that model and its context. The base is bd15740c0. The elapsed times varied more between runs
than between builds and are not reported.

| Operation | Base | Seed twin | Mist |
|---|---|---|---|
| A unit with two imports and a class | 9,808 B | 10,048 B | 9,944 B |
| A unit with two extension blocks and a class | 9,672 B | 9,856 B | 9,752 B |
| The same unit, then both blocks registered | 13,376 B | 13,824 B | 14,760 B |
| One carrier name | 384 B | 384 B | 904 B |

The seed's growth is one site and one plan per unit and one site per block. The extra 520 B of a carrier name on the
Mist build was not separated. It is paid once per extension block.

## Proof

| Claim | Where |
|---|---|
| Assembly choice and the absent assembly, the relative folder and carrier spellings on another platform's paths | `UnitRoutingTests`, Tier 1 |
| The four ICEs and no effect before them, the pending range across accepted and refused units, the import snapshot, own type parameters before the receiver, ordinals and a block without a unit | `UnitRegistrationTests`, Tier 2. They also pass on the base |
| Namespace refusal, metadata, accumulation and existing callers | `CompilationUnitConstructionTests`, `ExtensionRegistryAccumulationTests`, `CarrierNameTests` |
| Everything else is unchanged | The full suite on both builds |
