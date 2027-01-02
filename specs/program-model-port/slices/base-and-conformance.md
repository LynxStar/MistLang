# Slice: base classification and conformance slot mapping

The [requirements](../requirements.md) say what a slice owes and the [design](../design.md) how one is built. This
file holds the mapping for MIST-4918. The behavior is requirement 20 of `specs/abstract-type-unification` and the base
list rules of the class and struct inheritance specs.

**Path.** It has two parts. The first starts at a declaration's base list and ends when each entry is the base, an
abstract, or refused. The second starts at a `with` block and ends when its mappings are registered or refused. Names
are resolved, types are closed and entities are created by C#, because scopes, substitutions and entities are still C#.

## Mapping

Every decision is in Mist, in `Source/Mist.ProgramModel/Construction/Resolution/`. "Borrowed" means the helper stores
the reference it was given and never copies or changes it.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `BaseTypeResolver.Resolve` | loop over a copied list, a visited set | `void BaseListClassification.Classify(TypeDeclarationNode declaration, IMemberType owner, IBaseListEntities entities)` | One instance per builder context, which holds the visited owners. The declaration and the entities are borrowed for the call | Owners by reference. The second visit does nothing, even while the first still runs | None of its own | The entries are read in place, so the list is gone. Each entry is resolved and recorded before the next is read |
| `TryResolveConcreteBase`, `ResolveAbstractBase` | `bool` return that means "consumed", and reports as it goes | `BaseEntryOutcome BaseListClassification.Outcome(IMemberType owner, bool isFirst, IMistType resolved, bool isFailed)` | Pure | By value | The outcome is the error: `ClassListsStruct`, `StructListsClass`, `ConcreteAmongAbstracts`, `NotAbstract`. `UnresolvedBase` and `Ignored` were reported by the resolver | No allocation |
| `CopyAccess` of an entry | C# enum | `enum BaseEntryAccess`: `Withheld`, `Copied`, `Written` | By value | By value | `Withheld` skips the entry before its name is resolved, so nothing is reported for it | As before |
| `ConformanceBuilder.Build` | early returns, reports as it goes | `void ConformanceMapping.Build()` on `ConformanceMapping(WithDeclarationNode declaration, IConformanceEntities entities)` | One instance per block; both are borrowed | Entities by reference | `enum ConformanceRefusal`, at most one for the block and one for each mapping | In the same order |
| The tuple of `ResolveAbstract` | value tuple | `class NamedAbstract`: `Definition`, `Arguments` | The caller owns it; types are borrowed | Never compared | A failed definition is the error type | One object per block |
| `Resolve(conformer, named, mapping, node)` | list result | Private. Adds to the block's mappings or unresolved names | The block owns both lists | Mappings by reference, in written order | An empty answer is the refusal | One list per mapping, as before |
| `FindSlots` | list result, two local functions | Private. Reads `IReadOnlyList<ReachedAbstract> IConformanceEntities.Reached(conformer, named)` | The lists live for one mapping | Slots by reference, in the order reached, methods before properties | Empty for a name no abstract declares | Eager, as before. The reached abstracts were already copied to a list |
| `AbstractInheritance.Reached` tuple | iterator of value tuples | `class ReachedAbstract`: `Declarer`, `Definition`, `Closing` | The list owns it | By reference | None | One object per reached abstract |
| `Slot` | record, never compared or copied | `class MappedSlot`: `Declarer`, `Method`, `Property`, `Declared`, `Filling` | The mapping owns it | By reference. `Declared` is the slot as written, and `Method` is it closed | None | One object, as before. `Filling` is absent unless a reached abstract has a slot with type parameters, so most slots hold no closure |
| `Pair` | list result, `Take(2)` over a lazy filter | Private. Counts matches and stops at the second | As above | Source and slot are the original entities | A second match cancels every slot of the mapping | The third candidate is never read, as before |
| `Close(Method)`, `Close(Parameter)`, `Close(Property)` | object initializers, list copies | Private. Each asks `IConformanceClosing.Apply` and answers the original when nothing changed | A copy is owned by its mapping | The original by reference when unchanged | None | A copy only when a type changed |
| `SlotSignatures.SameReturnPassing` | static method | `bool ConformanceMapping.SameReturnPassing(MemberModifiers slot, MemberModifiers filler)` | Pure | Value | None | No allocation. `SlotSignatures` calls it |

No helper on the path has an `out` parameter, an iterator of its own or a `with` copy. The iterator it reads,
`AbstractInheritance.Reached`, belongs to another path and was already materialized here.

### What the contracts do not say

Three Mist abstracts are implemented by C# classes. Each member reads one fact, calls one existing service or stores
one result. None decides.

| Member | Reads or does |
|---|---|
| `IBaseListEntities.AccessOf(entry)` | `CopyingMembers.Access` |
| `IBaseListEntities.Resolve(entry)` | Marks the closing site, then resolves the entry through `ScopeResolver` |
| `IBaseListEntities.AsCopied(resolved)` | The type with the owner's discipline slot read as its copied slot |
| `IBaseListEntities.IsFailed(type)`, `IConformanceEntities.IsFailed(type)` | Whether it is the error type |
| `IBaseListEntities.Record(entry, resolved, outcome)` | Stores the base, the abstract or the unresolved mark, or reports the outcome's descriptor |
| `IConformanceEntities.ResolveConformer()`, `ResolveAbstract()` | `ScopeResolver`, for the names of the block |
| `IConformanceEntities.Construct(conforming, definition, arguments)` | Marks and records the closing, then interns the construction |
| `IConformanceEntities.Reached(conformer, named)` | `AbstractInheritance.Reached`, each with its substitution extended by `TypeSlots.Closing` |
| `IConformanceEntities.Find(conformer, mapping)` | `TypeMemberLookup.Gather` and the lookup's own decision |
| `IConformanceEntities.MethodsOf(source)`, `ClosingOfProperty(source)`, `ClosingOfMethod(source, method)` | The group's methods, and the substitution along the path to a member |
| `IConformanceEntities.Applied(type, declarer, conformer)` | `TypeSlots.Applied` |
| `IConformanceEntities.MethodSignature(method, closing)`, `TypeSignature(type, within)` | `OverloadSignature` with exact passing. Absent when a type is unresolved |
| `IConformanceEntities.CopyMethod`, `CopyParameter`, `CopyProperty` | A new C# method, parameter or property with the closed types and everything else shared |
| `IConformanceEntities.MapMethod`, `MapProperty` | A new mapping entity, with its native dispatch for a method |
| `IConformanceEntities.Declare(...)`, `AddToConformer`, `AddToProgram` | The conformance entity and the two lists that hold it |
| `IConformanceEntities.Refuse(...)` | Reports a refusal's descriptor at the block |
| `IConformanceClosing.Apply(type)`, `Expand(parameter)` | `TypeSubstitution.Apply`, and `ValuePack.Expand` for a parameter that holds a pack |

Interning is observable, since the emitter reads constructions in the order they were interned. So the mapping
entity, whose dispatch interns, is made as soon as its slot has one match, and a later slot can still cancel it.

## Kept as they were

- Only the first entry of a class or struct can be its base. An abstract has no base, so its first entry is no exception.
- The same concrete type is refused by kind in the first position and as a concrete type in any other.
- An unresolved first entry of a class or struct marks the owner. Any other unresolved entry only loses itself.
- A slot with type parameters of its own is filled only for the comparison. The mapping keeps it as declared.
- A failed conformer and a failed abstract are both resolved, so each is reported, and nothing else is.
- The conformance is registered even when every mapping was refused, and the names of the refused ones are kept.
- A `with` block adds no base: the abstract stays out of `BaseAbstractTypes`.

## Beside the path

| Helper | Why it stays |
|---|---|
| `TypeMemberLookup.Gather`, `CandidateSet` | The member search. This path only asks it |
| `AbstractInheritance`, `TypeSlots`, `TypeSubstitution`, `ValuePack`, `OverloadSignature` | Shared services of other paths |
| `NativeSlotFills.DispatchForMapping` | Stage 5's reading of CLR slots |
| `CopyingMembers` | Decides which members of a projection copy its element |
| `ConformanceAnalyzer` | Judges a finished conformance, such as one that repeats the base list |

## Cost

Measured on an Apple arm64 machine with .NET 10, Release harness over the Debug compiler assemblies, other work on the
machine. Each time is the best of eight batches after warm-up, in the best of three runs.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| A class with a base and two abstracts | 6.2 us, 8,558 B | 6.2 us, 8,518 B | 6.6 us, 8,806 B |
| A `with` block that maps three methods through a generic abstract | 17.2 us, 42,664 B | 16.9 us, 40,040 B | 17.0 us, 40,328 B |

The figures include resolving the names and searching the members. Nothing that was lazy is materialized now: the
reached abstracts and the slots were lists before. Each reached abstract adds one object and its closing.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `BaseListClassification.ProgramModelSeed.cs`, `ConformanceMapping.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `BaseTypeResolver.cs`, `BaseListEntities.cs` | Hold the visited set for the builders, and implement `IBaseListEntities` over the C# classes | The type builders, `ScopeResolver` and the types are Mist's |
| `ConformanceBuilder.cs`, `ConformanceEntities.cs`, `ConformanceClosing.cs` | Run each pending block, and implement the other two abstracts | Scopes, substitutions, members and the diagnostic bag are Mist's |

## Proof

| Claim | Where |
|---|---|
| Every outcome by owner, position and resolved type; withheld and copied entries; order, and a second visit during the first | `BaseListClassificationDecisionTests`, Tier 1 |
| Every refusal, slot order, closing, cancellation, exact passing and returns, both registrations | `ConformanceMappingDecisionTests`, Tier 1 |
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | Both classes above |
| The same through scopes, lookup and substitution | `BaseListClassificationTests`, `QualifiedNominalBaseResolutionTests`, `ConformanceResolutionTests`, `ConformancePropertySlotTests`, `WithBlockResolutionTests`, Tier 2, unchanged |
| Everything else is unchanged | The full suite on both builds |
