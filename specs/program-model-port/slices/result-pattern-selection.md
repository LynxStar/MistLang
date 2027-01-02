# Result pattern selection

[Exceptions 1 and 2](../../exceptions/requirements.md) and Standard.Result govern this path.
OperatorBinder asks for the scrutinee of an `is`. PostfixBinder first asks for a mixed
switch map and only without one asks for a projected scrutinee. PatternBinder uses
the resulting Result context for error proof and union admission.

## Contract before the port

ResultPatternSelection borrows syntax, callbacks and model entities during one call.
There are no source out parameters, yield methods or record copies. ResultTypes stays
a caller-owned record. PropertySubpattern is constructed once per projected arm,
never copied. The LINQ iterators in Payload and Combine are exhausted before any
answer escapes. Fold the required head then each repetition directly in source
order, including probes after a whole match. No deferred sequence escapes.

| Mist signature or operation | Identity, failure and order | Storage |
| --- | --- | --- |
| MatchesValue(IReadOnlyList<PatternNode>, Func<TypeReferenceNode,bool>) → bool | Fold each arm and then the list. Whole beats payload beats discard. Parentheses recurse, negation preserves the subject, moving, bare and bound types ask the callback. Other patterns require the whole object. | Scalar enum per fold, stack proportional to nesting |
| MixedPayloadArms(same inputs) → IReadOnlyList<bool>? | A bit per arm in order, true only for payload. Absent unless both whole and payload arms occur. | Caller owns a bounded list, never mutated after return |
| NamesResult(TypeReferenceNode), NamesAlias(node, definition), NamesWhole(node, result, definition, resolve, identity) → bool | Only single named references qualify. Final Result skips definition lookup. Otherwise use qualified stem and arity, resolving aliases and unknown qualified names only. Compare the silent resolution to the exact closed result by conversion identity. | Borrow callbacks. Build a qualified string only for definition lookup. The diagnostic transaction discards speculative failures. |
| SelectsError(success?, error?, tested, identity) → bool | Error identity first, then exclude success identity. Missing context and overlap prove nothing. | No retained state |
| PayloadUnion(hasResult, IUnionType, IMistType) → IUnionType?, IsPayloadUnion(constituent?, hasInput) → bool | Return the original tested union only when every member is held by reference in Value and a Result supplies the context. Stop on the first miss. Ordinary union binding is unchanged. | Indexed reads, no new types |
| Matched receiver and projection | Only a Value property access can supply the receiver. Keep the original expression once under a single access or once as the mixed switch subject. Each mapped arm wraps its bound pattern once. | Borrow the actual property and closed receiver, substitute through the model interner, retain node, prior failure and payload identity. No recursive projection. |

## Bridges and proof

Remove ResultPatternSelection.ProgramModelSeed.cs when the default build bootstraps
from Mist. ResultPatterns.cs supplies scope lookup, withheld resolution, conversion
identity and concrete expression, pattern and property construction. Remove those
adapters when the resolver, construction context and bound entities are available
to Mist. The Mist build excludes the seed through existing file discovery.

Measure the two list operations over pre-parsed `Token bound` and `Result bound`
with cached callbacks (both payload, then alternating payload and whole).
On arm64 .NET 10, Release harness against Debug assemblies, 10,000 warmups then
100,000 calls using current-thread allocation counters, the original costs
1,256 and 1,320 bytes per call respectively, excluding parsing and resolution.
The seed measures 0 and 64 bytes respectively. The latter includes the list
and its backing array. The mixed query also builds this list when it returns
absence. The caller still performs the separate projection query in that case.

ResultPatternSelectionTests covers guarded lookup and reference membership
directly at Tier 1 and ordered traversal, silent resolution, failure provenance
and both switch shapes at Tier 2. ResultProjectionTests covers aliases, distinct
closings and overlap. For target selection, inspect calls from ResultPatterns
in each compiled Mist.Core and compare the referenced helper assembly with
the selected build, then run the same tests in each checkout.
