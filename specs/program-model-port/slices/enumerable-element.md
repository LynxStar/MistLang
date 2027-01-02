# Slice: sequence element and loop members

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4935.
Requirements 2, 3 and 5 of [iterators-enumerables](../../iterators-enumerables/requirements.md), 6 of
[flags-enums](../../flags-enums/requirements.md) and 13 of [variadics](../../variadics/requirements.md) are the
behavior it keeps.

**Path.** It starts at the type of a collection. It covers whether that type is a sequence, which conformance gives the
element, what a `foreach` binds, and which members of the enumerator the loop calls. Looking a member up, composing a
substitution, judging a conditional copy and storing a closing are services it asks.

## Mapping

There is no `out` parameter on the path. "Borrowed" means the helper stores the reference it was given and never copies
or changes it. Every type and member in an answer is the model's own, or what the substitution service returned.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `Of(collection)` | static method | `IMistType? SequenceElements.Of(IMistType collection, ISequenceClosing unclosed, ISequenceFacts facts)` | Borrowed for the question | The array's own argument, or the element as closed without the interner | Absent for a type that is not a sequence. A namesake or a lone `GetEnumerator` is not one | The array first, then the search |
| `Search` | recursion over a record-like substitution | Private. Carries an `ISequenceClosing` | The closing is immutable, so a branch cannot change its sibling's | Definitions by qualified name | Absent past 32 steps, as before | Depth first. A construction closes its enclosing instantiation, then its own arguments through the closing outside both, then binds them |
| `Reached(member, closing)` | iterator | Private. Fused with the search that reads it | No list and no cursor | Listed abstracts, then conformances, then the base, each in written order | None | Lazy, as before. A listed abstract past the answer is never asked whether it conforms |
| `Argument(type, definition)` | pattern | Private | Pure | By qualified name | Absent without arguments | No allocation |
| `FlagsOf(collection)` | pattern | `IEnumType? SequenceElements.FlagsOf(IMistType collection, ISequenceFacts facts)` | Borrowed | The declaration | Absent for an ordinary enum | No allocation |
| `OfLoop(collection)` | static method | `IMistType? SequenceElements.OfLoop(...)`, with the parameters of `Of` | Borrowed | A flags enum is its own element, without its alias or refinement | As `Of` | Flags first, as before |
| `FromClr(collection, context)` | static method | `IMistType? SequenceElements.Bound(..., ISequenceLifting lifting)` | Borrowed | The lifted element is interned | As `OfLoop` | The element is searched once. It was searched twice whenever it was not lifted |
| `Declaring(type)` | recursion | `IMistType SequenceElements.Declaring(IMistType subject)` | Pure | The declaration behind aliases, refinements and constructions | Never absent, since every C# type is a `MistType` and the old absent answer could not occur. An alias with no target is its own | No allocation |
| `EnumerationMembers` | record struct | `class LoopMembers`: `GetEnumerator`, `MoveNext`, `Current` | The caller reads it once | The original members, never closed copies | A missing member stays absent beside the others | One object where there is a `GetEnumerator`. The adapter keeps the record struct for the binder |
| `Members(collection, node, scope, context)` | static method with effects | `LoopMembers? LoopMembers.Of(IMistType collection, ILoopSteps steps)` | The steps live for one loop | As above | Absent for an intrinsic collection, or without a parameterless instance `GetEnumerator` | In the same order: each member is found, closed and recorded before the next. Only the return type of `GetEnumerator` is closed |
| `Parameterless(group)` | `FirstOrDefault` | Private | Pure | The first match in the group's order | Absent for no group or no match | Stops at the match |

The order of closing and recording is observable. Closing interns, and the emitter reads constructions and closings in
the order they were made.

### What the contracts do not say

None of these decides which element or member is chosen.

| Member | Reads or does |
|---|---|
| `ISequenceClosing.Apply`, `Within`, `Bind` | `TypeSubstitution.Apply`, `ThroughPath` for one enclosing instantiation, and `Extend` with a declaration's own parameters |
| `ISequenceClosing.Conforms(declaration, listed)` | `CopyingMembers.Conforms` |
| `ISequenceFacts.Unwrap`, `DeclaredEnum`, `ConformancesOf` | `Ancestry.Unwrap`, `EnumClosings.Declared`, and the list the entity holds |
| `ISequenceLifting.Lift(element)` | `RunTimeClosings.Lift` with the model's `void` and interner |
| `ILoopSteps.Find(declaring, name)`, `MethodsOf(found)` | `TypeMemberLookup.Find` for an instance member, and a group's methods |
| `ILoopSteps.ClosingOfMethod`, `ClosingOfProperty` | `TypeSubstitution.ForPath` and `ForMember` with the interner |
| `ILoopSteps.RecordMethod`, `RecordProperty` | The closure registry, at the loop's node and scope |

## The bridge

| File, in `Construction/Binding` | Role | Removed when |
|---|---|---|
| `SequenceElements.ProgramModelSeed.cs`, `LoopMembers.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `EnumerableElement.cs` | Keeps the interface of the statement binder, `ParamsCollection` and Stage 5, and types the answers as the C# entities | Its callers and the entities are Mist's |
| `SequenceReading.cs` | Implements the four contracts | Substitution, lookup, the interner and the closure registry are Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10, Release harness over the Debug compiler assemblies, best of seven runs
of 100,000 after warm-up. The machine was shared, so the times are rough and the byte counts exact.

| `EnumerableElement.Of` | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| An array | 13 ns, 0 B | 19 ns, 0 B | 21 ns, 0 B |
| `List<T>` through `IList`, `ICollection` and `IEnumerable` | 932 ns, 3,800 B | 1,270 ns, 2,648 B | 1,141 ns, 2,648 B |
| A class that is not a sequence | 84 ns, 336 B | 38 ns, 0 B | 41 ns, 0 B |

The iterator and its filter are gone. A closing adds one 24 B adapter for each construction that binds something.

## Proof

| Claim | Where |
|---|---|
| The order of the lists, laziness, a withheld abstract, the depth limit, lifting, flags, wrappings, member choice, incomplete sets and the order of the steps | `SequenceDecisionTests`, Tier 1 |
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | The same class |
| Substitution through bases, conformances and enclosing instantiations; no sequence from a namesake | `EnumerableElementConformanceTests`, Tier 1, unchanged |
| A conditional copy gives an element only where it conforms | `CopyingMemberTests`, Tier 2 |
| The three closings at the loop, also through generic bases | `MemberClosingRecordingTests`, Tier 2 |
| Flags enums in loops and `params` | `FlagsLoopBindingTests`, Tier 2, unchanged |
| Everything else is unchanged | The full suite on both builds |
