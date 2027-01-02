# Slice: property pattern binding

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4950.
Requirements 2, 5 and 6 of [pattern-matching](../../pattern-matching/requirements.md) and Requirement 7 of
[runtime-dependent-values](../../runtime-dependent-values/requirements.md) are the behavior it keeps.

**Path.** It starts at `PatternBinder.BindPropertyPattern` and ends where that method constructs the `PropertyPattern`.
It covers which type the members are looked up on, what each subpattern is matched against, why a name is refused, and
which failures reach the finished pattern. Resolving a name, looking a member up, binding a nested pattern, declaring a
name and reporting are services it asks.

## Mapping

The path has no source `out` parameter, iterator or `with` copy. "Borrowed" means the helper stores the reference it
was given and never copies or changes it. Every type and lookup result in an answer is the one a service returned.

| C# operation | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| The leading type and the narrowed receiver | Inline, with a closure that sets a captured flag | `TypeResolution PropertyReceiver.Of(IMistType scrutinee, bool isFailed, IMistType error, IPropertyReceiverSteps steps)` | Borrowed for one pattern | The type test's own narrowed type, or the present part of the scrutinee | A failed scrutinee, name, alias or test, and a pack where one type belongs, which gives the error type | The scrutinee is un-lifted first even when a type is written, because that interns. Then name, pack, alias, clone substitution, un-lifting and test. No closure |
| The subpattern loop | Inline | `PropertySubpatterns? PropertySubpatterns.Bind(TypeResolution receiver, int count, IMistType error, IPropertySubpatternSteps steps, ITypeReading reading)` | The caller reads the result once | `NarrowedType` is the receiver, or the error type once a name had no storage | Absent where a nested pattern formed nothing or the receiver answers no members, and then no later subpattern is visited and no name is declared | In written order. Each member is found, then bound, before the next. One object |
| `MemberResolution.StorageLookup` at this caller | record struct | `readonly struct SubpatternStorage`: `Type`, `Found`, `IsReported` | Borrowed for one subpattern | Not compared | `Type` is absent for anything but instance storage. `IsReported` marks a refusal the lookup made | No allocation |
| `DependentValue(found, expand)` | static method with a delegate | `IMistType? PropertySubpatterns.DependentValue(LookupResult found, ITypeReading reading, IPropertySubpatternSteps steps)` | Pure | The domain entity, or what its expansion returned | Absent for anything but a dependent slot that is not a pack and has a domain | Asked only where there is no storage. An alias is expanded only there |
| `ReportSubpatternNotStorage` | static method with effects | `SubpatternRefusal PropertySubpatterns.RefusalOf(LookupResult found, IPropertySubpatternSteps steps)`, then `IPropertySubpatternSteps.Refuse` | Pure | By the kind of the result | Static storage, then a method group, a type or an enum member. None for a name already reported | One report at most |
| `subpatterns.Any(...)` and the record copies of `IsFailed` | LINQ | Carried by `PropertySubpatterns.IsFailed` | Value | Value | The receiver, a refused name, or any bound subpattern | Folded in the loop, without an enumerator |

The whole-value name is declared after the last subpattern, with the receiver's type and the receiver's failure. A
refused member therefore fails the pattern but neither the type nor the failure state of that name.

### What the contracts do not say

None of these decides what a subpattern is matched against.

| Member | Reads or does |
|---|---|
| `IPropertyReceiverSteps.Present(subject)` | `OptionalLifting.NonVoidPortion` with the model's interner |
| `IPropertyReceiverSteps.NamedType()` | `ResolveNamedTypeWithFailure` at the written name. Absent where none is written |
| `IPropertyReceiverSteps.SingleType(named)` | `PackPosition.AsSingleType`, which reports. Absent for a refused pack |
| `Expand(alias)`, `IsFailed(alias)` | `ScopeResolver.ExpandAlias`, and the flag the entity holds, read after the expansion |
| `IPropertyReceiverSteps.Tested(named)` | `CloneConversionBody.Tested` against the scrutinee |
| `IPropertyReceiverSteps.Test(tested, isFailed)` | `PatternBinder.BindTypeTest`, which other patterns share. The adapter keeps the bound test |
| `IPropertySubpatternSteps.Storage(index, receiver)` | `MemberResolution.ResolveStorage` at the subpattern's syntax, which reports a missing or ambiguous name |
| `IPropertySubpatternSteps.ThroughReceiver(slot, receiver)` | `InstanceSlotRead.ThroughReceiver` |
| `IPropertySubpatternSteps.AnswersMembers(receiver)` | `MemberResolution.AnswersMembers` |
| `IPropertySubpatternSteps.IsMethodGroup`, `IsEnumMember` | The two results that are still C# classes |
| `IPropertySubpatternSteps.Refuse(index, receiver, refusal)` | MIST0350 for static storage and MIST0349 for the rest, at the subpattern |
| `IPropertySubpatternSteps.BindMember(...)` | The recursive `Bind` with the original permission, and the finished `PropertySubpattern` under its storage name. Absent for no pattern, else whether it failed |
| `IPropertySubpatternSteps.Declare(receiver, isFailed)` | `PatternBinder.Declare` where a name is written |

## The bridge

| File, in `Construction/Binding` | Role | Removed when |
|---|---|---|
| `PropertyReceiver.ProgramModelSeed.cs`, `PropertySubpatterns.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `Expressions/PatternBinder.Properties.cs` | Implements the two contracts and constructs the final nodes | The binder, the resolver and the model entities are Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10, Release harness over the Debug compiler assemblies, best of seven runs
of 50,000 after warm-up. Each run is a whole `PatternBinder.Bind`, lookup and final nodes included. The machine was
shared, so the times are rough and the byte counts exact.

| Pattern | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| `{ }` | 112 ns, 168 B | 118 ns, 248 B | 116 ns, 248 B |
| `{ Name: _ }` | 889 ns, 1,488 B | 866 ns, 1,528 B | 877 ns, 1,528 B |
| `Dog { Breed: _, Name: _ }` | 2,772 ns, 3,616 B | 2,588 ns, 3,680 B | 2,608 ns, 3,680 B |

The adapter and the result are two more objects for each pattern. The closure over the pattern's locals and the
enumerators are gone.

## Proof

| Claim | Where |
|---|---|
| The order of the steps, each source of failure in the leading type, early exits, which refusals cost the narrowed type, silent misses, unknown and error receivers, and the kinds of refusal | `PropertyPatternDecisionTests`, Tier 1 |
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | The same class |
| A dependent slot gives its domain, a pack does not, and only an alias is expanded | `PropertySubpatternDependentValueTests`, Tier 1, on the new contract |
| A refused member leaves later and repeated members and the whole-value name usable; a pack or failed alias in front; the clone substitution | `PropertyPatternResolutionTests`, Tier 2 |
| Static, method, variant and missing members; slots through a receiver; recovery from a failed scrutinee | `ContextualExpressionStorageContractTests`, `SlotReadFragmentBindingTests` and `PatternFailureRecoveryTests`, Tier 2, unchanged |
| Everything else is unchanged | The full suite on both builds |
