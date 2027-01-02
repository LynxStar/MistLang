# Branch and loop statement binding

[Port requirements](../requirements.md) and [design](../design.md) apply to this slice. Its task is MIST-5010. The
grammar's `IfStatement`, `ElseClause`, `WhileStatement`, `ForStatement`, `ForInitializer` and `ForeachStatement` rules
give the forms. [Pattern matching](../../pattern-matching/requirements.md),
[iterators and enumerables](../../iterators-enumerables/requirements.md) and
[flow-sensitive inference](../../flow-sensitive-refinement-inference/requirements.md) give the scopes and facts.

**Path.** It starts where `StatementBinder.BindStatement` has recognized an `if`, `while`, `for` or `foreach`, and ends
with the bound statement. It covers which scope each part is bound in, in which order, what the guarded scope learns,
and what the iteration variable is. Operand facts, local declarations, exchanges, sequence elements, loop members,
lookup, conversion and failure provenance are services it asks.

## Mapping

The path has no source `out` parameter, iterator, record or record copy. Syntax, types and expressions are borrowed for
one synchronous call and keep their reference identity. Nothing here is compared by value except the discard's name.

| C# helper | Mist contract | Ownership, lifetime and identity | Order, failure and evaluation |
|---|---|---|---|
| `BindIf` and its `else` switch | `IBoundStatement BranchBinding.BindIf(IfStatementNode node, IGuardSteps steps)` | The statement owns its two branches. An `else if` is the nested statement itself | Condition, block, then the `else` clause, each bound once. A nested `if` starts from the enclosing scope and learns nothing from the outer condition, as before |
| `BindElseBlock` | In `BindIf` | A new scope under the enclosing one | The scope learns that the condition is false before its block is bound |
| `BindWhile` | `IBoundStatement BranchBinding.BindWhile(WhileStatementNode node, IGuardSteps steps)` | As the first branch of an `if` | As the first branch of an `if` |
| `BindConditionInto`, and the lines `BindIf` and `BindWhile` shared | Private `Guarded`, which returns `readonly struct GuardedBlock`: `Condition`, `Body`, `ConditionBinds` | The struct lives until the statement is made | Open the scope, enter it, bind the condition, leave it, convert, count the locals, learn that the condition is true, then bind the block. The count is taken before the block can declare anything |
| `AsCondition` | `IFailureValue BranchBinding.AsCondition(IFailureValue condition, IClosingScope scope, IConditionSteps steps)` | The value keeps its identity when no declared operator converts it | Looks `Boolean` up after the condition is bound. The scope is where the conversion's closing is recorded |
| `BindFor` | `IBoundStatement LoopBinding.BindFor(ForStatementNode node, IForSteps steps)` | One scope holds the initializer's local, and the body has a scope of its own under it | Initializer, condition, iterator, body, in the loop's scope. The enclosing scope returns after the body. An omitted part is absent |
| `BindForInitializer` | `IBoundStatement LoopBinding.Initializer(ForInitializerNode node, IClosingScope scope, IForSteps steps)` | The declaration keeps the captures of its written type | A written type is resolved before its initializer is bound. Both take forms go to the exchange binder. An unknown form is unsupported at the initializer, not at the loop |
| `BindForEach` | `IBoundStatement LoopBinding.BindForeach(ForeachStatementNode node, IForeachSteps steps)` | The iteration scope holds one local, and the body has a scope of its own under it | The collection is bound in the enclosing scope. A written type is resolved first, in the iteration scope. Then publish, body, element conversion, loop members |
| The iteration variable's initializer | `readonly struct IterationVariable`: `Name`, `Type`, `TypeIsFailed`, `IsFailed`, `IsDiscard`, `IsReadonly` | Holds the name token for its span. The local is made once from it | A failed written type and a failed collection stay apart |
| The inferred arm of `BindForEach` | Private `Inferred` | Pure but for one report | No element, or the error type as one, fails the variable. It is reported only for a collection whose type is not itself the error type, a rejected newtype or one that holds a reported failure. A collection of the error type fails the variable only when it was reported |

The element is asked again after the body, as before, because a written type does not ask for it earlier.

`ctx.Scope` is restored by an ordinary step, not in a `finally`, as it was. An exception ends the binding.

### Contracts that carry no decision

| Contract | What it is |
|---|---|
| `IBoundStatement` | An empty contract that the C# `Statement` implements, so a block or statement can be held and handed back |
| `IClosingScope` | The contract of the [closing registry](constraint-closure-recording.md), which every C# `Scope` has. It names a scope without reading it |
| `IConditionSteps`, `IBodySteps`, `IGuardSteps`, `ILoopBodySteps`, `IForSteps`, `IForeachSteps` | The services, one call each. One steps object serves one statement, with its nested `else if` chain, and holds the captures, local, conversion and members until the statement is made |

## Bridges

Paths are under `Source/Mist/ProgramModel/Construction/Binding`.

| File | Role | Removed when |
|---|---|---|
| `BranchBinding.ProgramModelSeed.cs`, `LoopBinding.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `BranchBinder.cs`, `LoopBinder.cs`, `BodySteps.cs` | The entry points of `StatementBinder`, and the steps | Expression and block binding, scopes, the resolver, conversions and the statement classes are Mist's |
| `StatementBinder.AsCondition` | Keeps the signature that the `switch` guard calls | The `switch` binder is Mist's |

## Cost

Apple arm64, .NET 10.0.13, Debug compiler assemblies. Bytes per `StatementBinder.BindStatement` call on the calling
thread, averaged over 20,000 calls after 3,000 warm-up calls. `items` is an `Int32` array.

| Statement | C# at ac6beecdb | Seed build | Mist build |
|---|---:|---:|---:|
| `if (flag) { }` | 1,592 | 1,624 | 1,696 |
| `if (flag) { } else { }` | 2,616 | 2,648 | 2,792 |
| `if (flag) { } else if (flag) { } else { }` | 4,208 | 4,240 | 4,456 |
| `while (flag) { }` | 2,928 | 2,960 | 4,120 |
| `for (;;) { }` | 1,928 | 1,968 | 2,256 |
| `for (var i = n; flag; n) { }` | 7,536 | 7,576 | 10,784 |
| `for (Int32 i = n; flag; n) { }` | 9,415 | 9,455 | 12,807 |
| `foreach (var x in items) { }` | 3,960 | 3,968 | 5,200 |
| `foreach (Int32 x in items) { }` | 5,487 | 5,567 | 6,943 |
| `AsCondition` alone | 256 | 280 | 280 |

The steps object is the added allocation: 32 B for a branch or `while`, 40 B for a `for`, up to 80 B for a `foreach`
and 24 B for a lone condition. An `else if` chain shares one. The Mist column includes the rest of the Mist frontend.

## Proof

| Claim | Where |
|---|---|
| The order, scope and result of each form, the facts of both branches, the count before the block, the initializer forms, the failure and report table, and the iteration variable | `BranchAndLoopPortTests`, Tier 1, on recorded steps |
| The selected assembly decides, and the compiler holds no twin beside it | The same class, Tier 1 |
| A pattern's name reaches its condition and block only; captures; the loop's name stays inside; one report for a failed loop | The same class, Tier 2 |
| Nested `else if`, expression initializers, flags enums, shadowing and failed written types | `StatementBinderDecisionTests`, `ForExpressionInitializerBindingTests`, `FlagsLoopBindingTests`, `LocalBindingContractBinderTests` and `DeclaredTypeFailureBindingTests`, Tier 2, unchanged |
| Everything else is unchanged | The full suite on both builds |
