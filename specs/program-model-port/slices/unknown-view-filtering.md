# Slice: which members a receiver closed with unknown hides

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4939. The
behavior is requirements 9 to 11 of [unknown-type](../../unknown-type/requirements.md).

**Path.** It starts where a lookup has answered on a receiver whose construction may hold `unknown`. It covers deciding
whether the receiver is such a view, which written parameter hides a member, which candidates of a method group
survive, and which refusal is reported. `MemberResolution`, `IndexBinder`, `PostfixBinder` and `FlagsBinder` reach it
through `UnknownViews`. Lookup, the [storage summaries](storage-writes.md), indexer selection and Stage 5's own rules
are not in it.

The implementation is `Source/Mist.ProgramModel/Construction/Binding/UnknownViewRules.mist`.

## Mapping

"Borrowed" has the meaning the design gives it. Nothing here outlives the access being bound.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `HiddenMember` | record struct | `readonly struct HiddenMember`: `Name`, `Operation`, `Parameter` | Parameter is borrowed | Not compared. The parameter is the entity the summary named | Absent when nothing is hidden | No allocation |
| `IsClosedWithUnknown(type)` | static | `bool UnknownViewRules.IsClosedWithUnknown(IMistType)` | Pure | None | False for a bare `unknown`, an open definition and an unknown dependent argument | One walk, as before |
| `HiddenBy(writes, substitution, interner)` | static | `ITypeParameter? HiddenBy(IEnumerable<ITypeParameter>, IUnknownViewMember)` | Borrows the set for one pass | Returns the first written parameter whose closing bears `unknown`, by reference | Absent when none does | Closes one parameter at a time and stops at the first, since closing interns |
| `Filter(group, receiver, context, out hidden)` | `out` | `UnknownViewSelection Declared(IUnknownViewGroup)` | The selection owns its index lists | `IsUnchanged` lets the caller return the group it was given | No index in `Kept` means no survivor | Candidates in order. Each is closed through its own path just before it is judged |
| `FilterExtensions(group, context, out hidden)` | `out` | `UnknownViewSelection Extensions(IUnknownViewGroup)` | The same | Always a new group, as before | The same. A refusal among the less specific candidates is not reported | `LessSpecific` is judged only when a candidate survives |
| The `out` of both | `out` | `UnknownViewSelection.Hidden` | Held by the selection | The first refusal in candidate order | Present even where others survive | None |
| `HiddenMethod`, `HiddenDefault` | static | Private to the rules, over `IUnknownViewMethod`: `Name`, `IsDefault`, `Writes`, `Close`, `Answers()`, `SignatureWrites()` | The method is borrowed | The name is the filler's where a known class answers a default | Absent while the summaries are being solved | The default is asked only after the member's own writes hide nothing. One summary read serves both questions, where C# made two |
| `DefaultAnswers.Qualified` | iterator | `IEnumerable<IUnknownViewMethod>? Answers()` | Borrowed for one pass | In the order the class answers | Absent when no class is known, empty when the class has no qualified answer. Only the first falls back to the signature | Stays lazy: the first hidden answer ends it, because each step closes a type through the interner |
| `TryWrites(member, side, context, out writes)` | `out` | `IEnumerable<ITypeParameter>? IUnknownViewMember.Writes(bool isStore)` | Borrows the summary's set | By reference, in the order the set holds | Absent is deferred, and empty is an answer | One read per direction asked |
| `Hidden(found, access, receiver, context)` | static | `HiddenMember? Accessed(LookupResult, bool reads, bool stores, Func<IUnknownViewMember>)` | Borrowed | Named by the field or property found | Absent for any other result | The receiver is closed only for a property or a stored field. A store is judged before a read |
| `Hidden(indexer, access, substitution, context)` | static | `HiddenMember? Element(IUnknownViewMember, bool reads, bool stores)` | Borrowed | Named `this[]` | Absent when allowed | Store before read |
| `HiddenElement(receiverType)` | static | `HiddenMember? IntrinsicElement(IMistType)` | Borrowed | The first parameter that is not dependent and whose argument bears `unknown` | Absent when none does | No storage summary is read |
| `HiddenWrite(target, context)` | tuple | `HiddenAssignment? Assigned(IUnknownViewTarget)`, a readonly struct with `Member` and `Receiver` | Borrowed | `Receiver` is the unwrapped construction | Absent for another target, a concrete receiver or an indexer the receiver does not reach | The type a static receiver names is asked before the type of a value |
| `StorageAccess` | flags enum | Two `bool` arguments, `reads` and `stores` | None | None | None | None |

`MethodGroupResult` stays C#, so the rules answer with indices and the caller copies methods, paths and encloser. As
before, a filtered declared group keeps its paths and drops the rest, and an extension group keeps everything.

## Temporary C# boundary

| File | Role | Removed when |
|---|---|---|
| `UnknownViewRules.ProgramModelSeed.cs` | Seed twin for the default build | The default build starts from a Mist compiler |
| `UnknownViewFacts.cs` | Shows a member and its closing, a method group and an assignment target as contracts. It reads summaries, applies `TypeSubstitution` and asks `DefaultAnswers` | Summaries are read directly, and substitutions, default answers and bound expressions are Mist's |
| `UnknownViews.cs` | The callers' signatures, the copy of a filtered group, and the diagnostic | `MethodGroupResult`, `BuilderContext` and the binders are Mist's |

Mist does not dispose an enumerator it leaves early. The only lazy sequence here is `DefaultAnswers.Qualified`, which
walks a list and has nothing to release.

## Cost

Measured through `UnknownViews` on an Apple arm64 machine with .NET 10 and Debug assemblies: the best of seven runs
after warm-up, with 200,000 iterations for the receiver rows and 100,000 for the rest. The members have no body. Bytes
are exact; the machine was shared, so the times only show that no row changes by an order of magnitude.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| Judge a concrete receiver | 252 ns, 432 B | 281 ns, 432 B | 284 ns, 552 B |
| Judge a receiver closed with `unknown` | 239 ns, 432 B | 164 ns, 432 B | 196 ns, 552 B |
| Filter a group of one reader | 457 ns, 712 B | 329 ns, 896 B | 322 ns, 952 B |
| Filter a writer and a reader | 1,172 ns, 2,968 B | 1,154 ns, 3,432 B | 1,165 ns, 3,512 B |
| Filter two extensions and two less specific ones | 1,160 ns, 3,184 B | 1,393 ns, 3,928 B | 1,442 ns, 4,032 B |
| Store to a property | 582 ns, 1,712 B | 619 ns, 1,904 B | 607 ns, 1,928 B |
| Read a property | 291 ns, 744 B | 313 ns, 888 B | 306 ns, 888 B |
| Store to an intrinsic element | 88 ns, 296 B | 130 ns, 424 B | 163 ns, 448 B |

The added bytes are one adapter per candidate, the index lists and the selection. Only the first row is paid by a
program that closes nothing with `unknown`, and its difference is the walk's own, in its earlier slice.

## Proof

| Claim | Where |
|---|---|
| First written parameter, first refusal, survivor order, unchanged and empty groups, default answers, deferral, store before read, static receivers, and what is never asked | `UnknownViewRulesTests`, Tier 1 |
| Nested and enclosing unknown arguments, dependent slots, intrinsic elements | `UnknownViewDecisionTests`, Tier 1 |
| A default answered by a known class through real entities | `StorageEffectsDecisionTests`, Tier 2 |
| Group identity, paths, encloser and less specific candidates through the adapters, and the diagnostic the binders report | `UnknownViewBindingTests` and `UnknownViewMemberBindingTests`, Tier 2 |
| Whole-program summaries reach the filter in either declaration order | `UnknownViewFilteringTests`, Tier 3 |
| The selected assembly holds the rules | `UnknownViewRulesTests`, Tier 1. The Mist build compiles no twin, so no C# decision remains on the path |
| Everything else is unchanged | The full suite on both builds |
