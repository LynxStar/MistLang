# Async operands and blocks

The four unary productions in Mist.storm enter AsyncOperandBinding.Bind from
OperatorBinder.BindUnary. The contract follows drop-semantics requirements 7 and 8
and func-async-auto-await-fix section 2.5. One written await consumes one layer.
There are no source out parameters, iterators, record results or record copies
on this path. The deferred occurrence is still taken from the diagnostic bag.

## Mapping

All entries are static. Values below are borrowed IFailureValue expressions,
types are IMistType references and steps are IAsyncOperandSteps for one call.
No syntax or entity is copied or used as a new key.

| Mist signature | Order, ownership and failure |
|---|---|
| IFailureValue Bind(UnaryNode node, IAsyncOperandSteps steps) | Dispatch by syntax. An absent hint or anything except ordinal `valuetask` selects Task. Only the selected branch binds. |
| IFailureValue Block(UnaryNode node, BlockNode body, bool valueTask, IAsyncOperandSteps steps) | Capture the target, bind in an async context with absent return and exit types. Restore all three enclosing fields even on exceptions before inferring the result. Look up Void only for missing inference. Construct the chosen family and retain the bound block and original unary node. |
| IFailureValue Operand(UnaryNode node, IAsyncOperandSteps steps) | Bind once under an absent target. Restore the target before inspecting the result. Only an implicit invocation can be peeled and only when TaskResult.Dropped identifies the receiver. |
| IFailureValue Functor(UnaryNode node, UnaryNode input, IAsyncOperandSteps steps) | Save target before binding. Return an existing unaliased task without target credit. Otherwise lift the original type into Task, rebuilding an optional around a constructed task only for a projected alias. Reuse the interner and original operand. |
| bool Gives(IMistType? target, IMistType task, IAsyncOperandSteps steps) | Missing target fails. Reference equality short-circuits conversion identity. No widening. |
| IFailureValue AwaitOperand(UnaryNode node, UnaryNode input, IAsyncOperandSteps steps) | Explicit Drop on recognized tasks. Otherwise retain the operand under the await node. Prior failure suppresses reporting and dependency traversal. Analysis-dependent failure carries a withheld MIST0297. Other failures report it immediately at the same unary anchor. |

## Bridges

- AsyncOperandBinding.ProgramModelSeed.cs supplies the default twin until bootstrap uses Mist.
- OperatorBinder.cs loses its grouped dispatch when unary binding moves. OperatorBinder.Async.cs
  supplies scoped mutation, cleanup, entity access, task and optional operations, constructors
  and diagnostic effects until those services and bound nodes are Mist-native. The block travels
  as an opaque object between steps because the concrete Block belongs to Mist.Core.
  The adapter never escapes into the finished model.

## Cost and proof

A scratch probe called ExpressionBinder.BindExpression repeatedly with parsed
syntax, a BindingFragments local of type Int32 and a registered Task definition
with intrinsic Drop. On Darwin arm64, .NET 10 Debug, after 2,000 warm-ups,
GC.GetAllocatedBytesForCurrentThread over 10,000 calls gave these bytes per
binding. This includes the entire expression chain. The adapter adds one
two-reference object per async unary, and the diagnostic closure is local
to the dependent failure path.

| Input | Before | Seed |
|---|---:|---:|
| `async value` | 392 | 360 |
| `async { }` | 976 | 976 |
| `await async value` | about 13,247 | about 13,200 |

AsyncOperandBindingTests checks the order of await effects against a stub at
Tier 1 and checks block state and explicit Drop through binding at Tier 2.
AwaitOperandBindingTests covers retained children, source spans and diagnostic
delivery. AsyncFunctorOperandTests and TargetGivenResultBindingTests cover
alias projection, optional lifting and result identity. To check selection,
resolve the call from OperatorBinder.BindUnary to AsyncOperandBinding.Bind in
Mist.Core and compare its declaring assembly across builds.
