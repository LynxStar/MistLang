# Slice: refinement arguments and closings that name no value

MIST-4940, under [the requirements](../requirements.md) and [the design](../design.md). Requirements 1, 5.3, 6 and 10.4 of
[runtime-dependent-values](../../runtime-dependent-values/requirements.md) are the behavior it keeps.

**Path.** It starts where a type is written in a dependent slot, and where a closed type is created, defaulted, stamped or
read through. It decides whether the written type closes the slot as a refinement, whether that refinement lies in the
slot's domain, which slot of a closing names no single value, and what a refusal names. Proving values, substitution,
interning, unwrapping a type and reporting are services it asks. The proof rules, type parameter declarations,
`SlotInference` and `UnknownViews` are not in it.

## Mapping

The path has no source `out` parameter, record or record copy. "Borrowed" has the meaning the design gives it. Entities
are compared by reference, and no helper stores one past the question it was asked.

| C# helper | Form | Mist contract | Ownership and identity | Failures | Evaluation order and allocation |
|---|---|---|---|---|---|
| `Argument(written, slot, interner, completeDomain, domainsPending)` | method and callback | `IMistType? RefinementDomains.Argument(IMistType written, ITypeParameter slot, bool domainsPending, IRefinementArgumentSteps steps, IRefinementProofs proofs)` | The interner owns the argument. The slot is borrowed, and its contract is read later through it | Absent for a plain or pack slot, a method's own slot, a type that is no refinement, an unresolved domain and a foreign one. The caller then keeps the type as written | The slot's kind, the refinement, completion only while the domain is absent, the same pending struct, then the proof. One 32 B step object per call |
| `LiesInDomain` | method | `bool RefinementDomains.LiesInDomain(IMistType refinement, IMistType domain, IRefinementProofs proofs)` | Borrowed | False when the refinement's values are not known | A readonly stampable domain first. The domain's values are read only when the refinement's are known, and an unknown domain admits everything. One wrapper per known range |
| `StampedTypeFits` | method | `bool RefinementDomains.StampedTypeFits(IMistType source, IMistType target, IRefinementProofs proofs)` | Borrowed | False without forwarding | Forwarding before the implied refinement |
| `FindSlot(type, matches)`, asked by `Slot`, `UnspecifiedSlot`, `NoCreationValue` | tuple and delegate | `UnfilledSlot? ClosingValues.Find(IMistType? subject, ValueGap gap, IClosingFacts facts, ITypeReading reading)`, a `readonly struct` of `Parameter` and `Argument` | Borrowed | Absent for no type, no construction and no match | The type's own slots in order, then the enclosing closing's. Stops at the first match. `ValueGap` says which arguments count, so no delegate |
| `StorageNeedsValue` | LINQ | `bool ClosingValues.StorageNeedsValue(IMistType subject, IClosingFacts facts, ITypeReading reading)` | Borrowed | False for an intrinsic and for `unknown` | Tuple elements in order at any depth, stopping at the first. No enumerator |
| `NoValue`, `UnknownStorage`, `SlotRead` | methods | `ITypeParameter? ClosingValues.NoValue(IMistType subject, LookupResult? member, IClosingFacts facts, ITypeReading reading)` | Borrowed | Absent where the read or the storage has a value, and for every other member | A projected read, then the slot found as itself, then storage. Storage asks the written type's refinement before its owner's unknown. The substitution is made once, and only if one is needed |
| `UnknownSlots(declaring, substitution)` | iterator | Part of `NoValue` | Borrowed | Absent | The iterator had one consumer, which took its first element. The walk returns it, so a later slot is still never substituted |
| `HoldsStorage` | pattern | `bool ClosingValues.HoldsStorage(LookupResult member, IClosingFacts facts)` | Borrowed | False for an instance member and for a static property without backing storage | Static before backing storage |
| `Refuse`, `RefuseCreation`, `ReportRefusal` | methods | `ClosingRefusal? ClosingValues.Refusal(IMistType subject, LookupResult? member, IClosingFacts facts, ITypeReading reading)` and `CreationRefusal(IMistType subject, IClosingFacts facts, ITypeReading reading)`: a class of `Parameter` and optional `Member` | New object, its parameter borrowed | Absent when nothing is refused | The member is named only for a field or a property that is no projected slot. Allocated only for a refusal. C# reports it once, at the node it was given |

The slice asks for what it cannot read:

| Contract | Asks |
|---|---|
| `IValueSlots` | Whether a slot is dependent, a pack or a method's own. Predicates, since comparing a CLR enum in Mist boxes (MIST-4901) |
| `IRefinementProofs` | The refinement a type names, the type under it, forwarding, implication, a readonly stampable domain, known values |
| `IAdmittedValues` | Whether one set of values is inside another |
| `IRefinementArgumentSteps` | Completing a domain and interning the argument |
| `IClosingFacts`, `IMemberClosing` | The unwrapped type, the span definitions, a property's projected slot and backing storage, and what a slot is closed with along a member's path |

`ITypeReading.FormOf` tells a refinement from an unknown value and from `unknown`. In C# a `RefinementArgument` is an
`UnknownValueType`, so the order of those tests carried the distinction before.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Construction/Binding/RefinementDomains.ProgramModelSeed.cs`, `ClosingValues.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Construction/Binding/RefinementClosings.cs` | Keeps the interface of the binder, Stage 5 and the tests, types answers as C# entities and reports a refusal | Its callers, the entities and the diagnostics are Mist's |
| `Construction/Binding/RefinementClosingFacts.cs` | Hands questions to the proofs, substitution, projection and the interner | Those services are Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10, Release harness over the Debug compiler assemblies, best of five runs of
100,000 after warm-up. The machine was shared, so the times are rough and the byte counts exact. The seed twin allocates
what the Mist slice does.

| Operation | Before | This contract, in Mist |
|---|---|---|
| A refinement closes a slot, already interned | 78 ns, 0 B | 103 ns, 32 B |
| A plain type is left as it is | 10 ns, 0 B | 28 ns, 32 B |
| A refined slot is found | 46 ns, 0 B | 80 ns, 0 B |
| No slot is found | 40 ns, 0 B | 60 ns, 0 B |
| Creation through an unknown slot | 43 ns, 0 B | 72 ns, 0 B |
| Storage of a nested tuple | 183 ns, 64 B | 174 ns, 0 B |
| A static field through an unknown slot | 574 ns, 1,832 B | 579 ns, 1,744 B |
| A static field through a literal | 608 ns, 1,776 B | 676 ns, 1,688 B |
| A slot read through a refinement | 394 ns, 1,592 B | 425 ns, 1,616 B |

## Proof

| Claim | Where |
|---|---|
| Eligibility, completion and proof order, domain choices, slot order, span and intrinsic exceptions, inherited storage | `RefinementClosingDecisionTests`, Tier 1, with directly constructed entities and stub `IRefinementProofs`, `IAdmittedValues`, `IClosingFacts`, `IMemberClosing` and `ITypeReading` dependencies |
| Domain proof selection and lazy evaluation | The same class checks forwarding before implication, unknown source values before domain values, and the everything fallback only for an unknown domain |
| Inherited storage selection and lazy evaluation | The same class supplies substituted arguments as facts and checks own-before-enclosing order, stopping at the first unknown and asking for one closing |
| The Mist path ran | The same class compares the assembly of each type with the one the build selected |
| Real domains, interning, projected reads and the exact refusal answer as before | `RefinementClosingDomainTests`, `RefinementSlotResolutionTests`, `ReadonlyStampableDomainDecisionTests`, `ClosingHasNoValueDecisionTests`, Tier 1, unchanged |
| Everything else is unchanged | The full suite on both builds |
