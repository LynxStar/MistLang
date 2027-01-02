# Local declarations and tuple deconstruction

[Requirements](../requirements.md) and [shared build design](../design.md)

The slice starts at the statement binder's local declaration and tail-scoping dispatch. It ends at the decision to keep a bound deconstruction and the choice of each target's type and failure flags. The binder supplies the actual bound expressions, declarations and reported-failure facts.

| Current form | Mist contract | Ownership and equality | Failure, evaluation and allocation |
| --- | --- | --- | --- |
| Local declaration dispatch | `LocalDeclarationForm LocalForm(StatementNode node)` | Borrows the syntax for the call. Returns an enum compared by value. | `None` leaves unsupported syntax to the binder. One classification, no allocation. |
| `ScopesTheTail` and declaration arm of the `with` dispatcher | `WithTailForm TailForm(StatementNode node)` | Borrows the syntax for the call. Returns an enum compared by value. | `None` leaves the statement in the enclosing block. The four other values select the existing binding and tail scope. No allocation. |
| `IsReadonlyBinding` and local discard spelling | `bool IsReadonlyBinding(bool hasReadonlyModifier, OwnershipSpecifierNode? specifier)`, `bool IsDiscard(string name)` | Borrowed syntax and name. Value results. | The explicit modifier and readonly ref specifier each suffice. Only the exact discard spelling marks an ordinary local discard. No allocation. |
| `ElementTypesFor` nullable result | `DeconstructionSource CheckSource(IMistType source, bool priorFailure, int targetCount)` | Explicit readonly struct with status, original borrowed element list on success and actual count for an arity mismatch. Callers need no equality or copy operator. | Checks reported failure before inspecting tuple shape. Distinguishes a non-tuple from an arity mismatch. No allocation. |
| Tuple target object initializer | `DeconstructionTarget PlanTarget(IMistType? elementType, IMistType recoveryType, IMistType? declaredType, bool declaredTypeFailed, bool elementFailed)` | Explicit readonly struct with borrowed type and value flags. No equality or copy operator is needed by callers. The type reference is preserved. | A missing element indicates a source failure. A declared type wins even on source failure. Each literal element carries its own earlier failure. No object allocation. |
| Typed deconstruction's `Any` over resolutions and literal/conversion dispatch | `DeconstructionResult Complete(DeconstructionSourceStatus source, IReadOnlyList<TypeResolution> declared, bool isLiteral)` | Borrows the existing ordered list for the call. Returns an enum compared by value. | Stops on source failure or the first failed declared type. Empty declarations select inferred output. An indexed scan replaces the short-circuiting predicate, with no new collection or iterator. |

The path has no source `out` method, C# iterator method, or record or record-copy operation. The grammar repetition lists stay at the binding boundary. The values and bodies of the four tail forms belong to [structured context binding](structured-context-binding.md). The source element list is borrowed, the resolution scan uses the existing list, and the conversion list was already materialized by the binder. The port introduces no materialized iteration that requires a cost measurement.

`StatementBinder.cs` projects the internal `Expression`, `PriorFailure` and slot-resolution facts. It retains original syntax anchors, scopes, diagnostic transport, target identity, interning and conversion calls. The surrounding `BodyScope`, `PatternBinder` and statement model contracts are the same for both targets. Move the remaining declaration adapter when Mist can bind against those internal services and emit the existing model objects directly.

`DeclarationBinding.ProgramModelSeed.cs` supplies the same signatures for a bootstrap without the Mist helper assembly. Remove it when the default compiler build consumes the Mist ProgramModel implementation.

## Verification

`DeclarationBindingDecisionTests` checks the helper's loaded assembly and the identity of the borrowed types. `LocalDeclarationPortBindingTests` checks flags and the statements retained under each tail form. `DeconstructionRecoveryBindingTests` and `TupleDeconstructionResolutionTests` cover reported failures, declaration anchors, positional target types and target typing on both builds. Compare the emitted C# and stdout of `samples/Tuples`, and compare the diagnostic text and positions for an invalid deconstruction on both targets.
