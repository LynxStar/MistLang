# Structured context binding

[Port requirements](../requirements.md) and [design](../design.md) apply to this slice of
[structured context, requirements 1–2 and 4–6](../../structured-context/requirements.md). The
[declaration slice](declarations.md) supplies `TailForm`. The grammar's four `With*DeclarationStatement` and
`WithPushStatement` rules scope the rest of their list, and its two `With*BlockStatement` rules scope a written block.

## Path and contracts

`BodyBinder.BindList` offers each statement to `StatementBinder.BindWithDeclaration` with the statements after it, and
stops at the first one it accepts. `StatementBinder.BindStatement` routes the two block forms. Both reach
`StructuredContextBinding` through `ContextBinder`. `StatementBinder.BindKeyed` serves ordinary locals through the same
`Keyed` operation.

| Current form | Mist contract | Ownership, lifetime and identity | Order, failure and cost |
| --- | --- | --- | --- |
| The input extraction of `BindWithDeclaration` | `ContextDeclaration? Tail(StatementNode node)` | A readonly struct that borrows the declaration node, name token, written type and initializer of the syntax. Callers compare none of them. | `void` leaves the statement to the list. Discard and push have no name. Inferred and push have no written type. Nothing is bound yet, and nothing is allocated. |
| The `with (var x = e)` arm of `BindStatement` | `object VariableBlock(WithVarBlockStatementNode node, IContextSteps steps)` | The written block supplies both the body's node and its statements. | `Bind` with a name and no written type. |
| `BindWithBinding`, `WrittenKey` | `object Bind(ContextDeclaration declaration, BlockNode bodyNode, IReadOnlyList<StatementNode> body, IContextSteps steps)` | One steps object lives for one declaration and holds its captures, body scope and local. The statement keeps the local, the captures and the declaration node. The body borrows the enclosing block's node. | Resolve a written key with its captures, then bind the value, both in the outer scope. Open the body scope for every form. Publish a local only for a name, before the body is bound. Its type is the key or the value's own type. A failed key marks it failed without asking about the value. The value is its failure source and the name's span its position. |
| `BindKeyed` | `IFailureValue Keyed(ExpressionNode initializer, IMistType? key, bool keyFailed, IKeyedSteps steps)` | Borrows the syntax and key for the call. The value keeps its identity when nothing converts it. | Bind once under the key and its failure bit. Only a key admits a literal and then converts implicitly, after the target is restored. |
| `BindWithBlock` | `object Block(WithBlockStatementNode node, IContextSteps steps)` | The body is a nested block with its own scope, and the statement names no declaration. | Bind the value under the target already in force, then the block. |

The path has no source `out` parameter, iterator, record or record copy. `WrittenKey`'s named tuple is replaced by
`TypeResolution` and the captures the steps hold. `BodyBinder` already copies the remaining statements into a list for
each statement, and that list is borrowed here. Statements and blocks cross as opaque objects because their classes live
in `Mist.Core`. No model entity gains mutable state.

Pushing and restoring the target type stays one C# `using` block in `BindInitializer`, so that it is restored when
binding throws. Scope lookup, duplicate names, local functions of the tail and diagnostics remain with their services.

## Bridges

Paths are under `Source/Mist/ProgramModel/Construction/Binding`.

| File | Role | Removed when |
| --- | --- | --- |
| `StructuredContextBinding.ProgramModelSeed.cs` | The twin of the default build. Existing discovery excludes it from the variant. | The default build starts from a Mist compiler |
| `ContextBinder.cs` | The entry points of `StatementBinder`, and both steps contracts | Expression and block binding, scopes, the resolver, conversions and statement classes are Mist's |
