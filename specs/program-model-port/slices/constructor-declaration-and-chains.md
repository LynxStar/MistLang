# Slice: constructor declarations and written chains

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4981.
It keeps Requirement 8 of [class-inheritance](../../class-inheritance/requirements.md).

**Path.** The first half starts in `ConcreteTypeBuilder.Site`, which calls `ConstructorBuilder.Resolve`, and ends when the
constructor is in its type's list. The second starts in `BodyBinder`, once the parameters and context clauses are
declared and before any statement is bound, and ends at the `BoundChain` that `BoundDelegate.Install` stores and Stage 5
reads. Overload selection, conversions, ownership, the implicit chain of a constructor that writes none, and every other
path of `BodyBinder` stay with their owners.

## Mapping

The path has no source `out` parameter, iterator or `with` copy. `BindConstructorCall` answers with nested value tuples,
which the adapter takes apart. "Borrowed" means the helper stores no reference beyond the call and changes nothing.

| C# operation | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `ResolveChainKind` and the argument switch of `BindChainArguments` | static method, type switch | `readonly struct WrittenChain`: `Kind`, `Node`, `Arguments`; `static WrittenChain Read(ConstructorChainNode? node)` | Borrows the written nodes | The node and its list by reference. The struct is never compared | None. No chain is `None` without a node | One type test each. No allocation |
| The order of `ConstructorBuilder.Resolve` | effectful method | `void ConstructorDeclaration.Declare(ConstructorDeclarationNode node, IConstructorSteps steps)` | Borrows the node and the steps for one declaration | The adapter's one scope, parameter list and body reach the entity | Async, then a receiver tier, each alone at the declaration. Neither stops the declaration | Signature, static flag, constraints, refusals, entity, attributes, publication |
| The target of `BindChainArguments` | conditional | `IMistType? ConstructorChainBinding.Target(WrittenChain chain, IMistType? declaring)` | Borrowed | The base exactly as the type holds it, closed or not, or the declaring type itself | Absent for a base chain where no base resolved, and for a constructor without a type | No allocation |
| The routing and result of `BindChainArguments` | effectful method | `ChainResult ConstructorChainBinding.Bind(WrittenChain chain, IMistType? declaring, IChainSteps steps)` | The result owns its two lists. Entities are borrowed | `Selected` is the declaration, never a closed copy | Without a target the arguments still bind, untyped. A failed selection leaves one failure expression in their place | See below |
| The `BoundChain` type lists | `ConvertAll`, LINQ with a closure | `ChainResult`: `Selected`, `ParameterTypes`, `ContextTypes` | Owned by the result, then by the constructor | Types by reference, in declared order | Both absent without a target. With a target and no selection, parameter types are absent and context types empty | Eager, as before |

`Bind` keeps this order, since each step can intern a type: select, close the parameter types, then either keep the
failure or convert and settle ownership, then close the context types.

## Kept as they were

- The refusals do not depend on each other: an async constructor with a receiver tier is refused twice.
- A constructor refused for either is still published, with its body, chain and attributes.
- The chain's arguments are only recorded at declaration. They bind against the constructor's own parameters, outside
  the body, before its statements.
- An empty written chain keeps the constructor it selected and has an empty list of parameter types.
- An empty chain to a base that declares no constructor selects nothing and reports nothing.
- A missing base is reported where it is written, so the chain adds no second diagnostic.

## What the contracts do not say

| Member | Reads or does |
|---|---|
| `IConstructorSteps.ResolveSignature()` | `DelegateResolver.ResolveFullDelegate` in a new scope below the type's. Returns the modifiers |
| `IConstructorSteps.DeclaredThisTier` | The tier the `with` clauses gave, read after the signature |
| `IConstructorSteps.SetStatic`, `ResolveConstraints` | The flag of that scope, then the `where` clauses against its parameters |
| `IConstructorSteps.Refuse(refusal)` | MIST0323 or MIST0341, at the declaration |
| `IConstructorSteps.Create(chain)` | The entity and its context bindings |
| `IConstructorSteps.BuildAttributes`, `Publish` | Attributes in the type's scope, then the type's constructor list |
| `IChainSteps.BindUntyped(arguments)` | `ArgumentBinder.Bind` with no candidates |
| `IChainSteps.Select(target, arguments)` | `ExpressionBinder.BindConstructorCall`, reporting at the chain |
| `IChainSteps.Selected`, `HasFailure` | The two facts of the choice, read after `Select` |
| `IChainSteps.Close(type)` | The choice's substitution, over the program's interner |
| `IChainSteps.KeepFailure`, `Convert`, `SettleOwnership` | Replace the arguments with the failure, or with their converted and then owned forms |

Expressions, call forms and the written `ref` flags are still C# and never cross. The adapter holds them and builds the
`BoundChain` from them and the `ChainResult`.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Construction/Members/WrittenChain.ProgramModelSeed.cs`, `Construction/Members/ConstructorDeclaration.ProgramModelSeed.cs`, `Construction/Binding/ConstructorChainBinding.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `Construction/Members/ConstructorBuilder.cs` | Creates the scope and entity, runs the resolvers and reports | Scopes, member entities, the resolvers and the diagnostic bag are Mist's |
| `Construction/Binding/ConstructorChains.cs` | Runs argument binding, selection, conversion and ownership, and builds the `BoundChain` | Bound expressions, `CallForm` and overload selection are Mist's |

## Cost

On macOS arm64 with .NET 10, `GC.GetAllocatedBytesForCurrentThread` averaged over 20,000 iterations after 2,000
warmups, Debug assemblies, prebuilt syntax and host. Declaring is a whole `ConstructorBuilder.Resolve` and binding a
whole `BodyBinder.BindDelegate` over an empty body.

| Constructor | C# at 6cd3bd872 | Seed twin | Mist |
|---|---|---|---|
| Declaring `Holder(Int32 value)`, with any chain or none | 4,193 B | 4,305 B | 4,401 B |
| Binding it without a chain | 2,168 B | 2,168 B | 2,208 B |
| Binding `: this(value, value)` | 10,736 B | 10,696 B | 10,736 B |
| Binding `: base(value)` without a base | 3,920 B | 3,960 B | 4,000 B |

Each declaration and each written chain pays for one adapter object. The closures over the type lists are gone. The
constructor without a chain never enters the chain helper, so its 40 B on the Mist build come from other slices.

## Proof

| Claim | Where |
|---|---|
| Declaration order, independent refusals, publication after them, and the chain read from each written form | `ConstructorDeclarationDecisionTests`, Tier 1 |
| The target of each chain, the untyped path, and the order of closing, failure, conversion and ownership | `ConstructorChainDecisionTests`, Tier 1 |
| The selected assembly holds the decisions and the real consumers implement its contracts | The same two classes |
| Scope, attributes, contexts and constraints through `ConstructorBuilder`; closed bases, conversions, written `ref`, failure and a missing base through `BodyBinder` | `ConstructorChainConstructionTests`, Tier 2. It passes unchanged on the C# it replaced |
| Retained empty chains, constructor refusals and accessibility | `EmptyConstructorChainBindingTests`, `MemberBodyConstructionTests` and `ConstructorChainAccessibilityTests`, unchanged |
| Everything else is unchanged | The full suite on both builds |
