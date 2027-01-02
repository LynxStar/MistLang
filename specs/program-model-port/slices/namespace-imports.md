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
