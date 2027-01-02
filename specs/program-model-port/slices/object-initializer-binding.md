# Slice: object and collection initializer binding

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4983.
Requirements 1 to 7 of [property-initializers](../../property-initializers/requirements.md) and the initializers of
[target-typed-new](../../target-typed-new/requirements.md) are the behavior it keeps.

**Path.** It starts where `ObjectInitializerBinder.Bind` is given the block of a `new` expression and ends where each
entry's `ObjectInitializerAssignment` is constructed. It covers the walk over the entries, which of them name storage and
which stand for a call to `Add`, why a target is refused, the target and failure state a value is bound under, and what
each outcome records. Looking a member up, binding a value, selecting an overload, converting and reporting are services
it asks.

## Mapping

The path has no source `out` parameter, iterator method or generated equality. "Borrowed" means the helper stores the
reference it was given and never copies or changes it. Values are `Expression` objects seen as `IFailureValue`, and
every syntax node, type, method and lookup result in an answer is the one a service returned.

| C# operation | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `block?.Assignments is not { }` | Inline | `PropertyAssignmentListNode? ObjectInitializers.Entries(PropertyInitializerBlockNode? block)` | Pure | The block's own list node | Absent for no block and for a block that assigns nothing | The caller then answers with the shared empty list and creates no adapter |
| The loop over the lead and the repeated entries | `foreach` | `void ObjectInitializers.Bind(PropertyAssignmentListNode entries, IInitializerSteps steps)` | The adapter owns the result list for one call | Entries by reference | None | In written order, each entry finished before the next. The list is sized once |
| `Add`, the named entry | static method with effects | The private `Assign` | Borrowed for one entry | The entry node and the lookup result go into the record unchanged | A refused name still binds its value, without a target | Lookup, refusal, value, literal admission, conversion, ownership, record |
| `MemberResolution.StorageLookup` and its `with { Reported }` copy | record struct and record copy | `readonly struct InitializerStorage`: `Type`, `Found`, `IsReported`. The copy is a local flag | Borrowed for one entry | Not compared | `Type` is absent for anything but instance storage. `IsReported` marks a refusal the lookup made | No allocation |
| `ReportNotStorage` | static method with effects | `InitializerRefusal ObjectInitializers.RefusalOf(LookupResult found, IInitializerSteps steps)`, then `IInitializerSteps.Refuse` | Pure | By the kind of the result | Static storage, then a method group, a type or an enum member. None for a missing or ambiguous name, which lookup reports | Asked only where there is no storage and nothing was reported. One report at most |
| `AddElement` | static method with effects | The private `Collect` | Borrowed for one entry | As for a named entry | An entry of neither form is reported and records nothing | The value is bound before `Add` is looked up, in the context around the block |
| `MemberResolution.MemberLookup` | record struct | `readonly struct InitializerMember`: `Found`, `Constructed`, `IsReported` | Borrowed for one entry | Not compared | No methods refuses the entry, and the record keeps the value | No allocation |
| `StorageType(found)` | static method | `IMistType? ObjectInitializers.StorageType(LookupResult found)` | Pure | The member's own declared type | Absent for anything but a field or a property | Asked only for an unreported `Add` that is not a method |
| `OverloadChoice<Method>` | Generic class | `IInitializerChoice`: `Selected`, `Close(declared)`, `Record(arguments)`, `Convert()`, `Retain()` | Lives for one entry | `Selected` is the declaration | `Retain` gives the error expression that holds the value | One adapter for each element whose `Add` is a method |
| The two `ConvertAll` calls | Lists | Two `List<IMistType>` built by `Collect` | The closing record and the entry each keep theirs | Types by reference, in declared order | None | Type arguments are closed, then recorded, then the parameter types are closed, because closing interns |

The record's `IsTargetFailed` is set where a name or `Add` was refused. It is not set for a member whose declared type
failed, which only the value's context is told, or for an `Add` whose overloads refuse the value.

### What the contracts do not say

None of these decides where an entry goes.

| Member of `IInitializerSteps` | Reads or does |
|---|---|
| `Storage(entry)` | `MemberResolution.ResolveStorage` at the entry, which reports a missing or ambiguous name and records the closing |
| `Methods(found)` | The methods of a `MethodGroupResult`, which is still a C# class. Absent for any other result |
| `IsEnumMember(found)` | Whether it is an `EnumMemberResult`, for the same reason |
| `IsTypeFailed(found)` | `AssignmentTargets.HasFailedMemberType` |
| `Refuse(entry, refusal)` | MIST0382 for static storage and MIST0381 for the rest |
| `RefuseForm(entry)`, `RefuseCall(entry, stored)` | The unsupported form, and MIST0363 for an `Add` that is storage |
| `Value(written)` | `ExpressionBinder.BindExpression` in the context around the block |
| `ValueFor(written, target, isFailed)` | The same inside `PushTargetType`, which is undone before it returns or throws |
| `Admit(value, target)`, `Convert(value, target)`, `Own(value, found)` | `NewtypeLiterals.Admit`, `ImplicitConversions.At`, and `OwnedProvenance.At` for the member's ownership |
| `FindAdd(entry)` | `MemberResolution.Resolve` of `Add` on an instance, extensions included |
| `Choose(entry, add, value)` | `EnumReading.Choose` over `OverloadResolution.Select`, trial and retry included |
| `Assign(...)`, `Append(...)` | Construct the `ObjectInitializerAssignment`, under `MemberResolution.StorageName` for a named entry |

`IInitializerChoice.Retain` is `OverloadFailure.Retain` with the withholding frames of `Add`, `Record` is
`ConstraintClosureRegistry.RecordMethod`, and `Convert` is `ImplicitConversions.AtParameters` in the chosen form.

## The bridge

| File, in `Construction/Binding/Expressions` | Role | Removed when |
|---|---|---|
| `ObjectInitializers.ProgramModelSeed.cs` | Seed twin for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `ObjectInitializerBinder.cs` | Implements the two contracts and constructs the final records | The expression binder, overload selection and the model entities are Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10 over the Debug compiler assemblies, best of nine rounds of 3,000 calls
and then the better of two runs. Each call is a whole `ObjectInitializerBinder.Bind`, lookup, binding and final records
included. The machine was shared, so the times are rough. The byte counts repeated exactly in both runs.

| Block | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| None | 7 ns, 0 B | 8 ns, 0 B | 9 ns, 0 B |
| `{ }` | 9 ns, 0 B | 10 ns, 0 B | 10 ns, 0 B |
| `{ Size = 1 }` | 2,536 ns, 1,936 B | 2,416 ns, 1,984 B | 3,132 ns, 1,880 B |
| `{ 1 }` | 6,976 ns, 8,656 B | 7,142 ns, 8,648 B | 7,704 ns, 8,584 B |
| `{ Size = 1, Size = 2, 3, 4 }` | 19,474 ns, 21,016 B | 20,038 ns, 20,952 B | 19,192 ns, 20,616 B |

The adapter is one more object for each block that assigns something, 48 B. A `new` expression without one allocates
nothing here, as before. The Mist column also runs every other slice in Mist.

## Proof

| Claim | Where |
|---|---|
| The order of the steps for both kinds of entry, one refusal at most, the failure state a value is told and the one that is recorded, an entry of neither form, and the kinds of refusal | `ObjectInitializerDecisionTests`, Tier 1 |
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | The same class |
| One shared empty result, the restored context, literal admission, a tuple element's recovered name, a generic `Add` closed over its element, and the enum trial inside another | `ObjectInitializerBindingTests`, Tier 2 |
| Accepted and refused targets with their anchors, `Add` closed over its owner, and `Add` missing or not callable | `InitializerTargetBindingTests`, Tier 2, unchanged |
| Retained and withheld overload failures, the recorded closing and the owned copy | `FailedOverloadRetentionBindingTests`, `ProjectedWithholdingBindingTests`, `MemberClosingRecordingTests` and `ImplicitCloneTests`, Tier 2, unchanged |
| Everything else is unchanged | The full suite on both builds |

The grammar produces no entry of neither form, so only Tier 1 reaches that refusal.
