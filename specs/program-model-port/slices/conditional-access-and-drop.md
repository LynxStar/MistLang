# Slice: conditional member access and the drop of a task

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-5018.
Requirement 3 of [optional-types](../../optional-types/requirements.md), requirements 7 and 8 of
[drop-semantics](../../drop-semantics/requirements.md) and the `OptionalMethodCallSuffix` and
`OptionalMemberAccessSuffix` productions are the behavior it keeps.

**Path.** It has two entries. One is a `?.` suffix, from `PostfixBinder.BindPostfixSuffix` to the group or access the
suffix becomes. The other is a call that yields a task, or an `await`, to the call or its `Drop`. It decides whether a
receiver admits `?.`, which receiver a written `Drop` is taken from, what the access becomes, whether a member is hidden
behind an unknown closing, where a drop is inserted, which type its `Drop` is found on, and who owns a report made about
a receiver that analysis has yet to judge. The ordinary `.` access uses the last and the hidden check too, and the call
of a value uses the last. Its own order stays in `PostfixBinder`. Lookup, closing, lifting, task recognition, overload
choice and reporting are services.

## Mapping

"Borrowed" has the meaning the design gives it. Values are `Expression` objects seen as `IFailureValue`.

| C# operation | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `AutoDrop` | static method | `IFailureValue TaskDropBinding.Insert(IFailureValue invocation, ITaskDropSteps steps)` | The call is borrowed | The call itself comes back where no drop is inserted | None | The target is read only as far as the decision needs. Nothing is looked up for a call that keeps its task |
| `BindDrop` | static method with effects | `IFailureValue TaskDropBinding.Bind(IFailureValue held, bool isImplicit, ITaskDropSteps steps)` | The task is borrowed, the call is new | `Drop` is found on the present type's own object | Without a method, an error expression that has no children | One lookup, then one invocation without arguments. The invocation does not insert another drop |
| `BindConditionalAccessCore` | static method with effects | `IFailureValue ConditionalAccess.Bind(IFailureValue receiver, string name, IConditionalAccessSteps steps)` | The receiver is borrowed, the result is new | Types and lookup answers are the objects the services returned | See below | See below |
| `MemberLookup` and its deconstruction | record struct | `MemberAnswer`, which [type literals](type-literal-binding.md) already publish | Lives for one access | Not compared | `IsReported` becomes the access's failure flag | No allocation |
| The arguments of its three `MemberAccessExpression`s | Inline | `readonly struct ConditionalMember`: `Name`, `Type`, `Found`, `IsFailed`, `BoundReceiver`, `Present` | Lives for one call | Not compared | `IsFailed` is set by a hidden member and by a reported lookup, never by a refused receiver | No allocation |
| `HiddenOn` | static method with effects | `bool MemberFailures.Hides(IConstructedType? constructed, LookupResult found, IHiddenMemberSteps steps)` | Pure apart from the report | Not compared | True only after its one report | An absent construction, then the kind of member, then the closing. The member is judged only after all three |
| `RetainReceiverFailure` | static method over a closure | `IFailureValue MemberFailures.Retain(IFailureValue receiver, func<IFailureValue> bind, IReadOnlyList<IFailureValue>? arguments, IReceiverFailureSteps steps)` | The receiver and arguments are borrowed | The bound result is returned unchanged unless one report is deferred | See below | `bind` runs once on each path |
| The captured `result` and `DiagnosticBag.Withheld` | Captured local, struct | `IWithheldBinding`: `Value`, `Count`, `Commit()`, `Discard()` | One for each receiver that awaits analysis | By reference | If `bind` throws, the bag restores its list and nothing is committed | One object, on that path only |

The path has no source `out` parameter, iterator or record copy. `TypeSubstitution` crosses as `IClosingSubstitution`.

**A conditional access** runs in this order.

1. A receiver that does not admit `?.` becomes an access of the error type, with no lookup, found member, bound receiver
   or failure flag. Nothing is reported, because that misuse is an analyzer's.
2. Where `Drop` is written on a call that is itself an inserted drop, the receiver becomes the task below it.
3. The receiver's type without `void` is looked up once, among instance members.
4. A group of at least one method keeps its methods, paths, less specific methods and the caller's conditions.
5. A hidden member is reported and becomes a failed access of the error type. It keeps the member, and no bound receiver.
6. Otherwise the closing is made, the storage is recorded, and only then is the member's type substituted. The
   substituted type is the present type, and the lifted one is the access's.

**A drop is inserted** unless the context is async, the call is conditional and stands outside a body but not in a
lambda, or the position wants the task. For a conditional call that position is read without its `void`. Aliases of
Standard's tasks count as tasks.

**A report about a receiver that awaits analysis** is withheld while the access is bound. Exactly one is discarded and
carried by an error expression at the result's own node. Its children are the receiver and then the arguments, and only
the receiver is its fallback input. None, or several, are committed and the result stands.

### What the contracts do not say

None of these decides where an access goes.

| Member | Reads or does |
|---|---|
| `ITaskDropSteps.Target`, `IsAsync`, `IsOutsideBody`, `IsInLambda` | The binding context |
| `IsConditionalCall` | Whether the callee is a `?.` access |
| `OptionalInner`, `NonVoid`, `Lift`, `Admits` | `OptionalUnion` and `OptionalLifting`, which ask `OptionalDecisions` |
| `Resolve` | `MemberResolution.Resolve` for instance members at the access's node |
| `HasMethods` | Whether the answer is a `MethodGroupResult` that is not empty |
| `Missing`, `Call` | The childless error expression, and `PostfixBinder.BindInvocation` over a new group |
| `IsImplicitCall`, `Dropped` | Whether the receiver is a call the binder supplied, and `TaskResult.Dropped` |
| `Group`, `Access` | Construct the two results |
| `Close`, `RecordStorage`, `MemberType`, `StorageName` | `TypeSubstitution.ForMember`, the closing registry, `PostfixBinder.MemberTypeOf` applied through the closing, and `MemberResolution.StorageName` |
| `IsClosedWithUnknown`, `Hidden`, `ReportHidden` | `UnknownViews` |
| `NeedsAnalysis`, `Withhold`, `Deferred` | `FailureDependency`, `DiagnosticBag.Withhold`, and the error expression |

## The bridge

| File, in `Construction/Binding/Expressions` | Role | Removed when |
|---|---|---|
| `TaskDropBinding.ProgramModelSeed.cs`, `ConditionalAccess.ProgramModelSeed.cs`, `MemberFailures.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `PostfixBinder.cs` | Keeps the signatures `BindPostfixSuffix`, the call of a value and `OperatorBinder` use | The postfix binder is Mist's |
| `PostfixBinder.ConditionalAccess.cs` | Implements the steps of an access and a drop, and constructs their results | Expressions, lookup, closings and the interner are Mist's |
| `PostfixBinder.MemberFailures.cs` | Keeps the two signatures the ordinary access shares. Implements withholding and the hidden member facts | The diagnostic bag, `UnknownViews` and `BoundFailureView` are Mist's |

## Cost

Bytes for each whole `PostfixBinder.BindPostfix`, from `GC.GetAllocatedBytesForCurrentThread` over 2,000 calls after
2,000 to warm up, the lowest of five rounds. Apple arm64, .NET 10, Debug assemblies. C# before is
`6092f44c84a5dac88901e6e2458841ac90c6b439`.

| Expression | C# before | Seed twin | This contract, in Mist |
|---|---:|---:|---:|
| `sure.Held` | 1,816 | 1,848 | 1,848 |
| `maybe?.Held` | 2,024 | 2,064 | 2,112 |
| `sure?.Held`, which is refused | 1,752 | 1,792 | 1,888 |
| `sure.Later()`, which yields a task | 24,464 | 24,496 | 24,840 |
| `maybe?.Later()` | 25,216 | 25,296 | 25,928 |
| `maybe?.Later()?.Drop()` | 38,704 | 38,824 | 39,784 |
| `((Box?)(sure?.Held))?.Nope`, whose report is deferred | 15,464 | 15,544 | 16,736 |

The default build adds 32 to 120 B for the adapters. Each access has one for its receiver's failure and one for its
steps or hidden check, and each drop has one. The Mist column also runs every other slice in Mist, so its difference is
not this slice's alone.

## Proof

| Claim | Where |
|---|---|
| Every context and position that keeps a task, the type `Drop` is found on, the implicit flag, and a type without `Drop` | `TaskDropDecisionTests`, Tier 1 |
| The order of an access, what each outcome keeps, and which receiver a written `Drop` takes | `ConditionalAccessDecisionTests`, Tier 1 |
| One report deferred, none or several committed, the children and the fallback, one evaluation, and when a member is judged hidden | `MemberFailureDecisionTests`, Tier 1 |
| The same through the real binder, with the recorded closing, the report and the nodes | `ConditionalAccessBindingTests`, Tier 2, which also passes on the C# this replaced |
| Conditional tasks in async, initializer and lambda contexts, and function fields | `ConditionalCallBindingTests`, unchanged |
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | The three decision classes |
| Everything else is unchanged | The full suite on both builds |
