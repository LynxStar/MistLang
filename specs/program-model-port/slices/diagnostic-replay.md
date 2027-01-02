# Speculative diagnostic ownership

[Port design](../design.md) · [Diagnostics §9](../../diagnostics/requirements.md) · [Newtypes §3.6](../../newtypes/requirements.md)

`DiagnosticBagExtensions` passes a syntax owner to `DiagnosticBag.AdmitOwned`. During
`CloneDiagnostics.Run` the bag enters replay before swapping out its append list.
Binding attempts fork the bag. Only an accepted attempt commits its ownership and
reports. The clone caller compares ordinals and anchors new failures itself.

## Contracts before the port

| Source | Mist signature | State, equality and failure | Order and cost |
|---|---|---|---|
| Ownership constructor and fork | `DiagnosticOwnership(IReplayFacts facts)`, `DiagnosticOwnership Fork()` | Per bag. Ordinary trials have fresh sources. A replay trial borrows the source table and admission set and owns a deep copy of positions without an enclosing scope. | Eager copy proportional to active keys. |
| Record | `void Record(object owner, object occurrence)` | Borrow the original diagnostic for the bag lifetime. Owner identity, descriptor record equality, ordinal uniqueness only within that pair. Ignore replay and effective non-errors. | After admission and policy. Allocate buckets on demand and scan that key's list in insertion order. |
| Replaying and Dispose | `ReplayCursor Begin(IReadOnlyList<object> reports)`, `void End(ReplayCursor cursor)` | Each cursor holds its enclosing cursor. Restore that exact cursor on disposal even during unwinding. | Snapshot ordinals eagerly into one set before withholding. Nested scopes start at zero. |
| Previous and Next | `object? Previous(object owner, object descriptor, bool clean)`, `object? Next(ReplayHandle owner, ReplayHandle descriptor, List<ReplayHandle> occurrences, IReplayFacts facts)` | Breaches bypass lookup. Missing key, inactive replay or exhaustion returns absence. | Advance only the selected pair past unadmitted entries and then one more, even at exhaustion. Return the original reference. |
| Absorb and Advance | `void Absorb(DiagnosticOwnership child)`, `void Advance(ReplayCursor child)` | Merge ordinary sources by Record. A replay child only advances a live cursor, by maximum per key. | Before append. Never alias mutable position buckets. |
| Withheld | `bool TryCommit(DiagnosticOwnership parent, DiagnosticOwnership? child, Action append)`, `void Discard()` | One decision per immutable report snapshot. Refuse commit after either decision. Discard is idempotent. Explicit replay remains unconditional. | Absorb optional child, append in order, then mark decided. Append exceptions propagate before the mark. |

Mist treats object as unknown and rules out writable collections of it.
ReplayHandle is a readonly value wrapper. Its default equality delegates to
the wrapped value for descriptor keys. OwnerIdentity instead uses reference
equality and the runtime identity hash. IReplayFacts reads Ordinal, Descriptor
and IsError from the original occurrence without allocating a proxy.

No source out parameters or record copies. Dictionary TryGetValue out locals are CLR
interop. The records Diagnostic and MistDiagnostic remain opaque references.
Admission is a borrowed record struct. Its Occurrences iterator stays lazy inside
Admit, yielding the requested occurrence before breaches. The ordinal projection
was already consumed immediately by ToHashSet. No other iterator is materialized.
Mutable state stays outside the finished model.

## Bridge removal

* Remove `ProgramModel/Contracts/Diagnostics/ReplayHandle.cs` when the bag can
  use concrete Mist owner, descriptor and occurrence contracts as collection types.
* Remove `DiagnosticOwnership.ProgramModelSeed.cs` when the bootstrap always loads
  the Mist implementation.
* Retire the facts reader in `DiagnosticOwnership.cs` when Mist can name Diagnostic
  and its severity and descriptor. Move its disposable shell when Mist owns unwinding.
* Remove the forwarding code in `DiagnosticBag.cs` and `Withheld.cs` when the bag,
  immutable array append and exception boundary move to Mist. The operation's atomic
  counter and admission policy remain independent.

## Cost and proof

Allocated bytes per operation on macOS arm64, .NET 10, Release harness over
Debug assemblies. Measure the current thread across 100,000 iterations after
10,000 warmups. Reuse one owner and one pre-admitted parsing error.

| Operation | Original C# | Seed |
|---|---:|---:|
| New bag, AdmitOwned | 952 | 872 |
| Enter replay on one source, withhold AdmitOwned and discard | 888 | 864 |
| New bag, withhold Add and commit | 600 | 696 |

Recording avoids the capturing ordinal predicate. Replay avoids the LINQ
projection. Commit pays for the decision object and append delegate.

DiagnosticReplayTests exercises refusal and append failure directly at Tier 1
and the bag chain at Tier 2. ProducerOwnershipTests and OrdinalTests cover
deferred registration and ordering. BindingAttemptTests and
ProjectedWithholdingBindingTests exercise speculative production paths.
CloneDiagnosticCauseTests checks distinct causes and source identity.
