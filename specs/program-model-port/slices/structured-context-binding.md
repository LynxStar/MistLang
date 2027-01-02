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

## Cost

Apple arm64, .NET 10.0.13, Debug compiler assemblies. Bytes per call on the calling thread, averaged over 20,000 calls of
the `StatementBinder` entry points after 3,000 warm-up calls. Each call includes a fresh outer `BodyScope` and
`BindingContext`, and `source` is an `Int32` local.

| Statement | C# at fca5013cd | Seed build | Mist build |
| --- | ---: | ---: | ---: |
| `source;`, offered to `BindWithDeclaration` and left | 864 | 864 | 936 |
| `with var a = source;` | 2,352 | 2,408 | 2,552 |
| `with Int32 a = source;` | 4,087 | 4,143 | 4,287 |
| `with Int32 _ = source;` | 3,858 | 3,914 | 4,058 |
| `with source;` | 2,120 | 2,176 | 2,320 |
| `with (var a = source) { }` | 2,376 | 2,432 | 2,576 |
| `with (source) { }` | 2,144 | 2,200 | 2,344 |
| `Int32 a = source;` | 3,933 | 3,965 | 4,037 |
| `var a = source;` | 2,192 | 2,224 | 2,296 |

The steps object is the added allocation: 56 B for a context and 32 B for an initialized ordinary local. A statement that
is no context declaration makes none. The Mist build differs from the seed build by 72 B for each `BodyScope` a row
creates, the outer one included, so this slice adds nothing of its own there.

## Proof

| Claim | Where |
| --- | --- |
| The order of each form, its name, key, failure, body and anchors, and the statements that are left to the list | `StructuredContextPortTests`, Tier 1, on recorded steps |
| The selected assembly decides, and the compiler holds no twin beside it | The same class, Tier 1 |
| Shadowing, conversion for a written key only, captures, target restoration and failures without a second report | The same class, Tier 2, and `DeclaredTypeFailureBindingTests` |
| Nested tails, discard and push, and the plain block's own scope | `StructuredContextBindingTests`, `LocalDeclarationPortBindingTests` and `StatementBinderDecisionTests`, Tier 2 |
| Local functions in a tail | `LocalFunctionBindingTests`, Tier 2 |
