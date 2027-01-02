# Slice: operator and cast operator declarations

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4973.
It keeps Requirements 5 and 6 of [cast-operators](../../cast-operators/requirements.md) and Requirement 3 of
[generic-constraints](../../generic-constraints/requirements.md).

**Path.** It starts where `ConcreteTypeBuilder` hands a declaration to `OperatorBuilder.Resolve`
or `CastOperatorBuilder.Resolve`, and ends where the entity joins its type. It covers which declarations a clone omits,
what a symbol means, every step and its order, each refusal, the source of a cast, and whether the entity is registered.
Choosing an operator or a cast at a use site is [another](operator-selection.md) [path](cast-operator-selection.md).

## Mapping

The path has no source `out` parameter, iterator or `with` copy. Everything is borrowed for the call: the helper keeps
no node, entity or adapter, and compares none of them.

| C# operation | Form | Mist contract | Failures | Evaluation and allocation |
|---|---|---|---|---|
| `OperatorBuilder.Resolve` | instance method | `void OperatorDeclarations.Construct(OperatorDeclarationNode node, bool hostIsClone, IOperatorSteps steps)` | Every refusal is reported and the operator is registered all the same | Clone test, symbol, type parameters, return type, signature, refusals, entity, constraints, attributes, registration |
| `CastOperatorBuilder.Resolve` | instance method | `void OperatorDeclarations.ConstructCast(CastOperatorDeclarationNode node, ICastOperatorSteps steps)` | With no parameter nothing is created. With several, the first is the source | Signature, target type, refusals, entity, attributes, registration |
| `ReturnsResult` and the `intrinsic` test beside it | static method, `is var`, LINQ with a closure | `bool OperatorDeclarations.IsOmittedFromClone(OperatorDeclarationNode node)` | None | Asked only for a clone. The name is read before the modifiers. A dotted name builds one string |
| `GetParameterCountErrorArguments` | Switch over an `ImmutableArray` | `int[]? OperatorDeclarations.ExpectedCounts(OperatorKind kind, int count)` | Absent when the count fits | One array, only for a refusal |
| `MapOperatorSymbol` | Switch that throws | `OperatorKind? OperatorDeclarations.KindOf(OperatorSymbolNode symbol)` | Absent for a symbol with no kind, which `Unrecognized` throws for, as before | Once for each declaration, where it was twice |
| `ResolvedDelegate`, as the rules read it | record struct | `readonly struct OperatorSignature`: `Modifiers`, `Parameters` | None | No allocation. `Parameters` is the list the entity will own |

## Kept as they were

- A clone omits an operator whose first written return constituent is named `Result`, or ends in `.Result`. The name is
  compared as written and is not resolved, so type arguments and a following `| void` do not matter. An `intrinsic`
  operator stays. An omitted one resolves nothing and reports nothing.
- The refusals come in the order `static`, `async`, parameter count, after the diagnostics of the types and the body and
  before those of the constraints and the attributes.
- An operator resolves its return type before its parameters. A cast resolves its target after them.
- `!` takes one operand, `-` one or two, and every other symbol two.
- An operator's scope is static when its modifiers are, whether or not it was refused.
- Type parameters are created on a provisional operator, since the return type may name them, and belong to the
  registered one.

## What the contracts do not say

| Member | Does |
|---|---|
| `DeclareTypeParameters(kind)` | `TypeParameterPopulator` on the provisional operator, in the operator's scope |
| `ResolveReturn`, `ResolveTarget` | `ScopeResolver.ResolveWithFailure`. The adapter keeps the type and whether it failed |
| `ResolveSignature` | `DelegateResolver.ResolveDelegate`, then marks the scope static or not |
| `Refuse(refusal)` | MIST0333, MIST0323, MIST0331 or MIST0332, at the declaration |
| `RefuseCount(expected, count)` | MIST0334, with the expected counts joined by " or " |
| `Create` | The entity with its body, scope, host, syntax and failed return. An operator also takes the type parameters |
| `ResolveConstraints`, `BuildAttributes`, `Register` | The constraint resolver, the attribute builder, and the host's list |

## The bridge

| File, in `Construction/Members` | Role | Removed when |
|---|---|---|
| `OperatorDeclarations.ProgramModelSeed.cs` | Seed twin for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `Steps` in `OperatorBuilder.cs` and in `CastOperatorBuilder.cs` | Run the shared resolvers and create the C# entities | The resolvers, scopes and entities are Mist's |
| `OperatorRefusals.cs`, `OperatorBuilder.CountArguments` | Turn a refusal into its descriptor and slots | The diagnostic bag and its slots are Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10, Debug assemblies, best of seven runs of 20,000 after warm-up, several
times in alternating order. Each run is a whole `Resolve`. The machine was shared, so the times are rough and the byte
counts exact for each build.

| Declaration | Default build, before and after | Mist build, before and after |
|---|---|---|
| `static Int32 operator +(Int32 a, Int32 b) { }` | 6.5 µs, 10,056 B; 6.8 µs, 10,184 B | 6.7 µs, 10,248 B; 7.0 µs, 10,424 B |
| `static T operator +<T>(T a, T b) where T : class { }` | 3.5 µs, 5,504 B; 3.6 µs, 5,632 B | 3.6 µs, 5,744 B; 3.6 µs, 5,920 B |
| `static implicit operator Int32(Int32 a) { }` | 4.8 µs, 7,049 B; 4.7 µs, 7,169 B | 4.8 µs, 7,145 B; 4.9 µs, 7,265 B |
| `static Result operator +(Int32 a, Int32 b) { }` on a clone | 38 ns, 40 B; 64 ns, 336 B | 41 ns, 40 B; 68 ns, 336 B |

Each declaration has one adapter object. An omitted one pays for it and its scope before the clone test.

## Proof

| Claim | Where |
|---|---|
| Symbols, counts, omitted names, the order of every step, and what is not registered | `OperatorDeclarationTests`, Tier 1 |
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | The same class |
| Ownership of type parameters, body and syntax identity, scope state, failed types and the order across resolvers | `OperatorDeclarationConstructionTests`, Tier 2 |
| Slots, positions and messages through the builders | `OperatorParameterCountTests`, `CastOperatorConstructionTests`, `OperatorAttributeTests`, `MemberShapeRefusalCoverageTests` |
| Everything else is unchanged | The full suite on both builds |
