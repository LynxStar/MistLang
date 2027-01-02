# Slice: callable body validation and receiver clauses

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4962.
It keeps Requirement 3.6 to 3.9 of [generic-discipline-and-borrow-contracts](../../generic-discipline-and-borrow-contracts/requirements.md),
Requirements 3 and 7 of [structured-context](../../structured-context/requirements.md), the receiver captures and tiers of
[ownership-v3](../../ownership-v3/requirements.md), and the intrinsic rules of the standard library.

**Path.** It starts in `DelegateResolver`, once `ModifierBuilder` and `ParameterBuilder` have answered, and ends at the
`ResolvedDelegate` or `ResolvedFullDelegate` a member builder reads. It covers which bodies and intrinsic members are
admitted, when a parameter is projected, and what each `with` clause does. Methods and constructors take the whole path.
Operators and cast operators have no clauses and stop after the body.

## Mapping

The path has no source `out` parameter, iterator or `with` copy. "Borrowed" means the helper stores the reference it
was given and never copies or changes it.

| C# operation | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| The projection loop, `ResolveBody`, `ValidateIntrinsicOrBody`, `ValidateIntrinsic`, `ValidateBodyRequired` | `List.ForEach` with a closure, static and effectful methods | `BlockNode? CallableDeclaration.Bind(CallableBodyNode body, bool isIntrinsic, IReadOnlyList<IParameter> parameters, IGenericDeclaration host, string memberName, ICallableSteps steps, ITypeReading reading)` | Everything is borrowed for the call | The written block node, which the caller wraps in one `Block` | Reported through `Refuse`. The block is returned even when refused | Every parameter is projected before the body is judged. No allocation but the enumerator of an intrinsic member's parameters |
| `IntrinsicMemberValidation.AdmitsBody` | static method, scope walk | `bool CallableDeclaration.AdmitsBody(IGenericDeclaration host, IHostScopes scopes)` | Borrowed | Not compared | None | The scope walk runs only for a class or struct that is not intrinsic |
| `ClrCatch.Declares` | static method, property pattern, scope walk | `bool CallableDeclaration.DeclaresCatch(IGenericDeclaration host, string name, IHostScopes scopes, ITypeReading reading)` | Borrowed | Names by value | None. A receiver not resolved yet is no catch | Name, block, namespace and receiver, then the scope walk |
| `ResolveWithClauses` and its local `captureParameter`, `MapOwnershipSpecifierToThisTier` | Value tuple result, closure, LINQ count | `ThisTier? ReceiverClauses.Bind(SyntaxNode node, ImmutableArray<WithClauseNode> clauses, MemberModifiers modifiers, IReadOnlyList<IParameter> parameters, IGenericDeclaration host, IReceiverClauseSteps steps, ITypeReading reading)` | The walk borrows its inputs for one callable. The caller owns the context list | Parameters by reference, found by name, first one first. A projected slot belongs to the class by reference | Each refusal is reported at its clause, and the walk goes on | In written order, so a context type's own diagnostics fall between the refusals. One object, and none without a clause |
| `RefThisTierRemedy` | static method | `string ReceiverClauses.TierRemedy(IGenericDeclaration host, IReceiverClauseSteps steps, ITypeReading reading)` | Pure | By the receiver's definition | An unresolved receiver is not owned | Asked only for a refused `with ref` |

## Kept as they were

- An intrinsic member with a body outside an intrinsic type is refused twice: for the body, then for the type.
- An intrinsic member of an abstract type is refused once, whatever its body.
- The last tier clause decides. Where it is `with ref`, the member has no declared tier, even after a valid clause.
- A retained parameter cannot be retained again, so a second capture of it is refused and the first stays.
- The same parameter in two `@discipline` clauses is refused at both, and nothing is retained.
- A projected capture needs a class and a parameter with no written modifier. The other captures admit structs and
  abstract types, and need a parameter whose own permission covers the retained mode.
- A capture word other than `borrow` and `frozen` retains nothing and is refused as an invalid capture.

The grammar makes `borrow` a keyword that `ReceiverCaptureClause` does not list, so `with borrow(value)` does not parse.
The rule for it is ported and tested on a built clause.

## What the contracts do not say

| Member | Reads or does |
|---|---|
| `IHostScopes.IsInStandard(host)` | Whether the nearest assembly scope is the Standard library. Scopes are still C# |
| `ICallableSteps.Project(parameter)` | `DelegateShape.Projected`, stored on the same parameter |
| `ICallableSteps.Refuse(refusal)` | The descriptor and its slots, at the declaration |
| `IReceiverClauseSteps.DeclarationOf`, `IsFlattened` | The two facts of a parameter that `IParameter` does not publish |
| `IReceiverClauseSteps.IsOwned(definition)` | `OwnedDeclarations.IsOwned`, the general ownership rule |
| `IReceiverClauseSteps.Retain(parameter, mode)` | Sets `RetainedOwnership` on the same parameter |
| `IReceiverClauseSteps.BindContext(clause)` | Resolves the type in the member's scope and appends the `ContextBinding` |
| `IReceiverClauseSteps.RefuseProjection`, `RefuseCapture`, `RefuseTier` | MIST0685, MIST0684 and MIST0561, at the clause |
| `IReceiverClauseSteps.Unrecognized(clause)` | Throws, as before. The parser makes no such clause |

## The bridge

| File, in `Construction/Members` | Role | Removed when |
|---|---|---|
| `CallableDeclaration.ProgramModelSeed.cs`, `ReceiverClauses.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `CallableSteps.cs` | Reads and changes the C# entities, resolves context types and reports | Parameters, scopes and the diagnostic bag are Mist's |
| `DelegateResolver.cs` | Runs the modifier and parameter builders, then the two helpers | The member builders are Mist's |
| `AdmitsBody` in `IntrinsicMemberValidation.cs`, `Declares` in `ClrCatch.cs` | Keep their signatures for the property builder and the call binder | Those callers are Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10, Debug assemblies, best of seven runs of 20,000 after warm-up. Each run
is a whole `ResolveFullDelegate`, modifiers and parameters included. The machine was shared, so the times are rough and
the byte counts exact. Both builds allocate the same.

| Member | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| `public Int32 Run(Int32 a) { }` | 3.8 µs, 3,432 B | 2.9 µs, 3,504 B | 2.7 µs, 3,504 B |
| `public Int32 Run(T a) with @discipline(a) with borrowed { }` | 3.2 µs, 3,224 B | 2.5 µs, 3,128 B | 2.7 µs, 3,128 B |
| `public intrinsic Int32 Run(Int32 a);` | 2.6 µs, 3,456 B | 2.7 µs, 3,504 B | 2.6 µs, 3,504 B |

The adapter is one object for each callable. The closures over the clauses and the LINQ count are gone.

## Proof

| Claim | Where |
|---|---|
| Which bodies are admitted, in what order parameters are projected and refusals made, and the two exceptions | `CallableDeclarationTests`, Tier 1 |
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | The same class |
| What each permission lends, every condition of a capture, clause order, tiers and remedies | `ReceiverClauseTests`, Tier 1 |
| The parameter the member keeps is the one changed; numbers, positions and contexts through `MethodBuilder` | `ReceiverClauseConstructionTests`, Tier 2 |
| Messages, constructors, operators and the Standard exceptions through the builders | `MemberBodyConstructionTests`, `MemberShapeRefusalCoverageTests`, `CastOperatorConstructionTests`, `OperatorAttributeTests` and `ClrCatchBindingTests`, unchanged |
| Everything else is unchanged | The full suite on both builds |
