# Method declaration planning

`ConcreteTypeBuilder`, `AbstractTypeBuilder` and extension construction enter at
`MethodBuilder.Resolve`. Generic discipline requirements 4, 6 and 15, structured
concurrency requirements 1–2 and the generic constraints spec govern the path.
Callable resolution, clause registration, hosts, task construction and
signature rendering stay with their owners.

## Contract map

The path has no source out parameters, iterator methods or record copies. Its `TaskCombiner`
and `CopyAccess` enums become Mist enums with the same members and order. A plan is local
to one declaration, never a key and never part of the finished model. Entities, nodes and scopes
are borrowed and compared by reference. Names compare ordinally.

| Decision | Mist contract | Order, failure and identity |
|---|---|---|
| Form | `MethodShape.IsOmitted(CopyAccess)`, `IsStatic(MethodDeclarationNode)`, `ReturnsTask(MemberModifiers)` | An omitted copying member stops before name validation and reports nothing. A qualified member is never static. Only `async` wraps the resolved return. |
| Conditions | `MethodConditions.Select(CopyAccess, ImmutableArray<WhereClauseNode>, IMemberType?, IReadOnlyList<ITypeParameter>, IMethodReturnFacts, IMethodConditionSite)` | Copied slot first, then each bare `owned` clause on the projected slot, then the enclosing parameters in order of first mention. A method parameter of the same name shadows both. A projection that does not own its element omits the method. Consumed clauses leave `Remaining`, which otherwise keeps its order and node identity. |
| Return | `MethodReturns.Plan(MethodDeclarationNode, OwnershipKind, IMemberType?, MemberModifiers, IMistType, IMistType, IReadOnlyList<IParameter>, bool, IMethodReturnFacts)` | A written tier wins over a loan, a loan over a factory, and a factory over an owned projected result. The optional is read from the declared type and identity from the wrapped one. An invalid loan sets `RefusesLoan` and leaves `Lender` absent. |
| Factory | `MethodReturns.FactorySlot(IMemberType?, IMistType, IMethodReturnFacts)`, `int? FactoryLender(ITypeParameter, IReadOnlyList<IParameter>, IMethodReturnFacts)` | Holder and result share one projection source and the exact slot. A lender is the only parameter of that slot and has exactly the modifier the projection implies. |
| Combiner | `TaskCombiners.Classify(IMemberType?, string, MemberModifiers, int, IReadOnlyList<IParameter>, IMistType, IMethodReturnFacts)` | Only the `Standard` assembly's `Task<>`, a nongeneric static intrinsic and the exact array contract are marked. Every other shape is `None`. |
| Overload names | `OverloadNames.Assign(IMethod, IReadOnlyList<IMethod>, IMemberType?, IOverloadNameSite)` | Runs after the method is appended. A family shares name and signature, with unresolved signatures equal to each other. It is named only when conditions differ, by ordinal in declaration order, which reassigns the same name to earlier members. |

`IMethodConditionSite` creates, declares, resolves and assumes one condition at a time, so
a condition is visible in the method scope before its own bounds bind and is assumed only
after. The condition for a bare `owned` clause is neither declared nor assumed.
No observable sequence was lazy. Overload conditions were enumerated lazily without effects and
are now read once per member until the first difference.

## Bridges

* `MethodBuilder.cs` keeps syntax and entity access, resolution calls, scope and entity writes,
  attribute construction and typed diagnostics. Remove it when callable resolution,
  constraint resolution, scopes, diagnostics and method entities are available in Mist.
* `MethodReturnFacts.cs` reads projections, ownership, type identity and array elements from the
  C# entities. Remove it when `ClassType`, `TypeParameter` and those shared queries are Mist's.
* The `MethodShape`, `MethodConditions`, `MethodReturn`, `TaskCombiners`, `OverloadNames`,
  `CopyAccess` and `TaskCombiner` files ending in `.ProgramModelSeed.cs` supply the default compiler
  until it bootstraps from Mist. The Mist build excludes them by filename.

## Cost

On macOS arm64 with .NET 10, `GC.GetAllocatedBytesForCurrentThread` over 20,000 iterations
after 2,000 warmups, Debug assemblies, prebuilt syntax and host, whole `MethodBuilder.Resolve`:

| Declaration | C# at c62f385b7 | Seed twin | Mist |
|---|---|---|---|
| A plain method | 7,273 B | 7,337 B | 7,433 B |
| One condition on the enclosing parameter | 9,153 B | 8,577 B | 8,673 B |
| Two overloads apart in their constraints | 16,586 B | 15,850 B | 16,474 B |

A plain method pays for its plan and condition site. Mist boxes both sides of an enum
equality, so the two copy access checks every method makes compare integers.

## Proof

`MethodReturnPlanTests`, `TaskCombinerTests` and the factory test in `ProjectedStorageTests` call the
selected helpers directly at Tier 1. `MethodDeclarationConstructionTests` covers condition order and
identity, omission, loan anchors and overload groups through `MethodBuilder` at Tier 2, and
passes unchanged on the C# it replaced. `CopyingMemberTests`, `MemberBodyConstructionTests` and
`MemberNameConstructionTests` keep the remaining declaration behavior on both builds.
