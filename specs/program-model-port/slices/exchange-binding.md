# Exchange binding

[Port requirements](../requirements.md) and [design](../design.md) apply to the
standard expression and statement binders' calls to ExchangeBinder. The grammar
in Mist.storm and [ownership v3 §§8–9](../../ownership-v3/requirements.md)
distinguish replacement expressions, swap and take statements and four take
declarations. Stage 5 still judges whether a move is legal.

## Contracts

ExchangeBinding borrows syntax and IFailureValue expressions through
IExchangeSteps for one synchronous call. Types, locals, loans, expressions and
anchors keep reference identity. Token values retain the original name span.
Only operator and discard spelling use string equality. Statement results cross
as opaque objects because the concrete statements live in Mist.Core. No step
or scope is retained by a result.

| Source | Mist signature | Order, lifetime and failure |
| --- | --- | --- |
| Operand and OperatorBinder's rejectedTypeArguments out | ExchangeOperand Operand(VoidCoalescingNode, IExchangeSteps) | ReadWrite binds once at AssignmentTargets.AccessNodeOf under a scoped push. Return the expression and rejection bit by value after pop. Rebuild only narrowed local reads with the same node and local. The scope stays narrow for subsequent reads. |
| BindReplace | IFailureValue Replace(SyntaxNode, VoidCoalescingNode, ExpressionNode, IExchangeSteps) | Rejection returns that operand immediately. Bind the RHS under the contextual storage type and failed-type flag, restore context, then widen. Ask the loan service for the replacement target, admit literals then convert, and use the displaced referent or slot type for the result. Runtime evaluation remains the emitter's responsibility. |
| BindStatement and Widen | object Statement(ExchangeStatementNode, IExchangeSteps) | Left then right, once each. Swap widens both and produces Void. Existing take constructs the take first, widens destination then source, then admits and converts for the destination. Only local references in a body scope lose narrowing. |
| Taken | IFailureValue Taken(VoidCoalescingNode, IFailureValue, IExchangeSteps) | Build only the selected fill, absence for a type containing Void, default otherwise. Both fill and take retain the source syntax and storage type. |
| Both BindDeclaration overloads | object Declaration(SyntaxNode, IExchangeSteps) | Match typed or inferred statement or loop initializer, otherwise raise the original ICE. Loop forms supply no modifiers. Resolve a written type before reading the source. Widen after take, publish once at the name span. Keep the unconverted take as initializer and failure source. A failed type short-circuits prior failure inspection. |
| LocalVariable initializer | IExchangeSteps.Declare with node, token, type, flags, ownership and taken value | Mist selects declared or inferred type, discard, ref, readonly including readonly ref, written ownership and inference. The adapter sets both ownership fields and publishes the same local in the scope and statement. |

No source iterator, record copy or structural key occurs here. The existing
TypeResolution is a value. The C# out call ends at the ReadWrite adapter.
Push lifetimes stay inside C# using blocks, including exceptional exits.
Explicit widening calls replace the one- or two-element params array.
No new mutable state enters the finished model.

## Bridges

Remove ExchangeBinding.ProgramModelSeed.cs when the default bootstrap consumes
Mist. Remove ExchangeBinder.cs when the callers, scoped binding operations,
loan and conversion services, resolver, local publication and concrete model
constructors are available directly to Mist. Until then it adapts existing
entry points and executes individual operations on those entities.

## Cost and proof

A Release console harness on Apple arm64, SDK 11.0.101 and .NET 10.0.13,
invokes BindStatement on two Int32 locals in a reused BindingFragments scope.
Syntax and the call delegate are prepared before 2,000 warm-ups and 20,000
calls measured with GC.GetAllocatedBytesForCurrentThread against Debug
assemblies. Rounded bytes per call at e8e8afcd1 are 904 for swap and 1,224
for existing take.

| Integrated compiler | Swap | Existing take |
| --- | ---: | ---: |
| Default seed | 896 B | 1,216 B |
| Mist model and Storm | 944 B | 1,264 B |

These totals include all operand binding and model creation, so the difference
between builds includes the rest of the selected frontend. Both use one steps
object per exchange and return ExchangeOperand by value.

ExchangeBindingTests (Tier 1) checks the selected assembly and absence of a
duplicate in Mist.Core, early rejection, loan targets, conversion order and
failed declaration short-circuiting. ExchangeBinderDecisionTests and
ExchangeFragmentBindingTests (Tier 2) exercise the adapter, syntax identities,
narrowing lifetime, conversions, both fills, declaration forms and the
unexpected initializer invariant. ExchangeDecisionTests (Tier 1) and
ExchangeAnalysisBoundaryTests (Tier 4) cover the consuming rules and boundary.
