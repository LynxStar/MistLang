# Array creation and stack allocation

The two primary expression alternatives in `ExpressionBinder.BindPrimary` pass their original Storm node to
`Construction/Binding/Expressions/AllocationBinding.mist`. The grammar is `ElementTypeRef` in Mist.storm.
The length contract follows stack-only-types, runtime-dependent-values and runtime-length-facts.
There are no source out parameters, iterator methods, record creations or record copies on these six paths.
The well-known type records are borrowed singletons. The old length tuple carries a type and a zero-or-one
capture list. Its replacement returns the optional type and keeps the optional capture on the binding site.

| Original | Mist contract on AllocationBinding | Order, ownership and failure |
|---|---|---|
| BindArrayCreation | BindArray(ArrayCreationExpressionPrimaryNode, IAllocationSite) → IFailureValue | Enter ResolveWithFailure with fresh slot values. Preserve both fields of TypeResolution even on failure. Bind size next, then length and the array result. |
| BindStackalloc | BindStack(StackallocExpressionPrimaryNode, IAllocationSite) → IFailureValue | Enter WithValues only. After size conversion, compare the constructed target definition's qualified name with ReadOnlySpan by value. Missing or different definitions select Span. Use that same family for capture and construction. |
| ResolveElementType | Element(ElementTypeRefNode, IAllocationSite) → IMistType | Inside the resolver callback dispatch primitive, unknown, named (nested only with outer arguments and a suffix, otherwise check single pack position), function, resultless function, tuple or union. Unsupported syntax yields the error singleton. Only primitive, named and ordinary function spellings can request pure application, after resolution at the same node. |
| SizeOf | Size(ExpressionNode, IAllocationSite) → IFailureValue | Bind exactly once, then request the declared Int32 conversion in the original scope. |
| WrittenLength | WrittenLength(decimal?) → int? | The adapter widens only integral literal payloads exactly via IntegralConstant.Of. Decimal holds the entire signed and unsigned 64-bit range. Check both bounds before narrowing. No folding or allocation. |
| LengthOf | Length(ExpressionNode, IFailureValue, AllocationFamily, IAllocationSite) → IMistType? | Lift 0 through Int32.MaxValue. Only otherwise request CaptureLength with the converted expression and written anchor. A refused capture leaves length absent for the resolver's unknown path. |

Each site lives for one call. Its slot binder and optional length capture are private construction state.
The finished expression owns a snapshot of element captures in order followed by the length capture if present.
The syntax, expressions, captured values and interned entities keep reference identity. No new equality or diagnostic
policy applies. Resolver frames, pack checks, purity diagnostics, conversion and interning remain with their owners.

## Bridges and measurement

Remove `AllocationBinding.ProgramModelSeed.cs` when the default build starts from Mist. Remove `AllocationSite.cs`
when Mist can call the concrete resolver, slot binder, conversions and expression constructors directly.
The two dispatch arms then pass those services directly. No build selector or fixture changes are needed.

On Darwin arm64, .NET 10 Debug compiler assemblies, a Release probe reuses one parsed primary and
AllocationBindingFragments per row, warms 2,000 calls and measures thread allocations over 10,000 reflective
BindPrimary calls with reused arguments. The pre-port costs are 1,280 B for `new int[2]` and 9,866 B for
`stackalloc int[Size()]` per call, including binder and interner costs.
With the seed and site the same calls cost 1,296 B and approximately 9,850–9,860 B respectively.
The site adds one object, and a runtime length no longer needs an intermediate single-capture list.
The invocation row includes variable lookup costs and is a whole-path measurement.

`AllocationDecisionTests` checks bounds and family choice directly at Tier 1 and failure order,
anchor and unknown recovery at Tier 2. `BodySiteClosingBindingTests` checks capture ordering,
`AllocationBindingTests` checks element identity and diagnostics, and `StackallocLengthInferenceTests`
checks single evaluation and captured lengths on both span families.
