# Local function binding

[Port requirements](../requirements.md) and [design](../design.md) apply to this slice of
[local functions, requirements 1–4](../../local-functions/requirements.md). The grammar's
`LocalFunctionDeclaration` supplies the node for both passes.

## Path and contracts

`BodyBinder` calls `LocalFunctionBinder.Declare` before binding a statement list. At each
declaration `StatementBinder` calls `LocalFunctionBinder.BindBody`. Only this second pass can
see the right prefix of enclosing locals. Both entry points keep their signatures.

There are no source out parameters or record copies. The shared `MemberModifiers` record
struct passes by value unchanged. The one iterator, `Refused`, has a single consumer that
always drains it. Build a bounded list of literal spellings before reporting. Reading these flags has no effects.
The caller consumes the list once in order before testing genericity.

| Mist operation on LocalFunctionBinding | Ownership, lifetime and identity | Evaluation, failure and cost |
|---|---|---|
| `void Declare(IReadOnlyList<StatementNode> nodes, ILocalFunctionList list)` | Borrow nodes and the declaring scope for one list. The existing scope indexes every original node, including duplicates. | Scan once up to the first tail form. Finish each signature before registration. The scope keeps the first callable name and reports MIST0368 on a duplicate. No copy of the tail. |
| `void Signature(LocalFunctionDeclarationNode node, ILocalSignature site)` | One construction site holds the new scope, parameter list and method. The method keeps the original declaration and block anchors. No structural comparison. | Build modifiers, report refusals, then report MIST0370 and use the recovery scope for written type parameters. Resolve parameters before return. Wrap async results once and retain the resolution failure independently. Only ordinary declarations resolve constraints then bind predicates in the outer scope. Register last. |
| `List<string> Refused(MemberModifiers modifiers)` | The signature owns the temporary list. Strings compare by value. | Up to six MIST0369 reports, skipping readonly for pure or local. One list, no backing array until the first refusal. |
| `void BindBody(IMethod function, bool failed, ILocalBody site)` | Borrow the indexed method. The site owns a fresh child scope and the parameter locals for one body. The statement retains those same locals. | Create all locals before declaring any. Use each parameter name span or the declaration fallback. Only async bodies ask for the task result. Bind once with the method, failure bit and cleared exit target. Captures keep the original storage. |

## Bridges

* Remove `Construction/Binding/LocalFunctionBinding.ProgramModelSeed.cs` when bootstrap uses
  the Mist compiler by default. The variant excludes this twin through existing discovery.
* Remove the adapters in `Construction/Binding/LocalFunctionBinder.cs` when scopes, diagnostics,
  model construction and nested binding are available directly in Mist. The downstream
  `IsRejected` query reads the actual recovery scope, including for unfinished methods.

## Allocation and proof

Apple arm64, .NET 10, Release harness against Debug assemblies, tiered compilation disabled.
The table gives bytes per call to both entry points together (declaration only for the
empty list), measured with `GC.GetAllocatedBytesForCurrentThread` over 5,000 iterations
after 10,000 warm-ups. Syntax and the enclosing context are prepared outside the measurement.
The fixture reuses a diagnostic bag, so capacity growth can affect the refused case.

| Statement list | C# at 642755d9c | Seed twin |
|---|---:|---:|
| Empty | 0 | 32 |
| `Void F() {}` | 4,048 | 4,152 |
| `Void F(Int32 x) {}` | 5,960 | 6,064 |
| `sealed Void F() {}` | 5,992 | 6,152 |

The list adapter costs one object per list, including the nested block. The signature and
body adapters live only for their respective passes. Comparing tail forms as integers in
Mist avoids boxing two enum values per statement.

`LocalFunctionPortTests` checks assembly selection, refusal order and body context at Tier 1.
Its Tier 2 cases cover a rejected duplicate with distinct storage and a forward call whose
function cannot capture a later local. `LocalFunctionBindingTests`,
`LocalFunctionModifierAttributionTests` and `RejectedLocalFunctionBindingTests` exercise the
existing consumers. `RejectedLocalFunctionDecisionTests` covers downstream failure ownership.
