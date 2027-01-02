# Import and namespace scope lookup

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-5020. The
behavior is requirements 4 and 5 of [global-usings](../../global-usings/requirements.md) and requirements 5 to 7 of
[inferred-namespaces](../../inferred-namespaces/requirements.md).

**Path.** It starts when a file, assembly or namespace scope is asked for a name and ends at that level's own answer.
It covers which imports a level holds, which tier of them answers, which top-level type answers before them, and
whether a namespace answers a type or a nested namespace. The walk to the parent stays in `Scope`. Building and
validating imports is [namespace imports](namespace-imports.md), and the consumer is
[named type lookup](named-type-lookup.md).

The implementation is `Source/Mist.ProgramModel/Model/Scopes/ImportScopeLookup.mist`.

## Mapping

The path has no source `out` parameter, iterator or record copy. `LookupRequest` is a record struct that stays C#; the
slice reads only its name. "Borrowed" has the meaning the design gives it.

| C# form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|
| `ImportingScope.imports` | `class ImportList`: `Declare(name)`, `Withdraw(name)`, `Names` | One list per scope, mutable during construction | Names by ordinal value. A repeat collapses onto its first position, and a name declared again after withdrawal goes last | Withdrawing an absent name does nothing | `Names` is a live view, not a copy |
| `LookupImports`, `LookupTier` | `ImportAnswer ImportList.Lookup(string name, IImportLevel level)` | The level is borrowed for the call. The type is borrowed | Two hits conflict only when they are different objects | A conflict answers the level's error type, whether or not it can be reported | One `FindType` per import in order for source types. A second pass for projected types only after a miss. Neither pass stops early, since a later import can conflict |
| The two namespace locals of a conflict | `class ImportConflict`: `First`, `Last` | The caller reports it and drops it | Not compared | The first match and the last import that differs from it | Allocated only for a conflict |
| A result that may need a report | `readonly struct ImportAnswer`: `Result`, `Conflict` | Lives for one call | Not compared | `Conflict` is absent for every other answer | No allocation |
| `FileScope.topLevelTypes` | `class TopLevelTypes`: `Declare(name, type)`, `Replace(replaced, replacement)`, `Lookup(name, imports, level)` | One table per file. Types are borrowed | Replaces only the identical object held under that name | None | An own type answers without any `FindType` |
| `NamespaceScope.LookupSelf` | `LookupResult NamespaceLookup.Resolve(string namespaceName, string name, INamespaceLookup level)` | Pure | Keeps the type object found | `NotFoundResult` | The type first. The nested name is built and probed only after a miss, and an empty namespace adds no dot |

`FileScope` no longer fills a `CandidateSet`: its table holds one type per name, so there was never a choice to make.

## Bridge

| File | Role | Removed when |
|---|---|---|
| `ImportScopeLookup.ProgramModelSeed.cs` | Seed twin for the default build | The default build starts from a Mist compiler |
| `ImportingScope.cs`, `FileScope.cs`, `AssemblyScope.cs` | Implement `IImportLevel` over the C# model. Report a conflict at the request's node, in the request's bag when it has one | Scopes, the model's type registry and typed diagnostics are Mist's |
| `NamespaceScope.cs` | Implements `INamespaceLookup` and creates `NamespaceResult` | The same, and `NamespaceResult` is Mist's |

Each scope passes itself as the level, so a lookup allocates no adapter.

## Cost

Measured on arm64 macOS with .NET 10.0.13: a Release harness over the Debug compiler assemblies, 500,000 calls after
50,000 warm-up calls, best of five. The file and its assembly each import the same two namespaces. Before is
73797eb76. Times were taken on a shared host.

| Lookup | Before | Seed | Mist |
|---|---|---|---|
| A file's own type | 384 B, 136 ns | 56 B, 33 ns | 56 B, 36 ns |
| A source type through an import | 272 B, 119 ns | 120 B, 98 ns | 120 B, 91 ns |
| A projected type through an import | 368 B, 165 ns | 216 B, 157 ns | 216 B, 143 ns |
| A conflict without a node | 272 B, 126 ns | 152 B, 102 ns | 152 B, 102 ns |
| A miss in the file and its assembly | 632 B, 342 ns | 480 B, 304 ns | 480 B, 321 ns |
| A type of a namespace | 88 B, 32 ns | 88 B, 32 ns | 88 B, 31 ns |
| A nested namespace | 120 B, 44 ns | 120 B, 44 ns | 120 B, 46 ns |

The saving is the `CandidateSet` a file lookup used to build.

## Proof

| Claim | Where |
|---|---|
| Insertion order, collapse, withdrawal, the live view, tier order, probe counts, conflict names, reference identity, own types first, the namespace order and the empty prefix | `ImportScopeLookupTests`, Tier 1 |
| The report's bag and location, and the assembly asked only after the file misses | `ImportScopeLookupTests`, Tier 2 |
| The selected build supplied the decisions, and the Mist build holds no C# copy | `ImportScopeLookupTests.TheSelectedBuildSuppliesEveryDecision` |
| The scopes still answer as before | `ImportingScopeTierTests`, `ScopeResolverAmbiguityTests`, `ScopeResolverNamedLookupFallbackTests`, `UsingResolutionTests`, `NamespaceImportTests` |
