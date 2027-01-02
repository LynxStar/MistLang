# Slice: calling a value

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4991.
Requirements 6 and 7 of [first-class-functions](../../first-class-functions/requirements.md),
[delegate-func-conversion](../../delegate-func-conversion/requirements.md) and
[func-async-auto-await-fix](../../func-async-auto-await-fix/bugfix.md) are the behavior it keeps.

**Path.** It starts where `PostfixBinder.BindInvocation` is given a callee that is not a method group. It ends where
that callee has become an extension method group, or its call is an `InvocationExpression`, the drop of one, or an
`ErrorExpression`. It covers which values can be called, when an extension method may answer instead, what a refusal
says, what the arguments are bound against, and the order in which the call is closed. Binding an argument, reading a
delegate's shape, looking an extension up, trying its overloads, converting, lifting, dropping a task and reporting
are services it asks.

## Mapping

The path has no source `out` parameter, iterator method, record copy or generated equality of its own. "Borrowed" means
the helper stores the reference it was given and never copies or changes it. Values are `Expression` objects seen as
`IFailureValue`. Every type, method, signature and lookup result in an answer is the one a service returned.

| C# operation | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `Callability.IsCallable(type, interner)` | static method | `bool CallableValues.IsCallable(IMistType subject, ICallabilityQueries queries)` | Pure, except that removing `void` from a union interns the rest | The unwrapped type is compared with the given one by reference | False for a union, and for a newtype whose source is unknown | Alias, then optional, until neither changes the type. Then a refinement, a newtype and last the function shape |
| `Callability.ExtensionMethods` | static method | `IFailureValue? CallableValues.ExtensionGroup(ICallee callee, ICallabilityQueries queries)` | The group is new. Its methods, paths and less specific candidates are borrowed | The group is the adapter's `MethodGroupExpression` | Absent for anything but a field or property that cannot be called, and for a lookup without methods | Nothing is looked up for a callee that can be called or that already failed |
| The lookup it deconstructs | record struct | `readonly struct ExtensionAnswer`: `Found`, `Constructed` | Borrowed for one call | Not compared | None | No allocation |
| `Callability.Refuses` | static method with effects | `CallRefusal? CallableValues.RefusalOf(ICallee callee, ICallabilityQueries queries)`, then `IFunctionInvocationSteps.Refuse` | Pure | A type name is told from a value slot's name by reference | Absent for a callee that can be called, failed before, or is unfinished | The namespaces are searched only for a member that is refused |
| The arguments of its two reports | Inline | `readonly struct CallRefusal`: `Type`, `Name`, `Offering` | Lives for one report | Not compared | No `Name` selects MIST0364, and a name MIST0363 | No allocation beyond the empty list |
| `PostfixBinder.BindFunctionInvocation` | static method with effects | `IFailureValue FunctionInvocations.Bind(ICallee callee, ICallabilityQueries queries, IFunctionInvocationSteps steps)` | The result is new. The receiver, captures and signature are borrowed | The parameter types are the shape's own list | See below | See below |
| `ArgumentBinder.BoundArguments` | record struct | `IFunctionArguments`: `Count` | Lives for one call | By reference | None | One adapter for each call. It keeps the reference flags and empty spreads beside the values |
| The array of target failures | Array | `IReadOnlyList<bool>?` | The argument binder reads it during the call | Not compared | Present only when the receiver was reported. Each slot says whether its own type holds an error | Computed before any argument is bound |
| The two lambdas given to `RetainReceiverFailure` | Closures | `IFailureValue Retain(IFunctionArguments arguments, func<IFailureValue> bind)` | Lives for one call | The result is returned unchanged | One report on a receiver that awaits analysis is deferred with the receiver and every argument | The refusal is decided and reported inside it, after the arguments are bound |

A callee with a shape is bound in this order: arguments, count, `Invoke` method, conversions, closed result, whether
that result is a task, lifting for `?.`, the call, the drop. The task is recognized before the lift because an
optional task is a union. The shape of a `?.` callee is read from the type the member has when its receiver is
present.

A callee without one binds its arguments with no target. Where its type is the error type and it was reported, the
arguments are told of that failure, so a lambda does not repeat it. The call is then refused, or left as an invocation
of the receiver's own type without parameter types. A type name has no shape even where it names a function type.

### What the contracts do not say

None of these decides where a call goes.

| Member | Reads or does |
|---|---|
| `ICallee.Name` | The name a member, local, field, property or extension property was read by. Absent for any other value |
| `ICallee.NamedType`, `ICalleeAccess.NamedReceiver` | The type a `TypeReferenceExpression` names |
| `ICallee.IsPlaceholder` | Whether it is an `UnresolvedExpression` or a `NamespaceReferenceExpression` |
| `ICallee.IsReported` | `PriorFailure.Of`, which asks `FailureProvenance` |
| `Expand`, `Present`, `Shape` | `AliasTransparency.Expand`, `OptionalLifting.NonVoidPortion` and `DelegateShape.Of` |
| `IsUnsettled`, `AnswersMembers` | Whether the type stands for a method group or an unbound lambda, and `MemberResolution.AnswersMembers` |
| `TypeValue()` | The well-known `Type`, which a type name reads as |
| `FindExtensions`, `Methods`, `Group`, `Offering` | `MemberResolution.ResolveExtensionMethods`, the methods of a `MethodGroupResult`, the group expression, and `ExtensionLookup.NamespacesOffering` |
| `BindUntargeted`, `BindTargeted` | `ArgumentBinder.BindTargeted` |
| `HoldsError` | `PriorFailure.InTypeSlot` for a type that failed |
| `RefuseArity`, `Failed`, `Open`, `Invoke` | Report MIST0362, and construct the three results |
| `InvokeOf`, `Convert`, `CloseResult` | `DelegateShape.InvokeOf`, `ImplicitConversions.AtParameters` and `ClrInboundLifting.Close` |
| `IsTask`, `Lift`, `AutoDrop` | `TaskResult.IsTask`, `OptionalLifting.Lift` and `PostfixBinder.AutoDrop` |

## The bridge

| File, in `Construction/Binding` | Role | Removed when |
|---|---|---|
| `CallableValues.ProgramModelSeed.cs`, `Expressions/FunctionInvocations.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `Callability.cs` | Reads a callee for the contracts and answers the queries | Expressions, lookup and the model types are Mist's |
| `Expressions/PostfixBinder.FunctionInvocation.cs` | Implements the steps, words the reports and constructs the results | The postfix binder, argument binding and diagnostics are Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10 over the Debug compiler assemblies, best of nine rounds of 3,000 calls
and then the better of two runs. Each call is a whole `PostfixBinder.BindPostfix`. The machine was shared, so the times
are rough. The byte counts repeated exactly in both runs.

| Call | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| A function value | 2,677 ns, 1,640 B | 2,803 ns, 1,824 B | 2,750 ns, 1,824 B |
| `maybe?.Handler(one)` | 5,012 ns, 3,984 B | 5,404 ns, 4,168 B | 5,542 ns, 4,168 B |
| A newtype of a function | 1,695 ns, 1,208 B | 1,872 ns, 1,456 B | 1,893 ns, 1,456 B |
| A field an extension answers for | 9,991 ns, 13,936 B | 10,795 ns, 13,984 B | 10,124 ns, 14,056 B |
| A wrong number of arguments | 15,203 ns, 4,393 B | 15,377 ns, 4,665 B | 16,802 ns, 7,009 B |
| A number | 14,923 ns, 5,225 B | 15,556 ns, 5,473 B | 17,434 ns, 7,825 B |

The adapters and closures are 184 B for a callee with a shape and 248 to 272 B for one without or one refused. A call
on a method group allocates nothing here, as before. The Mist column also runs every other slice in Mist, the
diagnostic ones among them, which is most of what a refusal adds.

## Proof

| Claim | Where |
|---|---|
| What is callable through each wrapper, when an extension is sought and on which receiver, and what a refusal names | `CallableValueDecisionTests`, Tier 1 |
| The order of the steps, the failures each argument is told, and the task seen before the lift | `FunctionInvocationDecisionTests`, Tier 1 |
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | `CallableValueDecisionTests` |
| Wrapped functions, deferred refusals with every child, captures, reference flags, empty spreads, the drop of a conditional task and static extensions | `CallableValueBindingTests`, Tier 2, which also passes on the C# this replaced |
| Messages, offered namespaces, delegates, argument-local failures and extension order | `CallabilityTests`, `DelegateInvocationBindingTests`, `ContextualFunctionFailureBindingTests`, `DelegateReferenceSignatureTests` and `ExtensionLessSpecificOverloadTests`, unchanged |
| Everything else is unchanged | The full suite on both builds |
