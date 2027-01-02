# Namespace construction and imports

This slice starts with Storm syntax in namespace and compilation unit construction.
Registration stays in the existing builders. After registration (including ambient
and later files), validation reads the same model before binding. It never resolves
types or reconstructs namespaces.

## Contract

There are no source `out` parameters or `yield` methods. The iterator pipelines
below already end in eager snapshots. All inputs are borrowed for the call unless
the table specifies a longer lifetime.

| C# form | Mist signature | Ownership and equality | Failure and evaluation cost |
|---|---|---|---|
| QualifiedNameHelper.Build | `string Build(QualifiedIdentifierNode qualifiedId)` | String value from token lexemes | Default or empty tail returns the head. Skip empty tail lexemes. One pass with a builder for multiple tokens |
| BlockNamespaceName.Build | `string Build(BlockNamespaceNamespaceDeclarationNode declaration, string parentNamespace)` | String value, no model mutation | Empty parent keeps the declared name. Otherwise concatenate once, even for repeated segments |
| BlockNamespaceName.DeclaredIn, OfType and Select iterators | `ImmutableArray<string> DeclaredIn(CompilationUnitNode ast)` | Caller owns the ordered snapshot, including repeats | One builder and immutable snapshot. Visit top level and immediate file-scoped body only. Ignore non-block items and never descend into blocks. Empty if none |
| PendingUsing positional record | `class PendingUsing(UsingDeclarationNode directive, string namespaceName)` | One object per directive retained by the builder, borrowing the exact node and name. Reference identity suffices since callers only append and read, never compare or copy | No failure or extra allocation |
| UsingValidation.Run | `void NamespaceImports.Run(IReadOnlyList<PendingUsing> pending, IReadOnlyList<IAssembly> assemblies, INamespaceImportSink sink)` | Live ordered inputs, same assembly references. Sink lives for one run | Check every file directive first. Report MIST0293 for each miss at its original node |
| WithdrawUndefinedGlobalUsings, Where and Distinct iterators | `void ValidateGlobals(IAssembly assembly, INamespaceImportSink sink)` | Per assembly, ordinal missing-name membership. Preserve accepted names including duplicates in input order | Scan globals against registered namespaces. Report MIST0294 and withdraw once per distinct miss in encounter order. Replace globals only on failure with an immutable snapshot. Temporary storage bounded by import count |

## Bridge lifetime

Under `Source/Mist/ProgramModel/Construction`, the twins
`Resolution/QualifiedNameHelper.ProgramModelSeed.cs`,
`Scaffolding/BlockNamespaceName.ProgramModelSeed.cs`,
`Scaffolding/PendingUsing.ProgramModelSeed.cs` and
`Scaffolding/NamespaceImports.ProgramModelSeed.cs` leave when bootstrap uses Mist by default.
`Scaffolding/UsingValidation.cs` supplies the model query, typed reports, scope
withdrawal and assembly write through the sink. Inline these calls and retire the
sink when the model, builder context and diagnostics are available in Mist.

## Cost and proof

A .NET 10 Release harness called the Debug helpers 100,000 times after 10,000
warmups on macOS arm64. Bytes are current-thread allocations per call.
Timings are single-run observations under shared host load.

| Input | Seed | Mist |
|---|---|---|
| DeclaredIn on a pre-parsed file-scoped namespace with blocks A.B (containing Skip) and C | 616 B, 417 ns | 440 B, 262 ns |
| Run with no file directives and one assembly importing A, X, X, B | 456 B, 274 ns | 456 B, 267 ns |

The first case returns A.B and C. The Mist loops avoid LINQ iterators.
The second uses a counting sink that rejects X, observes one withdrawal and
receives A and B without mutating the input. It includes the ordinal set and
retained snapshot, excluding diagnostic construction and scope updates.
The sink withdraws during the scan since scope imports do not affect the model's
namespace query. The assembly array changes only after the scan.

`NamespaceImportTests` checks assembly selection, token composition, block order,
late registration, directive locations and per-project withdrawal. The existing
construction and validation suites cover lookup identity and binding after withdrawal.
