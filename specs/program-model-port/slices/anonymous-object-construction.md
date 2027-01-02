# Slice: anonymous object binding and construction

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4986. It keeps
Requirements 1 to 4 and 10 of [anonymous-types](../../anonymous-types/requirements.md).

**Path.** The first half starts where `ExpressionBinder` gives an anonymous literal to `AnonymousObjectBinder.Bind` and
ends where that method builds the final expression. The second starts where `TypeInterner.GetOrCreateAnonymousType`
misses and ends when the `AnonymousType` holds its fields and names. Binding a value, reporting, the interner and its
key stay with their owners.

## Mapping

The path has no source `out` parameter and no record copy. It had one iterator. "Borrowed" means the helper stores the
reference it was given and never copies or changes it.

| C# operation | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `Members(list)` | iterator | Inline in `AnonymousMembers.Bind`, by index | Borrows the syntax | The written nodes, first member then the rest | None | Still one member at a time, so nothing after a refusal is read. No enumerator |
| `Name(member)` and `Tail(projection)` | static methods, type switch | `static string? AnonymousMembers.NameOf(AnonymousPropertyNode member)` | Pure | The written text | Absent unless the member is written with a name, or its projection is a bare identifier or ends in `.M` or `?.M` | Syntax only, before the value binds. No allocation |
| The loop of `Bind` | effectful method | `static AnonymousMembers? AnonymousMembers.Bind(AnonymousPropertyListNode list, IAnonymousMemberSteps steps)`, with `Names`, `Types`, `HasRepeat` | The result owns its two lists. Types are borrowed | Types by reference, in written order. Names compare case-sensitively | Absent at the first unnameable projection. `HasRepeat` marks a repeat and keeps every member | For each member: name, then repeat, then value. One result and two lists |
| `BuildFields` | static method | `static IReadOnlyList<AnonymousFieldPlan> AnonymousTypePlan.Fields(names, types)`; `readonly struct AnonymousFieldPlan`: `Name`, `Type`, `Ownership`, `Access` | The entity reads the list once | Types by reference, in order. The struct is never compared | None | Eager. One list more than before |
| `BuildName` | static method | `static string AnonymousTypePlan.Spell(names, types, bool qualify)` | Pure | Value | None | Only the requested name of each type is read |

## Kept as they were

- An unnameable projection is refused at the projection, and the literal is an error without children. Earlier values
  have already bound and may have reported. That value and all later ones do not bind.
- A repeat is refused at the repeating member, before its value binds. All values bind and become the error's children.
- A refused literal interns no anonymous type.
- No member sees the literal's target type. The target and its failure flag are restored after each value.
- `AnonymousType` copies the member names, so a caller's later change to its list does not reach the type.

## What the contracts do not say

| Member | Reads or does |
|---|---|
| `IAnonymousMemberSteps.RefuseProjection(projection)` | MIST0416, at the projection |
| `IAnonymousMemberSteps.RefuseRepeat(member, name)` | MIST0688, at the member |
| `IAnonymousMemberSteps.BindUntargeted(value)` | `ExpressionBinder.BindExpression` or, for a projection, `PostfixBinder.BindPostfix`, under an absent target. The adapter keeps the bound value and answers its type |

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Construction/Binding/Expressions/AnonymousMembers.ProgramModelSeed.cs`, `Model/Types/AnonymousTypePlan.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `Construction/Binding/Expressions/AnonymousObjectBinder.cs` | Binds values, reports, interns and builds the final expression | Bound expressions, the binders and the diagnostic bag are Mist's |
| `Model/Types/AnonymousType.cs` | The entity: its scope, its name snapshot and its `Field` objects | The model entities are Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10, Debug assemblies, best of seven runs of 50,000 after warm-up. Binding is
a whole `AnonymousObjectBinder.Bind` over locals whose type is already interned. Construction is the entity alone. The
machine was shared, so the times are rough and the byte counts are averages per operation.

| Operation | C# at 660f444c0 | Seed twin | This contract, in Mist |
|---|---|---|---|
| Bind `new { a }` | 581 ns, 528 B | 529 ns, 536 B | 514 ns, 536 B |
| Bind `new { X = a, b }` | 1,063 ns, 704 B | 1,148 ns, 712 B | 1,097 ns, 712 B |
| Construct two members | 219 ns, 1,248 B | 268 ns, 1,472 B | 455 ns, 2,192 B |

Binding trades the iterator for the adapter and the result. Construction pays for the list of field plans, and in Mist
for joining the names, but only once for each distinct shape, when the interner misses.

## Proof

| Claim | Where |
|---|---|
| The name of each member form, binding order and dispatch, the stop at an unnameable projection, and each repeat at its member | `AnonymousMemberDecisionTests`, Tier 1 |
| The selected assembly holds the decisions, the binder implements its contract, and `Mist.Core` holds no twin beside it | The same class |
| Both names, field order, access, ownership and type references, and the name snapshot | `AnonymousTypeConstructionTests`, Tier 1. It passes unchanged on the C# it replaced |
| Diagnostics and their anchors, retained children, the target's restoration and case sensitivity through the binder | `AnonymousObjectBinderDecisionTests`, Tier 2. It passes unchanged on the C# it replaced |
| One type for one shape, and member access | `AnonymousTypeResolutionTests` and `ConstructedTupleAndAnonymousInterningTests`, unchanged |
| Everything else is unchanged | The full suite on both builds |
