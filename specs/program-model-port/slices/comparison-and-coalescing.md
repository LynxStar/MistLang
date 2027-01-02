# Comparison and void coalescing binding

The [port requirements](../requirements.md) and [design](../design.md) apply to
the path from the expression, exchange and flags binders through
`OperatorBinder.Comparisons.cs` to the existing bitwise operand binder. See
[optional types §§4 and 6](../../optional-types/requirements.md),
[flags enums §§2 and 7](../../flags-enums/requirements.md) and
[runtime-dependent values](../../runtime-dependent-values/requirements.md).
The current grammar from VoidCoalescing through Relational supplies flat
repetitions. The existing binder forms left folds over those repetitions.
Runtime short-circuiting remains the emitter's responsibility.

| Source responsibility | Mist contract and evaluation |
| --- | --- |
| BindVoidCoalescing and its source out | `ComparisonBinding.Coalesce(VoidCoalescingNode, IComparisonSteps): ComparisonOperand`. Bind the left once. Each reached link reads the nonvoid portion and its prior failure bit from the current left. Bind and convert the right while the target and operand frames are active. Restore both before inspecting the converted type and lifting only if it contains void. Use the original chain node to construct each link. |
| BindLogicalOr and BindLogicalAnd, both source outs | `LogicalOr(LogicalOrNode, IComparisonSteps)` and `LogicalAnd(LogicalAndNode, IComparisonSteps)` return `ComparisonOperand`. Bind left first. Return it on a bare path. Reduce each reached operator after binding its right. |
| BindEquality and BindCompared, both source outs | `Equality(EqualityNode, IComparisonSteps)` and `Compared(RelationalNode, IEnumType?, IComparisonSteps)` return `ComparisonOperand`. Probe only the first neighbor for a literal left. For each right, map its operator first and ask for a flags type from the accumulated left only for a literal right. Bind under a temporary target only when the probe finds flags. |
| BindRelational and BindComparisonOperand, both source outs | `Relational(RelationalNode, IComparisonSteps)` and `ComparisonInput(BitwiseOrNode, IComparisonSteps)` return `ComparisonOperand`. Dispatch is, as, comparison and unknown nodes to their existing operations. A comparison binds its left before mapping and binding the successive right operands. The direct bitwise path skips withholding when the origin has no ambiguous spans. |
| Settlement of withheld reports | `RejectsTypeArguments(IComparisonTrial, int operandEnd): bool`. Replace only one report with an eligible descriptor and a source range ending exactly at the operand end. Discard once, report every original ambiguous span in order, and return an error anchored on the same bitwise node. Commit every other occurrence set, including an empty set. |

`ComparisonOperand` is a readonly value holding an `IFailureValue` reference
and the rejection bit. Every reached level returns the rejecting operand as-is.
The C# entry points unpack this value into the original return and out
signatures. Syntax, types, diagnostics and bound expressions keep their
identity. Descriptor comparisons keep the existing C# record equality.
Neither the source path nor the new helpers define a record copy, structural
key or iterator. The grammar collections and ambiguous spans are read in place.
Probes, scope pushes and withholding happen only when the reached syntax asks
for them. No binding state is retained on the finished model.

## Bridges

* Remove `ComparisonBinding.ProgramModelSeed.cs` when the default compiler
  bootstraps from Mist.
* Remove the binder entry adapters in `OperatorBinder.Comparisons.cs` when the
  consuming binders use the Mist result directly. Remove its step implementation
  when Mist can call the actual bitwise, is and as binders, access mutable context
  frames with guaranteed restoration, and use the type and bound-node services.
  In the interim, C# owns the lifetime of the existing context structs. Mist
  controls when to enter each scope and whether to convert inside it.
* Remove the diagnostic step methods when parsed origin and diagnostic bag
  operations are available directly to Mist. They expose indexed spans, the
  original occurrence count, descriptor and source-range facts, and the existing
  commit, discard and report operations. The Mist path selects the disposition.

## Allocation and proof

The comparison traversal adds one short-lived steps object per entry. The result
travels by value. The speculative path wraps the existing withheld snapshot and
bind result. The port uses no new collections or per-operand delegates on the
direct path. Allocation measurements and verification results follow below.

A Release console harness invoked the Debug binders on macOS arm64 with SDK
11.0.101 and .NET 10. Syntax, locals and the call delegate were prepared before
2,000 warm-up calls. `GC.GetAllocatedBytesForCurrentThread` measured 20,000 calls
per input, with the diagnostic list cleared between calls. Rounded bytes per
call include the binder and bound nodes.

| Build | `1` | `1 < 2 && 3 != 4 \|\| false` | `maybe ?? maybe ?? 3` | `missing` with an ambiguous span |
| --- | ---: | ---: | ---: | ---: |
| Original C# binder, default frontend, `05eb95439` | 304 | 10,832 | 3,984 | 4,186 |
| Seed twin, default frontend | 288 | 10,624 | 3,872 | 4,265 |
| Original C# binder, Mist-backed frontend, `05eb95439` | 200 | 18,448 | 3,880 | 4,913 |
| Mist helper, Mist-backed frontend | 184 | 18,240 | 3,768 | 5,001 |

Within each frontend, allocation falls on all three accepted inputs and rises
on the rejected input, where the trial also carries the bound value across the
diagnostic boundary. The older Mist-backed frontend already incurred the
higher comparison/logical allocation.

`ComparisonBindingDecisionTests` checks the selected assembly and the exact
report predicate at Tier 1. `ComparisonChainBindingTests` checks rejection from
the right in each operator level, original error anchors, diagnostic ordering,
restored binding context and committed reports at Tier 2. The existing
ambiguous argument, flag literal, operator, flow input and exchange tests
exercise the shared callers on both builds.
