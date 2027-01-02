# Slice: failure provenance

Follows the [requirements](../requirements.md) and [design](../design.md) of the program model port (MIST-4890).

**Path.** The binder and Stage 5 ask two questions about a bound value. Was a failure in it already reported, so that
another complaint would be a second one about one mistake? Does it await a decision of analysis, so that a complaint
about its consumer must wait? The slice describes one operation, gives each of its inputs a role, and walks the inputs
each question may follow. It starts at a bound expression and ends at a yes, a no, or an ordered list of inputs.

An operation is *reported*, *pending*, both or neither. Neither is the unfinished state: nothing was said and no
analysis owns it, so the caller still owes the complaint.

## Mapping

"Borrowed" means the helper stores the reference it was given, never copies or changes it, and keeps it only as long
as the question takes.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `FailureRole` | enum | `enum FailureRole` with the same five members | Value | Value | None | None |
| `FailureInput` | record struct | None. An input is a position: `Operands[index]` with `RoleAt(index)` | Operands are borrowed | The operand is the bound node itself | None | No second list |
| `OperationFailure` | record struct | `readonly struct OperationFailure`: `Reported`, `Pending`, `Operands`, `RoleAt(position)` | Operands are borrowed | Not compared | `Reported` and `Pending` are independent | A role is computed when `RoleAt` is called |
| `operation with { Reported = true }` | record copy | None. The rejected newtype is part of computing `Reported` | Nothing held | | None | None |
| `OperationFailure.Of`, `Describe` | switch over node classes | `OperationFailure FailureProvenance.Describe(IFailureValue value)` | | | | Reads one `BoundOperation` from the view |
| `ArmInputs` | iterator | None. A switch's operands are one list: the scrutinee, then each arm's guard before its result | | Source order | | Eager, as its caller already was |
| `PriorFailure.Of` | recursion | `bool FailureProvenance.IsReported(IFailureValue value)` | | | | Stops at a reported operation without visiting its inputs, and at the first failed input |
| `PriorFailure.InTypeSlot`, both forms | | `bool InTypeSlot(IMistType? slot, bool enclosingTypeFailed)`, `bool InTypeSlot(IMistType? slot, IFailureValue source)` | | The error type by reference | An absent slot holds no error | The source is walked only if the slot holds an error |
| `ContainsErrorSlot` | recursion and LINQ | `private bool HoldsError(IMistType? type)` | | | | Depth first, stops at the first error. No closure or enumerator |
| `PriorFailure.RejectedNewtype` | pattern | `bool IsRejectedNewtype(IMistType type)` | | | | No allocation |
| `FailureDependency.NeedsAnalysis` | recursion and LINQ | `bool NeedsAnalysis(IFailureValue value)` | | | | Stops at a pending operation and at the first pending input. No list |
| `FailureDependency.Inputs` | iterator | `IReadOnlyList<IFailureValue> AnalysisInputs(IFailureValue value)` | Caller owns the list; values are borrowed | The bound nodes, in evaluation order | Empty for an operation without any | Eager. One list as long as the operation has inputs. The operands were already built in full before the first was yielded |

Four types carry the projection. They are Mist's too.

| Type | Role |
|---|---|
| `abstract IFailureValue` | A bound value: `IMistType Type`. `Expression` implements it, so the walk holds the model's own nodes |
| `abstract IFailureView` | `BoundOperation Read(IFailureValue value)` and `bool IsSourceRejected(IMistType type)`: what the slice asks of classes it cannot name |
| `enum OperationShape` | The kind of operation, one member for each node class that has inputs or a failure of its own |
| `readonly struct BoundOperation` | One reading: the shape, the operands in evaluation order, and the facts below. It lives for one question |

The facts are records, not verdicts: how many declarations the operation names and how many of those failed, whether
the declaration of its type failed, the method it calls and the type that method was declared on, what a member lookup
found, and whether the access is conditional. `FailureProvenance` decides what they mean.

## What Mist decides

| Decision | Rule |
|---|---|
| Role of an input | By shape and position. An operand of an operator, call, assignment, literal or switch is `PriorAndAnalysis`. The left of a coalesce is `ThroughResultSlot` and its right `AnalysisOnly`. The slot of a replace and the source of a repeated spread read are `PriorOnly`. The value a replace stores is `Independent`. An input of a retained error, a local's initializer, and the operand of a cast, lift, clone, tuple, range, hole or size are `AnalysisOnly` |
| Reported | A declaration of the operation failed (for a method group, all of them and at least one), or its type holds an error because the declaration of that type failed, or its type is a rejected newtype |
| Pending | A retained error without a report; a unary or binary operator of the error type; an instance call or function reference declared on an abstract; a member access of the error type that is conditional, or that found nothing on an `unknown` receiver |
| Which inputs each question follows | Prior failure: `PriorAndAnalysis`, `PriorOnly`, and `ThroughResultSlot` if the result holds an error. Analysis: `PriorAndAnalysis`, `AnalysisOnly`, `ThroughResultSlot` |
| Error slot | The error type itself, or one anywhere in a tuple, union, function or constructed type |

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Construction/Binding/FailureProvenance.ProgramModelSeed.cs` | Seed twin for the default build | The default build starts from a Mist compiler |
| `Construction/Binding/BoundFailureView.cs` | Reads an expression class as a `BoundOperation` | The bound expressions are Mist's |
| `Construction/Binding/PriorFailure.cs`, `FailureDependency.cs` | Keep the binder and Stage 5 call sites, and hand each question to the slice | Their callers are Mist's |
| `Expression : IFailureValue` | Lets the slice hold a node | `Expression` is Mist's |
