# Explicit cast binding

The [port requirements](../requirements.md) and [build design](../design.md) govern this slice.
Cast-operators requirements 3 and 8, packed-types requirements 7 and 11, and flags-enums govern its behavior.
Ranking stays in [cast operator selection](cast-operator-selection.md).

## Mapping before implementation

The path is `OperatorBinder.BindUnary` → `BindCast` → `ExplicitCastBinding.Bind`. The latter owns sequencing,
contextual operand routing, selected operator effects and result identity. Other unary, `as` and `is` paths,
selection, tuple/literal services, slot binding and optional lifting remain outside this slice.

| Source responsibility | Mist signature or operation | Ownership, identity, failure and evaluation |
|---|---|---|
| Flags literal detection and early target | `IFailureValue Bind(CastExpressionUnaryNode cast, IExplicitCastSteps steps)` | Only a postfix flags literal resolves before binding its operand. The same target is reused; every other target resolves afterward. |
| Slot captures during resolution | `IMistType Resolve(TypeReferenceNode written)` | A per-cast adapter owns one `SlotValueBinder`; its ordered capture list is attached unchanged to the finished cast. Resolution diagnostics and anchors remain with the resolver. |
| Scoped operand and deferred tuple route | `TupleOperand`, `BindTuple`, `BindUnary` | Mist chooses tuple versus unary and passes the flags target or absence. Each adapter binding operation scopes and restores that target, including on exceptions. No scope escapes the call. |
| Tuple trials | `void DeferredTrials()` / `void TaskTrials()` | Mist requests full trials only for a deferred tuple; otherwise only task construction is supplied. Existing trial construction state is held on the per-cast adapter. |
| Regex admission | `IFailureValue? Regex(IFailureValue operand, IMistType target)` | Admission precedes tuple inspection, trials and operator selection; returns the original service's expression directly. |
| Direct tuple conversion | `TupleTarget`, `SettleTuple`, `ConvertTuple` | Tuple conversion precedes selection. Only a deferred tuple settles; conversion receives the settled tuple and the written target. |
| Operator candidates | `IReadOnlyList<ICastCandidate> Best(IFailureValue operand, IMistType target)` | Covariant borrowed view of the original candidates, in order; no record copies, enumeration or eager materialization here. Exactly one selects; none or several do not. |
| Tuple settlement after selection | `SettleTupleValue` or `SettleTuple` | Unique selection supplies its parameter; ambiguity and no selection settle with no target. |
| Selected operator effects | `MarkCalled`, `RecordClosing`, `Convert` | Only the selected original candidate is marked called. Its original closing is recorded before parameter conversion. |
| Built-in result | `IMistType ResultType(IMistType operand, IMistType target, IExplicitCastSteps steps)` | Copy parameter returns the exact target first. Enum, or packed target with unwrapped integral operand, lifts only for Explicit or None classification. Other cases return the target itself. |
| Finished cast | `Publish` | Keeps the written node, operand, target, every candidate, selected result identity and captures. Model entities are borrowed by reference, immutable after construction. |

There are no source out parameters, iterators or record copies in this slice. `ConversionFunction` remains the
original record with its `Closing`; the contract never compares candidates structurally. Tuple trial state is the
existing readonly record struct, retained only for this invocation. No result is keyed by syntax. A failed target
or operand follows the same service calls as before; the slice adds no diagnostic or recovery policy.

## Bridges and removal

* `ExplicitCastBinding.ProgramModelSeed.cs` is the default C# twin; it leaves when the default compiler starts
  from Mist. Discovery already excludes every `.ProgramModelSeed.cs` in the Mist-backed build.
* `OperatorBinder.Cast.cs` contains the entry and ordinary per-cast adapter. The entry always calls
  `ExplicitCastBinding.Bind`. The adapter leaves when binding context, resolver, expression entities and
  conversion services are Mist-authored. It contains interop facts, scoped calls and model publication only.
* The candidate view cast at publication leaves when the cast entity consumes `ICastCandidate` directly. An empty list needs no view cast.

## Cost and verification

Apple arm64, .NET 10 runtime with SDK 11.0.101, Debug compiler assemblies. A scratch Debug
console harness parses each expression once through `ParsedSyntax`, constructs one `BindingFragments`, warms
5,000 calls and measures `GC.GetAllocatedBytesForCurrentThread` over 50,000 `ExpressionBinder.BindExpression`
calls. The baseline is `086b858d8ebb75fe1adc61317a3f7e50caeb983d`.

| Expression | Default before | Default after | Mist-backed after |
|---|---:|---:|---:|
| `(byte)2` | 2,528 B/call | 2,600 B/call | 2,496 B/call |
| `(long)42` | 1,232 B/call | 1,304 B/call | 1,200 B/call |

The default build's extra 72 B is the per-cast adapter holding the context, slot binder and tuple trials.
The Mist-backed build also selects all earlier Mist slices; its total is not an isolated measurement of this
slice's improvement. Candidate lists are
borrowed without materialization or record copies. Direct tuple conversion uses an empty candidate list; the
Mist helper constructs that list while the seed uses an empty array. Existing service iterators remain lazy.
A selected result bypasses built-in classification and the converted operand's type getter.

`ExplicitCastBindingTests` supplies 25 Tier 1 cases for assembly selection, resolution order, regex precedence,
direct tuple conversion, deferred settlement, all candidate outcomes and exact result lifting with the copy
exception. The selected-result cases forbid reading the converted operand's type. `ExplicitCastConsumerTests`
supplies two Tier 2 cases for capture order, restored target scope, selected operator identity and retained
closing and source anchor. Existing cast admission, selection, packed, flags, tuple conversion, regex and
conversion-closing tests exercise the real services. The same tests and full regression suite run on both
compiler configurations; sample membership and baselines remain unchanged. An IL probe of the real
`OperatorBinder.BindCast` entry resolves its unconditional call to `ExplicitCastBinding.Bind` in `Mist.Core`
on the default build and in `MistProgramModel` on the variant. The latter contains no helper definition in
`Mist.Core`, so there is no C# fallback on this path.
