# Constraint clause resolution

The path runs from method, operator, alias and clone construction through
`Construction/Resolution/ConstraintResolver` to the parameter's bound list or predicate.
Associated type slots enter at `ResolveConstraintList`. Generic constraints 3–4,
ad hoc refinements 4, variadics 11 and the generic discipline rules govern registration.
Satisfaction, closure storage and later judgments stay with their owners.

## Contract map

There are no source out parameters, records or record copies here. Dictionary
`TryGetValue(out ...)` calls are CLR interop. The clause/target value tuple becomes
a range referencing its target's pending group. No consumer compares those tuples.
All state below is local to one construction call. Entities, scopes, nodes and the
live constraint lists are borrowed. No plan becomes part of the finished model.

| Entry or form | Mist signature and ownership | Equality, failure and order |
|---|---|---|
| Generic lookup | `ConstraintClauses.Generic(IReadOnlyList<WhereClauseNode>, IReadOnlyList<ITypeParameter>, IConstraintSite)` | First ordinal name match. Report unknowns before binding. Remember each initial count and validate each written range in order, including repeated clauses. |
| Refinements | `Refinements(clauses, types, values, allowsStorage, repeated, site)`, `Repeated(clauses, repeated)` | Storage errors first. Ordinal names, repeated nodes by reference. A type parameter shadows a value. Only dependent parameters and values retain predicates. |
| Clone dictionary lookup | `Renamed(clauses, repeated, site)`, `ITypeParameter? RenamedTarget(string)` | Absent mappings and repeated predicates are silent. Group first clauses by parameter identity. Validate once in mapping order at the first mapped clause or declaration. Mark repeated names invalid and complete recovery bounds afterwards. |
| `EnumerateConstraints` iterator | `ConstraintBatch.At(ConstraintListNode, int)`, `Direct(ConstraintListNode, ITypeParameter, IConstraintSite)` | Index zero is the head. Direct binding reads one node at a time without a copy. Pending groups own a bounded list of node references, in clause order, with no iterator or flattened LINQ grouping. |
| Pending completion | `ConstraintBatch.Complete(ITypeParameter, Standard.Func<bool>)` and `Finish()` | First encounter orders groups. Reserve the cursor and insertion position before nested lookup. Stop only after inserting and testing the predicate. An absent group delegates to the previous completer. Exceptions propagate through restoration in finally. Pack scopes belong to their group. |
| Validation | `int ConstraintValidation.Validate(ITypeParameter, SyntaxNode?, int, int, IConstraintSite)` | Return the exclusive end after duplicate removal. Classify constructed definitions but report the original type. Report duplicate and value errors during the scan, then base and constructor checks and the six ordered conflict pairs. Duplicate keywords and redundant constructors alone leave validity intact. |

## Bridges and cost

* `ConstraintResolver.cs` retains caller signatures, syntax and entity access, reference sets,
  scoped completer installation, nested resolution, constructor and type construction,
  mutation and typed diagnostic transport. Remove it when those builders, scopes,
  diagnostics and entities are available in Mist.
* `ConstraintClauses.ProgramModelSeed.cs`, `ConstraintBatch.ProgramModelSeed.cs` and
  `ConstraintValidation.ProgramModelSeed.cs` supply the default compiler until it
  bootstraps from Mist. The Mist build excludes all three by file discovery.

On Darwin arm64, a Release harness over Debug net10.0 assemblies measures
`GC.GetAllocatedBytesForCurrentThread` over 50,000 calls after 2,000 warmups.
Reuse one parsed `where T: class, readonly, owned`, resolver, scope and target,
clearing its list between calls. At 4d592719 generic resolution allocates
1,864 B per call and direct list resolution 312 B.
The seed twin uses 992 B and 280 B respectively. Both paths retain class,
readonly and owned in that order. The measurements include binding and validation
and exclude construction of the syntax and model fixture.

## Proof

`ConstraintResolutionTests` covers ordinal lookup directly and exercises
validation after removal, clone recovery and nested completion through the resolver.
`TypeSlotThroughTypeParameterTests` covers reentrant insertion order.
`ConstraintClauseTargetTests` and `ConstraintKeywordValidationTests` pin the
diagnostic arguments, anchors and resulting entities on both builds.
