# Stated method type arguments

MIST-4971, under [the requirements](../requirements.md) and [the design](../design.md). The behavior it keeps is
requirements 4 and 9 of [generics-type-arguments](../../generics-type-arguments/requirements.md), requirements 8, 9 and
12 of [variadics](../../variadics/requirements.md) and requirement 8 of
[runtime-dependent-values](../../runtime-dependent-values/requirements.md).

**Path.** It starts where a member has a written type argument list, `api.Pick<int, N>`. It decides how often the list
is resolved, which candidates share a resolution, which candidates stay, which less specific ones may still answer, and
whose reports and effects are kept once a call or a conversion has chosen. It ends at the settled group.

[Pack placement](pack-binding.md), [method group conversion](method-group-selection.md), extension fallback, overload
selection and `ScopeResolver` are not on it.

## Mapping

The path has no source `out` parameter and no iterator method. Its LINQ chains become loops in the same order. Methods,
slots and types are borrowed for one call and compared by reference.

| C# operation | Mist contract | Identity and failure | Order and evaluation |
|---|---|---|---|
| `Bind`, its first exits | `StatedMember StatedArguments.Member(bool failed, bool isGroup)` | `Keep` gives the failed member itself. `Refuse` is MIST0388 at the access | Before any argument is resolved |
| `Bind`, the plan | `StatedBinding StatedArguments.Bind(candidates, lessSpecific, int written, IStatedFacts, IStatedReadings)` | `RefusedSpread` is the position of MIST0421. `Arguments` is the shared list, else the first reading left | Separate readings, the shared one, taking, spreads, then packs |
| `ResolvePerCandidate` | `IReadOnlyList<IMethod> StatedShapes.Resolve(...)` | Two candidates share a reading when their dependent slots are the same objects at the same positions. Empty when no candidate of the written count has such a slot | Candidates with a dependent slot first, each group in declaration order. One trial per shape |
| The `shared` condition | `bool StatedShapes.NeedsShared(...)` | | Only for a pack candidate without a reading, or a reading that holds a spread. The adapter replays a shared list that holds a spread at once |
| `Taking` | `IReadOnlyList<IMethod> StatedCandidates.Taking(...)` | The list it was given when nobody is refused or nobody takes the list. A refused candidate loses its reading | One pass. A candidate is kept once, as `Except` did |
| The spread filter | `int? RefusedSpread(...)`, `IReadOnlyList<IMethod> AcceptingSpreads(...)` | Only candidates of the written count are judged. Without one the group stays whole | The first such candidate names the refused position |
| The pack loop | Private in `StatedArguments` | A pack bound from the shared list keeps the shared captures and has no attempt of its own | Only a kept candidate with an absorbing slot asks for a domain. A short list gives no reading |
| `LessSpecific` filter | `IReadOnlyList<IMethod> StatedCandidates.Widening(...)` | Empty once any candidate has its own reading | Skipped in that case |
| `SettleStated` | `void StatedSettlement.Settle(IMethod? selected, IStatedAttempts)` | See below. A decided attempt is left alone | `All` is read only without a winner |

`StatedList` and `StatedResolution` stay C# records, since they hold captures and a generic attempt. The one copy,
`with { Arguments }`, is `IStatedReadings.Packed`. The dictionary stays in the adapter. It compares methods by reference
and exists from the first `Keep`, so an emptied one still says that candidates were read apart.

## Settlement

| Outcome | Effect |
|---|---|
| A winner with its own attempt | Apply it with its reports |
| A winner without one | Apply the shared attempt. Its reports are dropped when it holds a spread, because they were replayed |
| No winner and a shared spread | Nothing |
| No winner and a candidate's reading without reports | Nothing. The call reports the refusal |
| No winner otherwise | Commit the reports of the shared attempt, else of the first candidate's, and no other effect |

The other attempts are never applied, so their captures, type namings and scope changes do not reach the model.

## Copies of a group

`StatedMethodArguments`, `ThroughClosing` and `Widened` each build a new group. All keep the receiver, its closing, the
paths, the caller's conditions and both lists of slot captures. Before this slice the first dropped the two capture
lists, so `q.Fill<int>(new int[m])` was not checked against the length `q` was made with.

## Bridges

| File, under `Source/Mist/ProgramModel` | Role | Removed when |
|---|---|---|
| The five `Construction/Binding/Stated*.ProgramModelSeed.cs` | Twins for the default build | The default build starts from a Mist compiler |
| `Construction/Binding/Expressions/StatedReadings.cs` | Reads slot and argument kinds, resolves in an attempt, binds a pack and wraps attempts | Type parameters, the resolver and `BindingAttempt` are Mist's |
| `Construction/Binding/Expressions/StatedMethodArguments.cs` | Keeps the callers' signature, reports and builds the group | The postfix binder and diagnostics are Mist's |
| `Model/Expressions/MethodGroupExpression.cs` | Holds the readings and answers `StatedArgumentsFor` and `StatedCapturesFor` | Bound expressions are Mist's |

## Cost

Bytes per call on Apple arm64, .NET 10, Debug assemblies with tiered compilation off, from
`GC.GetAllocatedBytesForCurrentThread` over 5,000 calls after 1,000 warmups. Each row binds the list, and the last three
settle it.

| Candidates | Before | Seed twin | Mist |
|---|---:|---:|---:|
| One ordinary | 2,102 | 2,062 | 2,062 |
| Two ordinary | 2,242 | 2,202 | 2,202 |
| A fixed one beside a pack | 3,516 | 3,628 | 3,628 |
| A dependent slot beside an ordinary one, chosen | 14,848 | 12,976 | 12,976 |
| The same, with no winner | 14,904 | 13,208 | 13,208 |

Lists are bounded by the candidates of one group and the written arguments.

## Proof

| Claim | Where |
|---|---|
| Sharing, order, filtering, spread refusal, packs, the stated list and widening | `StatedArgumentDecisionTests`, Tier 1, on stated facts |
| Every settlement outcome | `StatedSettlementDecisionTests`, Tier 1 |
| The selected assembly holds the rules | `StatedArgumentDecisionTests` compares it with the one the build selected |
| One report for a refused list, none twice for a spread, and no naming left by an abandoned reading | `StatedReadingTests`, Tier 2, through the adapters |
| A stated list keeps the receiver's own slot captures | `ReceiverSlotBindingTests`, Tier 2 |
| Packs, forwarding, failures and counts through the binder | `StatedMethodPackBindingTests`, `StatedMethodPackForwardingTests`, `StatedMethodArgumentFailureTests`, `ExplicitTypeArgumentCountTests`, `VariadicMethodGroupBindingTests` |
| Everything else is unchanged | The full suite on both builds |
