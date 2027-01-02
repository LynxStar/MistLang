# Generic receivers and dependent slot captures

The expression binder reads a constructed primary or stated call. The postfix binder can instead ask for a callee. Both use one closing per use. The resolver borrows that use's value binder during lookup and argument resolution. Runtime-dependent-values requirements 1, 4 and 5 govern ownership, generics-type-arguments requirement 10 governs static lookup, and type-aliases governs the transparent receiver.

## Contract before translation

| Source form | Mist entry | Ownership, order and failure |
|---|---|---|
| Private member/captures tuple and `BindCallee(out owed)` | `ReceiverRead GenericReceivers.Bind(IReceiverSteps steps, bool callee)` | A readonly pair holds the original expression and whether the use still owes its list. Only a group in callee position defers. The adapter exposes the same ordered list through the existing out parameter. Empty lists require no copy. |
| Shared receiver lookup | `ReceiverRead GenericReceivers.Read(IReceiverSteps steps)` | Resolve nested qualifiers as a unit or resolve the definition, then arguments, pack and enclosing construction. Stop on resolution error. Record only ordinary definitions before construction. Expand an alias before looking for its first matching projection. The projection path retains the alias closing, the receiver its expansion. A refused refinement retains a failed read and no captures. |
| Access copy and `ThroughClosing` | `GenericReceivers.Bind` with `AttachAccess` and `AttachGroup` entity operations | Copy only for nonempty captures. Preserve the node, member, failure and all other fields. Refuse other owners at the original primary with the first written name, except for an existing error. |
| Stated invocation | `IFailureValue GenericReceivers.Call(IReceiverSteps steps)` | State method arguments after lookup, then invoke with the outstanding list exactly once, including the existing recovery path. |
| Dotted value and trial | `IMistType SlotValues.Bind(QualifiedIdentifierNode name, ITypeParameter slot, ISlotSteps steps, ISlotCaptureFacts facts, object interner)` | Bind the identifier then every segment in order, build the qualified spelling and capture. Only success appends and returns the captured value. Failure returns the error sentinel. Each fork uses a fresh binder and list with the trial context. The discarded out of BindingContext.Fork stays at that C# boundary. |
| Capture | `IAliasName? SlotValues.Capture(IFailureValue value, ITypeParameter slot, string spelling, bool converted, ISlotCaptureFacts facts, object interner)` | Short circuit error type, prior failure, missing domain or contract before allocation. Strip refinement from the domain only. Convert once unless supplied converted, use the original offset, register the new local once. |
| Array size and source slice | `SlotValues.Length` over optional declaration, size, syntax, facts and interner, and `string SlotValues.Written(string? contents, int start, int end, string fallback)` | Require exactly two parameters with dependent second before reading spelling. Use trimmed parsed span or fallback. Keep the converted initializer. |

There are no source iterators or record helpers here. Segment traversal stays streaming and projection search stops on the first match. The pair replaces a tuple without heap storage. No consumer compares pairs. Expressions, types, properties, locals and syntax are borrowed by identity. Only construction owns mutable lists, and finished owners retain the same captures in insertion order. No trial state belongs to the shared facts object.

## Bridges and proof

* Remove `GenericTypeMemberBinder.cs` when resolver, postfix and stated-call operations, diagnostics and concrete expression factories are available to Mist and the caller can consume the pair.
* Remove `SlotValueBinder.cs` when binding contexts, trial forks, source origins, interning and capture construction are Mist operations and the resolver accepts the Mist binder.
* Remove `GenericReceivers.ProgramModelSeed.cs` and `SlotValues.ProgramModelSeed.cs` when bootstrap uses the Mist model by default. The target build excludes both by file discovery.

The two binder decision suites exercise the real consumers. AliasDependentProjectionBindingTests and ConstructedGenericMemberAccessTests cover projection and constructed lookup. Compare the selected helper assemblies and both full suites.

A Release harness over Debug assemblies on Apple arm64 (.NET 10) uses thread allocation counters for 1,000 calls after 100 warmups. At b47ab098c the alias projection decision test averages 24,130 B and the dotted path test 42,790 B per call, including parsing and assertions and the latter's fixture. These are whole probe costs, not isolated helper costs.

On the port the same probes average 24,098 B and 42,790 B with the seed, 32,587 B and 52,337 B with both Mist targets. The variant includes the separate Storm parser and the rest of the Mist frontend. Those differences cannot be attributed to these two helpers alone. The per-use steps hold the resolver callback state, while the capture facts are shared.

`ReceiverRead GenericReceivers.Attach(ReceiverRead read, bool callee, IReceiverOwner steps)` consumes pending ownership after lookup. GenericReceiverOwnershipTests supplies just these effects to test refusal and diagnostic suppression directly. SlotValues.Written checks the full range proof for a parsed span before slicing.
