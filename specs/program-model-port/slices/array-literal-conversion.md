# Array literal arguments

MIST-4954 ports the decisions on an array literal given as an argument. The path starts in ArgumentBinder,
which defers or binds the literal, runs through ArrayArguments.Choose for a method, constructor or indexer, asks
OverloadResolution whether a parameter takes the elements, and ends in ArrayArguments.Settle. The contract is
array-literals requirements 5, 6 and 11 and method-overloading requirement 3.

## Contract before implementation

ArrayLiteralTrials decides when a literal waits and when a choice is made again. ArrayLiteralTargeting decides
what a literal fits and what it becomes. Bound expressions cross as IFailureValue and entities as their
contracts, all borrowed for one query. Nothing here has a source out parameter, an iterator method, a record or a
record copy. The LINQ projections become loops in the same order.

| Source | Mist signature | Order, identity and failure |
|---|---|---|
| ArrayArguments.Written | ArrayLiteralExpressionPrimaryNode? Written(ExpressionNode, IArrayLiteralSyntax) | The original node, through any parentheses. Absent for another expression and for the empty literal, which NeedsTarget defers itself. |
| ArrayArguments.AwaitsElementType | bool AwaitsElementType(ExpressionNode, IArrayLiteralSyntax) | Per element in source order: needs a target, is a lambda with an untyped parameter, or is a literal that waits. Stop at the first. A parenthesized lambda does not wait. |
| ArrayArguments.IsUnanswered, IsNonEmpty | bool IsUnanswered(bool selected, bool ambiguous), bool IsNonEmpty(IReadOnlyList\<IFailureValue\>? elements) | An ambiguous choice is an answer. IndexBinder and TypeParameterConstruction keep asking through ArrayArguments. |
| ArrayArguments.ChooseForm | IArrayLiteralCall Choose(IArrayLiteralCall first, IArrayLiteralFacts) | Retype once, only for an unanswered call with a nonempty literal and no failed argument, asked in that order. Keep an ambiguous second choice. Otherwise return the first call itself, so its failure stays the call's. |
| ArrayArguments.Refused | ArrayLiteralRecovery Recovery(IArrayLiteralCall, int argument, IArrayLiteralFacts) | Keep everything for a selected call. Type a literal on any refusal. Bind a waiting argument only when nothing was ambiguous, and probe its syntax only then. |
| ArrayArguments.Typed | IFailureValue Typed(IFailureValue, IArrayLiteralFacts, IArrayLiteralBuilder) | The same node when it has a type. Otherwise two passes. The first types every child in order and finishes, nested reports included, before any child of this node is asked whether it failed. The second asks the typed children in order and stops at the first failure. Report at this node only if none failed, and keep all children in the error. |
| ArrayArguments.Settle | IFailureValue Settle(IFailureValue literal, IMistType? target, IArrayLiteralFacts, IArrayLiteralBuilder) | The same node when no retyping is needed. Retarget when it fits, otherwise Typed. |
| ArrayLiteralConversion.Fits | bool Fits(IFailureValue literal, IMistType target, IArrayLiteralFacts) | Slot, then the closed array, then the elements in order. An error slot never fits. Each element meets its own entry target, which is the referent of a borrowed slot. A nested literal converts as typed or fits in turn. |
| ArrayLiteralConversion.IsNeeded | bool IsNeeded(IFailureValue literal, IMistType target, IArrayLiteralFacts) | No common type, then no conversion as typed, then literals nested under a slot that is another array type. |
| ArrayLiteralConversion.At | private, reached from Settle | New nodes at the original anchors, elements before the array type. The definition and every argument after the element, the length included, come from the literal's own type. |
| OverloadResolution.TakesElements, the FormOf callback | bool Takes(IFailureValue, IMistType parameter, bool retypes, IArrayLiteralFacts), bool TakesWhole(..., Standard.Func\<bool\> erasesLength, IArrayLiteralFacts) | The first reading takes elements only from a literal without a type. The length probe runs only in the second reading and only after the elements are refused. |

The trial order stays in C#: EnumReading.Choose holds the whole form, FlagsBinder.Choose makes the first choice, and
the retyped choice runs under FlagsReading.Withhold. Those scopes restore their state in a finally, and the generic
choice they return is never copied. Call in ArrayArguments carries it across as IArrayLiteralCall.

## Bridges

| File | Role | Removed when |
|---|---|---|
| ArrayLiteralTargeting and ArrayLiteralTrials .ProgramModelSeed.cs | Default twins, excluded from the Mist build by suffix | The default build starts from a Mist compiler |
| ArrayLiteralFacts.cs | Reads bound nodes, conversion services and syntax shapes, builds nodes and reports | Expressions, the interner, conversions and diagnostics are Mist's |
| ArrayArguments.cs | Binder API and the generic choice | Selection and the binding context are Mist's |
| ArrayLiteralConversion.cs, OverloadResolution.ArrayLiterals.cs | Forward for CallForm and overload selection | Those callers are Mist's |

## Cost

Apple arm64, .NET 10, a Release probe over Debug compiler assemblies with tiered compilation off. Bytes per call from
GC.GetAllocatedBytesForCurrentThread over 100,000 calls after 10,000 warmups, and 5,000 after 500 for the call.
The literals hold Int32 locals and the targets are arrays of Int64.

| Operation | Before | Seed twin | Mist |
|---|---:|---:|---:|
| Fits, one element | 3,640 | 3,496 | 3,496 |
| Fits, two nested literals | 29,064 | 28,584 | 28,584 |
| IsNeeded, its own type | 3,168 | 3,192 | 3,192 |
| Settle, its own type | 3,168 | 3,224 | 3,224 |
| Settle, two nested literals | 47,744 | 47,056 | 47,056 |
| AwaitsElementType, `[1, [2, [default]]]` | 208 | 0 | 0 |
| AwaitsElementType, `[1, 2, 3]` | 80 | 0 | 0 |
| Bind `api.Pick([number])`, answered by the second choice | 137,576 | 137,816 | 139,040 |

The facts object costs 24 bytes and the builder 32. The loops save the enumerators and the copied element list.
Lists are bounded by the elements of one literal. Nothing lazy is materialized.

## Proof

ArrayLiteralDecisionTests is Tier 1. It gives the helpers hand-built values and types and stub contracts, and checks
assembly selection, the waiting walk, retry, recovery, fitting, retyping, the lazy length probe and the callback order of Typed and Settle.
No scope resolver, interner, conversion or syntax rule runs there. ArrayLiteralSettlementTests is Tier 2. It runs the
adapters with the real rules: waiting over parsed expressions, fitting and retyping through ArrayLiteralConversion, and
retargeting, identity and failure recovery through ArrayArguments.Settle. ArrayLiteralOverloadTests,
ArrayLiteralArgumentInferenceTests, ParamsLambdaBindingTests and FlagsLiteralOverloadTests exercise the callers.
Both builds run the same tests. The helpers belong to Mist.Core by default and to MistProgramModel when
both artifact variables are set, and Mist.Core then has no type of either name to fall back to.
