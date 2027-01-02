# Binary chains and parenthesized values

The expression binder enters at `BindBitwiseOr` or `BindBitwiseXor`. Packed enum
constants enter at `Precedence` and `Split(unary, null)`. These four signatures
stay in place. Operator admission, mapping arithmetic lexemes, and evaluating
packed constants belong to the callers. See bitwise requirements 1–6.

| Source form | Mist contract | Ownership, equality and failure | Order and cost |
|---|---|---|---|
| OR fold and BinaryChain struct | `IFailureValue BinaryReduction.Or(BitwiseOrNode, IBinarySteps)` and `Xor(BitwiseXorNode, IBinarySteps)` | Borrow bound expressions by identity. A call owns the binding adapter and pending stack. Failed operands pass through MakeBinary. | Bind once left to right. Finish each XOR before OR. Allocate storage only at the first pending operator. |
| Stack tuple and CLR TryPeek(out top) | `BinaryOperatorKind? Top()`, `Push`, `Combine` | Node and left value stay in the adapter by reference until popped. Empty means absent. No source out parameter. The MakeBinary overload that discards its proof remains outside the slice. | Reduce equal or higher precedence only when the next operator is known, including recovered tails. Flush at zero. |
| Precedence and FlagOperand | `int BinaryReduction.Precedence(BinaryOperatorKind)`, `IFailureValue Flag(bool, SyntaxNode, IFailureValue, IBinarySteps)` | Zero denotes an invalid kind at the throwing CLR boundary. Only unresolved simple names request enum lookup. A miss returns the same expression. | No lookup for resolved values. Check bracket spans before reducing a shift and report at its operator. |
| Infix record struct and with-copy | `RecoveredInfix? ValueRecovery.Split(UnaryNode, IValueSyntax, IValueLookup?)`, `RecoveredInfix WithLeft(UnaryNode)` | Readonly value with explicit constructor. Borrow right and kind, rebuild only the left prefix. No comparison or interning. Keep the original nullable Infix record at the caller boundary. | Absent for a cast or no split. Each prefix retains its origin and ends at the new left endpoint. |
| All predicates and Select over union parts | `bool CanBeValue(TypeReferenceNode)`, `bool Resolves(TypeReferenceNode, IValueParts)` and syntax factories | One discarded binding attempt owns all speculative results. A missing lookup means syntax only. New syntax retains borrowed tokens and origins. | No iterator methods. Short circuit both walks at first failure. Materialize only surviving arms in source order, bounded by the syntax. Follow qualifiers to the final leaf before checking arguments. |

## Allocation probe

On Darwin arm64, .NET 10 Debug, parse once and measure 10,000 syntax-only
Split calls with GC.GetAllocatedBytesForCurrentThread after 1,000 warmups.
At 05eb95439, `x`, `(x) -y` and `~(a.b[2] | c) ^ d` cost 0, 1672 and 4232
bytes per call respectively. The latter two split on every call.
With the seed twins they cost 0, 1584 and 4112 bytes. Empty suffixes and
single-arm groups skip temporary builders. The same harness on BindBitwiseXor
with reused BindingFragments measured 296 bytes for `1` and 12880 for
`1 * 2 + 3 ^ 4 & 5`, including ordinary operand and operator binding. The
adapter is one object per OR or standalone XOR and one per flag request.
The stack belongs only to its outer binding call, never a nested expression.

ParenthesizedValueTests covers candidate rejection at Tier 1 and the binding,
diagnostic and syntax chains at Tier 2. BitwiseBindingTests and
PackedEnumConstantTests exercise the other consumers.

## Bridge removal

* Remove BinaryReduction.ProgramModelSeed.cs and ValueRecovery.ProgramModelSeed.cs
  when the default compiler boots with the Mist model.
* Remove the OperatorBinder.Bitwise.cs adapter when expression entities,
  binding context, diagnostics, stack storage and MakeBinary are native to Mist.
* Remove ParenthesizedValue.cs factories and the Infix projection when the
  generated syntax construction API and packed constant caller are native to
  Mist. Retire its trial adapter when Mist owns resolver scopes and Attempt.
